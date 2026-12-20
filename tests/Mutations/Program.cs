using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

if (!File.Exists("FamilyPC.slnx") || args.Length>1)
    throw new ArgumentException("Run dotnet run -c Release --project tests/Mutations -- [source-name] at the repo root.");
var bin=Path.GetFullPath("tests/Checks/bin/Release/net10.0");
var workers=Math.Clamp(Environment.ProcessorCount/3,1,4);
var output=Directory.CreateDirectory("artifacts/mutations");
var entries=new ConcurrentBag<Result>();
var timer=Stopwatch.StartNew();
var stamp=DateTimeOffset.UtcNow;
var options=new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true};
var findings=JsonSerializer.Deserialize<Finding[]>(File.ReadAllText("tests/Mutations/findings.json"),options)!;
if (findings.DistinctBy(x=>x.Id).Count()!=findings.Length || findings.Any(f=>!f.Valid()))
    throw new InvalidDataException("Each finding needs a unique ID, survivor, reproduction, resolution and distinct red and green commits.");
var scratch=Directory.CreateTempSubdirectory("family-pc-tests-");
try
{
    var slots=Enumerable.Range(0,workers).Select(i=>scratch.CreateSubdirectory($"run{i}").FullName).ToArray();
    foreach(var slot in slots)
    {
        foreach(var file in Directory.EnumerateFiles(bin,"*.dll")
            .Concat(Directory.EnumerateFiles(bin,"Checks.*.json")))
            File.Copy(file,Path.Combine(slot,Path.GetFileName(file)));
        var os=OperatingSystem.IsWindows()?"win":OperatingSystem.IsMacOS()?"osx":"linux";
        var rid=$"{os}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";
        var native=Path.Combine("runtimes",rid,"native");
        Directory.CreateDirectory(Path.Combine(slot,native));
        foreach(var file in Directory.EnumerateFiles(Path.Combine(bin,native)))
            File.Copy(file,Path.Combine(slot,native,Path.GetFileName(file)));
    }

    await Baseline(slots[0],"release build",findings);
    var verified=findings.Select(f=>f.Id).ToArray();
    Console.WriteLine($"Verified mutation-led bugs to date: {verified.Length}");
    foreach(var project in new[]{"FamilyCore","FamilyPC"})
    {
        string dir=Path.Combine("src",project);
        var files=Directory.GetFiles(dir,"*.cs").Order()
            .Concat(Directory.GetFiles(Path.Combine(dir,"obj/Release/net10.0"),project+".*.cs"));
        var trees=files.Select(path=>CSharpSyntaxTree.ParseText(File.ReadAllText(path),path:path)).ToArray();
        var edits=trees.SelectMany(Mutations.For).Where(e=>args.Length==0 ||
            e.File.Contains(args[0],StringComparison.OrdinalIgnoreCase)).ToArray();
        if (edits.Length==0) continue;
        var references=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(Directory.GetFiles(bin,"*.dll").Where(path=>Path.GetFileName(path) switch
            {
                "Checks.dll" or "FamilyPC.dll"=>false,
                "FamilyCore.dll"=>project=="FamilyPC",
                _=>true
            })).DistinctBy(Path.GetFileName).Select(path=>MetadataReference.CreateFromFile(path));
        var compiler=CSharpCompilation.Create(project,trees,references,new CSharpCompilationOptions(
            project=="FamilyCore"?OutputKind.DynamicallyLinkedLibrary:OutputKind.ConsoleApplication,
            optimizationLevel:OptimizationLevel.Release,concurrentBuild:false,
            nullableContextOptions:NullableContextOptions.Enable));
        string target=project+".dll";
        var error=Emit(compiler,Path.Combine(slots[0],target));
        if (error!=null) throw new InvalidOperationException(error);
        await Baseline(slots[0],$"{project} recompiled by Roslyn");
        Console.WriteLine($"Testing {edits.Length} changes to {project} with {slots.Length} isolated workers");
        int completed=0;
        var queue=new ConcurrentQueue<Mutation>(edits);
        await Task.WhenAll(slots.Select(async slot=>{
            string dest=Path.Combine(slot,target);
            while(queue.TryDequeue(out var edit))
            {
                var tree=edit.Tree;
                var change=new TextChange(edit.Span,edit.To);
                var altered=tree.WithChangedText(tree.GetText().WithChanges(change));
                string? issue=Emit(compiler.ReplaceSyntaxTree(tree,altered),dest);
                var result=issue!=null?new Verdict("invalid",issue):await Run(slot);
                entries.Add(new(edit.File,edit.Line,edit.Span.Start,edit.From,edit.To,edit.Context,result.Status,result.Detail));
                if (Interlocked.Increment(ref completed)%25==0)
                    Console.WriteLine($"{project} {completed}/{edits.Length}  {timer.Elapsed.TotalSeconds:F1}s");
            }
            File.Copy(Path.Combine(bin,target),dest,true);
        }));
    }
    if (entries.IsEmpty) throw new ArgumentException("No matching mutations.");
    var ordered=entries.OrderBy(r=>r.File).ThenBy(r=>r.Offset).ThenBy(r=>r.To).ToArray();
    var counts=ordered.GroupBy(r=>r.Status).ToDictionary(g=>g.Key,g=>g.Count());
    var reproduced=verified.Where(id=>ordered.Any(r=>r.Status=="killed" &&
        r.Detail.StartsWith($"Exception {id}  ",StringComparison.Ordinal))).ToArray();
    var report=Path.Combine(output.FullName,$"{stamp:yyyyMMdd-HHmmss-fff}.json");
    File.WriteAllText(report,JsonSerializer.Serialize(new{stamp,seconds=timer.Elapsed.TotalSeconds,counts,
        verifiedBugs=verified.Length,findingIds=verified,reproduced,results=ordered},options));
    Console.WriteLine($"{string.Join(", ",counts.Select(k=>$"{k.Key} {k.Value}"))} in {timer.Elapsed.TotalSeconds:F1}s\n{report}");
    if (ordered.Any(r=>r.Status is "timeout" or "error")) Environment.ExitCode=2;
    if (args.Length==0 && reproduced.Length!=verified.Length)
    {
        Console.Error.WriteLine("Missing regression replays for "+string.Join(", ",verified.Except(reproduced)));
        Environment.ExitCode=3;
    }
}
finally { scratch.Delete(true); }

