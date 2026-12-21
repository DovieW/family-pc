using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading.Channels;

namespace FamilyPC;

public sealed record AccessIntent(Child Child,bool Launch,bool Internet,string[] Restricted,string[] Allowed,bool Suspended)
{
    public string[] Offline {get;init;}=[];
    public static AccessIntent For(Child child,Rule effective,AppState limits,bool pause)
        =>new(child,effective.Controls.ProgramControl,effective.Controls.InternetControl,
            [..limits.Restricted.Order()], [..effective.Network.Where(name=>!limits.Restricted.Contains(name) &&
                !(pause && name=="chrome")).Order()],pause);

    internal string Key=>JsonSerializer.Serialize(this);
    internal AccessPlan Resolve(ProgramCatalog catalog)
    {
        var paths=catalog.Executables.ToLookup(ProgramCatalog.Name);
        string[] Resolve(string[] apps)=>[..apps.SelectMany(a=>paths[a]).Distinct(StringComparer.OrdinalIgnoreCase).Order()];
        return new(this,new(Child.Sid,Resolve(Allowed)),new(Child.Sid,Resolve(Restricted)),
            [..Restricted.Where(a=>!paths.Contains(a))],[..Allowed.Where(a=>!paths.Contains(a))]);
    }
}

internal sealed record LaunchRule(string Sid,string[] Blocked);
internal sealed record AccessPlan(AccessIntent Intent,ProgramNetwork Internet,LaunchRule Launch,string[] UnknownLaunch,string[] UnknownInternet);
public sealed record AccessReceipt(string Key,Protection Launch,Protection Internet,DateTimeOffset CheckedAt)
{
    public OfflineWorkspace? Workspace {get;init;}
    internal static AccessReceipt Current(AccessIntent intent,AccessReceipt? last,DateTimeOffset started,DateTimeOffset now)
    {
        if((now-(last?.CheckedAt??started)).TotalSeconds is < -5 or > 90)
        {
            var stale=Protection.Missing("The Windows policy check is stale. Confirm the running worker.");
            return new(intent.Key,stale,stale,now);
        }
        return last!=null && last.Key==intent.Key?last:
            new(intent.Key,Protection.Pending("Checking application policy"),Protection.Pending("Checking internet policy"),now);
    }
}

[SupportedOSPlatform("windows")]
public sealed class AccessEngine(Device device,Files files,ILogger<AccessEngine> log) : ServiceLoop(log)
{
    private record Batch(AccessIntent[] Profiles,bool Inventory);
    private readonly Channel<Batch> latest=Channel.CreateBounded<Batch>(new BoundedChannelOptions(1)
        {SingleReader=true,SingleWriter=true,FullMode=BoundedChannelFullMode.DropOldest});
    private volatile Dictionary<string,AccessReceipt> receipts=[];
    private string? lastNetwork,lastLaunch;
    private FilterReceipt[] filters=[];
    private readonly DateTimeOffset started=DateTimeOffset.UtcNow;
    private DateTimeOffset nextInventory,nextValidation,nextPolicyCheck,nextNetworkCheck;
    private string? lastCatalog;
    private (string Key,DateTimeOffset Next,OfflineWorkspace? Proof)? workspace;
    private bool inventoryPaused;

    public void Submit(AccessIntent[] intents,bool inventory)=>latest.Writer.TryWrite(new(intents,inventory));
    public AccessReceipt Read(AccessIntent intent) =>
        AccessReceipt.Current(intent,receipts.GetValueOrDefault(intent.Child.Id),started,DateTimeOffset.UtcNow);

