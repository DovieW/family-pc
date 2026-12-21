using FamilyPC;
using System.Diagnostics;
using System.Text.Json;

internal static class Endurance
{
    // Accelerate a household clock while doing real disk I/O, policy evaluation,
    // browser reports, child handoffs and reads against an isolated database.
    internal static void Run(int hours)
    {
        if(hours is <1 or >24*31)throw new ArgumentOutOfRangeException(nameof(hours));
        var temp=Directory.CreateTempSubdirectory("family-pc-soak-");
        try { Exercise(temp.FullName,hours); }
        finally { temp.Delete(true); }
    }

    private static void Exercise(string root,int hours)
    {
        var start=new DateTimeOffset(2026,12,15,0,0,0,TimeSpan.Zero);
        var files=new Files(root);
        Demo.Create(files);
        var device=files.LoadDevice();
        var policy=files.LoadPolicy(device) with {Family=Demo.Examples()};
        foreach(var child in device.Children)
            policy.Rules[child.Id]=policy.Rules[child.Id] with {
                Paused=false,Apps=new(){{"paint",30}},SiteLimits=new(){{"typing.com",15}},
                Options=new(WebHistory:true,FullHistory:true,RequireChrome:true,InternetControl:true),
                InternetApps=["chrome"]};
        Files.Write(files.PolicyFile,policy);
        var path=files.PathOf("reports/family.db");
        File.Delete(path);
        var usage=Usage.Empty() with {Revision=policy.Revision};
        var meter=new Meter(usage,device.Zone(),files.History);
        var history=files.History;
        var today=DateOnly.FromDateTime(start.Date);
        history.Save(usage,[],today);
        var browser=new BrowserActivity();
        var expected=new Dictionary<(string Child,DateOnly Date),int>();
        var pending=new List<Slice>();
        var recovery=device.Children.ToDictionary(c=>c.Id,_=>new Recovery());
        var status=Protection.Pending("Fixture");
        var clock=new TestTime(start);
        var admin=new Control(device,files,clock,false);
        using var process=Process.GetCurrentProcess();
        var timer=Stopwatch.StartNew();
        int writes=0,reads=0,blocked=0,baselineHandles=0;
        long baselineMemory=0,baselinePrivate=0,maxManagedGrowth=0,maxPrivateGrowth=0;
        int maxHandleGrowth=0;
        var startCpu=process.TotalProcessorTime;
        // One hour for cache warmup is excluded from the trend.
        for(int sample=0;sample<hours*720;sample++)
        {
            var now=clock.Time=start.AddSeconds(sample*5);
            var day=DateOnly.FromDateTime(now.DateTime);
            var current=files.LoadPolicy(device);
            int hour=sample/720;
            int tick=sample%720;
            for(int n=0;n<device.Children.Length;n++)
            {
                var kid=device.Children[n];
                var rule=current.Rules[kid.Id];
                bool active=hour%2==n && tick<600;
                var app=!active?null:tick%60<40?"chrome":"paint";
                bool chrome=app=="chrome";
                if(chrome && tick%4==0)
                    browser.Accept(kid.Id,rule.Controls,new("2.1.0",true,tick%8==0,
                        $"https://typing.com/lesson/{sample/20}","Keyboard practice",Source:"11111111111111111111111111111111"),now,true,history,device.Zone());
                if(!chrome)browser.Clear(kid.Id);
                var report=browser.Read(kid.Id);
                var seconds=meter.Sample(kid.Id,now,active?n+1:null,app,pending,report?.Page,current);
                if(active && tick>0)expected[(kid.Id,day)]=expected.GetValueOrDefault((kid.Id,day))+5;
                var state=recovery[kid.Id].Check(rule,now,true,active,active,chrome,report?.Alive(now)==true,report?.Version);
                var ledger=meter.Ledger(day);
                var evaluation=BudgetEngine.Evaluate(current,kid.Id,now,device.Zone(),ledger,
                    id=>history.Totals(id,day,ledger,pending),app,report?.Page?.Page.Host);
                if(ledger.Get(kid.Id,"physical")!=seconds)throw new Exception("Ledger and physical time differ");
                var effective=evaluation.Effective;
                var limits=new AppState(evaluation.Decision.Remaining,evaluation.BlockedApps.ToHashSet());
                if(effective.BlockedSites!.Contains("typing.com") || limits.Restricted.Contains("paint"))blocked++;
                _=AccessIntent.For(kid,effective,limits,state.PauseChrome);
                usage.Now[kid.Id]=new(active?"active":"away","preview",App:app,Companion:active,
                    Coverage:new(state.ChildApp,state.Extension,status,status,status,status,report?.Page?.Page.Host,report?.Playing??false));
                if(state.PauseChrome || state.Lock)throw new Exception("Unexpected synthetic lock");
            }
            if(sample%3==2)
            {
                usage=usage with {Updated=now};
                history.Save(usage,pending,day);
                writes++;
                pending.Clear();
            }
            if(tick%12==11)
            {
                _=JsonSerializer.SerializeToUtf8Bytes(admin.Dashboard(),Files.Json);
                _=history.Report("mia",day.AddDays(-6),day);
                reads++;
            }
            if(tick!=719)continue;
            if(history.Snapshot().Updated!=now || pending.Count!=0)throw new Exception("Worker snapshot lost");
            var memory=GC.GetTotalMemory(true);
            process.Refresh();
            var handles=process.HandleCount;
            var bytes=process.PrivateMemorySize64;
            if(hour==0){baselineHandles=handles;baselineMemory=memory;baselinePrivate=bytes;}
            maxManagedGrowth=Math.Max(maxManagedGrowth,memory-baselineMemory);
            maxHandleGrowth=Math.Max(maxHandleGrowth,handles-baselineHandles);
            maxPrivateGrowth=Math.Max(maxPrivateGrowth,bytes-baselinePrivate);
            Console.WriteLine(JsonSerializer.Serialize(new{hour=hour+1,handles,managed=memory,privateBytes=bytes,
                historyBytes=new FileInfo(path).Length,elapsed=timer.Elapsed.TotalSeconds}));
        }
        history.CheckIntegrity();
        foreach(var (key,total) in expected)
        {
            var stored=history.Day(key.Child,key.Date);
            var report=history.Report(key.Child,key.Date,key.Date);
            if(stored.Hours.Sum()!=total || report.Current.Total!=total ||
                report.Current.Websites.Sum(s=>s.Seconds)!=stored.Apps.Single(a=>a.App=="chrome").Seconds)
                throw new Exception("Archived totals changed during simulation");
        }
        if(blocked==0 || maxHandleGrowth>24 || maxManagedGrowth>12_000_000 || maxPrivateGrowth>128_000_000)
            throw new Exception("Missing limits or excessive sustained resource growth");
        Console.WriteLine(JsonSerializer.Serialize(new{simulatedHours=hours,passed=true,workerTicks=hours*720,writes,reads,blocked,
            chargedSeconds=expected.Values.Sum(),maxHandleGrowth,maxManagedGrowth,maxPrivateGrowth,
            cpuSeconds=(process.TotalProcessorTime-startCpu).TotalSeconds,elapsedSeconds=timer.Elapsed.TotalSeconds}));
    }
}