static string? Emit(CSharpCompilation compiler,string path)
{
    using var file=File.Create(path);
    var build=compiler.Emit(file);
    return build.Success?null:build.Diagnostics.First(d=>d.Severity==DiagnosticSeverity.Error).ToString();
}

static async Task Baseline(string slot,string label,Finding[]? ledger=null)
{
    var result=await Run(slot,ledger);
    if (result.Status!="survived") throw new InvalidOperationException($"Baseline {label} failed. {result.Detail}");
    Console.WriteLine($"Green baseline for {label}");
}

static async Task<Verdict> Run(string slot,Finding[]? ledger=null)
{
    using var child=Process.Start(new ProcessStartInfo("dotnet")
    {
        WorkingDirectory=slot, ArgumentList={"Checks.dll","--mutant"},
        UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true
    })!;
    var output=child.StandardOutput.ReadToEndAsync();
    var error=child.StandardError.ReadToEndAsync();
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
    try { await child.WaitForExitAsync(timeout.Token); }
    catch(OperationCanceledException)
    {
        child.Kill(true);
        await child.WaitForExitAsync();
        await Task.WhenAll(output,error);
        return new("timeout","20 seconds exceeded");
    }
    string detail=(await error).Split('\n')[0].Trim();
    var log=await output;
    bool passed=log.TrimEnd().EndsWith("checks passed",StringComparison.Ordinal);
    if (passed && ledger!=null)
        foreach(var entry in ledger)
            if (!log.Split('\n').Any(line=>line.StartsWith($"PASS  {entry.Id}  ",StringComparison.Ordinal)))
                return new("error",$"Missing passing regression for {entry.Id}.");
    return child.ExitCode switch
    {
        0 when passed=>new("survived",""),
        1 when detail.StartsWith("TEST FAILURE ",StringComparison.Ordinal)=>new("killed",detail[13..]),
        _=>new("error",$"Exit {child.ExitCode}. {detail}")
    };
}

record Verdict(string Status,string Detail);
record Finding(string Id,DateOnly Found,string Survivor,string Failure,string Resolution,string Red,string Green)
{
    public bool Valid() => System.Text.RegularExpressions.Regex.IsMatch(Id,@"\AMT-[0-9]{3,}\z") &&
        Found!=default && !new[]{Survivor,Failure,Resolution}.Any(string.IsNullOrWhiteSpace) &&
        new[]{Red,Green}.All(hash=>hash.Length==40 && hash.All(char.IsAsciiHexDigit)) && Red!=Green;
}
record Result(string File,int Line,int Offset,string From,string To,string Context,string Status,string Detail);
record Mutation(SyntaxTree Tree,TextSpan Span,string From,string To)
{
    public string File=>Path.GetFileName(Tree.FilePath);
    public int Line=>Tree.GetLineSpan(Span).StartLinePosition.Line+1;
    public string Context=>Tree.GetText().Lines[Line-1].ToString().Trim();
}