    // Keep potentially slow inventory and Windows policy work off the meter.
    // A superseded batch is discarded, never replayed after a newer decision.
    protected override async Task RunLoop(CancellationToken stopping)
    {
        await foreach(var batch in latest.Reader.ReadAllAsync(stopping))
        {
            try
            {
                var catalog=ProgramCatalog.Read(files);
                var verified=catalog with {Executables=[..catalog.Executables.Where(ProgramCatalog.Present)]};
                await Apply(batch,verified,stopping);
                // A failed inventory read must never invalidate a successful
                // AppLocker or network receipt. Keep the last snapshot, dated.
                try
                {
                    if(!batch.Inventory)
                    {
                        if(!inventoryPaused)files.History.PauseInventory();
                        inventoryPaused=true;
                        lastCatalog=null;
                        continue;
                    }
                    inventoryPaused=false;
                    var key=JsonSerializer.Serialize(catalog);
                    if(DateTimeOffset.UtcNow<nextInventory && key==lastCatalog)continue;
                    lastCatalog=key;
                    nextInventory=DateTimeOffset.UtcNow.AddMinutes(5);
                    var shared=Inventory.Machine(verified);
                    foreach(var child in device.Children)
                    {
                        try {files.History.SaveInventory(child.Id,Inventory.Scan(child,catalog,verified,shared));}
                        catch(Exception e){log.LogWarning("Profile inventory unavailable ({Kind})",e.GetType().Name);}
                    }
                }
                catch(Exception e){log.LogWarning("Inventory unavailable ({Kind})",e.GetType().Name);}
            }
            catch(Exception e) when(!stopping.IsCancellationRequested)
            {
                log.LogWarning("Program configuration needs review ({Kind})",e.GetType().Name);
                var state=Protection.Missing("Review the local program catalog and child accounts.");
                receipts=batch.Profiles.ToDictionary(p=>p.Child.Id,p=>new AccessReceipt(p.Key,state,state,DateTimeOffset.UtcNow));
            }
        }
    }

    private async Task Apply(Batch batch,ProgramCatalog catalog,CancellationToken stopping)
    {
        var plans=batch.Profiles.Select(p=>p.Resolve(catalog)).ToArray();
        var now=DateTimeOffset.UtcNow;
        var network=plans.Where(p=>device.Enforce && catalog.Network && p.Intent.Internet).Select(p=>p.Internet).ToArray();
        var launches=plans.Where(p=>device.Enforce && p.Intent.Launch).Select(p=>p.Launch).ToArray();
        bool following=File.Exists(files.PathOf("applocker-follow.json"));
        bool prior=File.Exists(files.PathOf("applocker-applied.xml"));
        var owned=files.PathOf("internet-managed.json");
        Protection? internetIssue=null,launchIssue=null;

        try
        {
            var key=JsonSerializer.Serialize(network);
            if(network.Length>0 && (key!=lastNetwork || now>=nextValidation))
            {
                await Script("CheckRoster",stopping);
                nextValidation=now.AddMinutes(5);
            }
            if(lastNetwork!=key || (network.Length>0 && now>=nextNetworkCheck && !InternetRules.Matches(filters)))
            {
                if(network.Length>0)
                {
                    Files.Write(owned,new {planned=now});
                    filters=InternetRules.Replace(network);
                }
                else if(File.Exists(owned))
                {
                    filters=InternetRules.Replace([]);
                    File.Delete(owned);
                }
                lastNetwork=key;
            }
            if(now>=nextNetworkCheck)nextNetworkCheck=now.AddMinutes(2);
        }
        catch(Exception e) when(!stopping.IsCancellationRequested)
        {
            lastNetwork=null;
            log.LogWarning("Internet policy unavailable ({Kind})",e.GetType().Name);
            internetIssue=Protection.Missing("Windows could not confirm the new internet rules. Prior rules may remain.");
        }

        if(!following)lastLaunch=null;
        else try
        {
            var key=JsonSerializer.Serialize(launches);
            if(key!=lastLaunch || now>=nextPolicyCheck)
            {
                Files.Write(files.PathOf("program-requests.json"),launches);
                await Script("Sync",stopping);
                nextPolicyCheck=now.AddMinutes(5);
                lastLaunch=key;
            }
        }
        catch(Exception e) when(!stopping.IsCancellationRequested)
        {
            lastLaunch=null;
            log.LogWarning("Program policy unavailable ({Kind})",e.GetType().Name);
            launchIssue=Protection.Missing("Review AppLocker policy, service and account membership. Prior rules may remain.");
        }

        // Only a locally reviewed, offline-only account within two minutes of
        // its cutoff needs this extra read. The active console has one owner.
        var target=plans.SingleOrDefault(p=>device.Enforce && p.Intent.Offline.Length!=0 &&
            p.Intent.Launch && p.Intent.Internet && p.Intent.Allowed.Length==0 && catalog.Network);
        if(target==null || internetIssue!=null || launchIssue!=null)workspace=null;
        else
        {
            var paths=catalog.Executables.Where(file=>target.Intent.Offline.Contains(ProgramCatalog.Name(file))).ToArray();
            var key=target.Intent.Key+JsonSerializer.Serialize(paths);
            if(paths.Length==0)workspace=null;
            else if(workspace is not {} last || last.Key!=key || now>=last.Next || last.Next>now.AddSeconds(25))
            {
                workspace=null;
                try
                {
                    var xml=await Script("InspectWorkspace",stopping);
                    var support=OfflineWorkspace.Infrastructure(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                        Path.Combine(AppContext.BaseDirectory,"FamilyCompanion.exe"));
                    var proof=OfflineWorkspace.Inspect(xml,target.Intent.Child.Sid,paths,now,support);
                    workspace=(key,now.AddSeconds(25),proof);
                }
                catch(Exception e) when(!stopping.IsCancellationRequested)
                {
                    workspace=(key,now.AddSeconds(25),null);
                    log.LogWarning("Cannot verify exempt programs ({Kind})",e.GetType().Name);
                }
            }
            if(workspace?.Proof!=null && !InternetRules.Matches(filters))workspace=null;
        }

        receipts=plans.ToDictionary(p=>p.Intent.Child.Id,p=>
        {
            var launch=launchIssue ?? (prior && !following ? Protection.Missing("Manual AppLocker rules. Review or restore on the PC.") :
                !p.Intent.Launch ? Protection.Off() :
                !device.Enforce ? Protection.Pending("Preview only") :
                !following ? Protection.Missing("Review and authorize AppLocker on the PC.") :
                p.UnknownLaunch.Length>0 ? Protection.Missing("Only dashboard limits for "+string.Join(", ",p.UnknownLaunch.Take(5))) :
                Protection.Applied($"AppLocker · installer restrictions and {p.Launch.Blocked.Length} executable blocks"));
            var internet=internetIssue ?? (!p.Intent.Internet ? Protection.Off() :
                !device.Enforce ? Protection.Pending("Preview only") :
                !catalog.Network ? Protection.Missing("Authorize per-account network rules on the PC.") :
                p.UnknownInternet.Length>0 ? Protection.Missing("Blocked until reviewed on the PC · "+string.Join(", ",p.UnknownInternet.Take(5))) :
                Protection.Applied($"IPv4 and IPv6 · {p.Internet.Allowed.Length} approved paths"+(p.Intent.Suspended?" · Chrome suspended":"")));
            var proof=p==target?workspace?.Proof:null;
            return new AccessReceipt(p.Intent.Key,launch,internet,DateTimeOffset.UtcNow){Workspace=proof};
        });
    }

    internal static async Task<string> Script(string action,CancellationToken stopping)
    {
        Guard.That(action is "CheckRoster" or "Sync" or "InspectWorkspace","Unknown review operation.");
        var file=Path.Combine(AppContext.BaseDirectory,"support","Application-Control.ps1");
        var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=action=="InspectWorkspace",
            ArgumentList={"-NoProfile","-NonInteractive","-File",file,"-Computer",Environment.MachineName,"-Action",action}
        };
        if(start.RedirectStandardOutput)start.StandardOutputEncoding=System.Text.Encoding.UTF8;
        using var process=Process.Start(start) ?? throw new IOException("Could not start the policy check.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        var result=start.RedirectStandardOutput?process.StandardOutput.ReadToEndAsync(timeout.Token):null;
        try{await process.WaitForExitAsync(timeout.Token);}
        catch(OperationCanceledException){if(!process.HasExited)process.Kill(true);throw;}
        if(process.ExitCode!=0)throw new IOException("Windows policy review failed.");
        return result==null?"":await result;
    }
}
