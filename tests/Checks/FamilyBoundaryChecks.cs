using FamilyPC;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class FamilyBoundaryChecks
{
    public static void Run(string root,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(root,"boundaries-family"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var child=device.Children.Single(c=>c.Id=="mia");
        var history=files.History;
        DateTimeOffset now=new(2026,12,21,15,45,0,TimeSpan.Zero);
        var day=DateOnly.FromDateTime(now.Date);
        var zone=device.Zone();
        var policy=files.LoadPolicy(device) with {Family=Demo.Examples()};
        var home=policy.Plan.For("mia");
        policy.Rules["mia"]=policy.Rules["mia"] with {Options=new(WebHistory:true,SiteLimits:false)};
        policy.Rules["noah"]=policy.Rules["noah"] with {Paused=false};
        Files.Write(files.PolicyFile,policy);
        void Reject(Action action,string why)
        {
            try{action();}
            catch(Exception error)when(error is InvalidDataException or JsonException){check(true,why);return;}
            check(false,why);
        }
        Policy Plan(ChildPlan plan)=>policy with {Family=policy.Plan with {Children=new(policy.Plan.Children){["mia"]=plan}}};
        var noRequests=Plan(home with {Profiles=home.Profiles.Select(p=>p with {RequestKinds=["category"]}).ToArray()});
        var result=history.Submit("mia","together","mia,noah,noah",now,zone:zone,latest:()=>policy);
        var both=history.Requests("mia").Single();
        check(result==History.RequestSent && both.Target=="noah" && both.ForDisplay(home,device).Description()=="Together with Noah",
            "only selected siblings reach a Together request");
        Reject(()=>history.Submit("mia","together","mia",now,latest:()=>policy),"cannot ask to use Together alone");
        Reject(()=>history.Submit("mia","together","other",now,latest:()=>policy),"membership is required for a Together request");
        Reject(()=>history.Submit("mia","profile","study",now,latest:()=>noRequests),"a profile may restrict the request menu");
        Reject(()=>history.Submit("mia","profile","absent",now,latest:()=>policy),"request profiles must belong to the child");
        Reject(()=>history.Submit("mia","category","absent",now,latest:()=>policy),"request categories must belong to the child");
        var noGroup=policy with {Family=policy.Plan with {Pools=[policy.Plan.Pools[0]]}};
        Reject(()=>history.Submit("mia","together","noah",now,latest:()=>noGroup),"ordinary caps do not authorize group requests");

        var ledger=new DayLedger(day);
        Evaluation Rules(Policy p,string host)=>BudgetEngine.Evaluate(p,"mia",now,zone,ledger,_=>new([],[]),"chrome",host);
        var cut=Rules(policy,"play.games.example");
        check(cut.SiteReason("play.games.example")=="Games budget used up · Homework" &&
            !cut.View.Allowed && cut.View.Explanation=="Games budget used up","browser reason includes category and profile");
        var tabs=TabBudget.For(cut.Effective,cut.Exhausted,true,true,true);
        check(tabs is {OnlyAllowed:true} && tabs.Stopped.Contains("games.example") &&
            TabBudget.For(cut.Effective,cut.Exhausted,true,false,true)==null,
            "category cutoff works on open tabs without individual domain timers");
        var snap=new BudgetSnapshot(tabs!,now,day,true);
        var browser=new BrowserActivity();
        ChromeStatus Send(Policy p,ChromeRequest request)
        {
            var eval=Rules(p,"games.example");
            return ChromeRequests.Handle(JsonSerializer.SerializeToUtf8Bytes(request,ChromeRequests.Json),
                history,child,true,eval.Effective,eval.Decision,now,browser,true,zone,()=>p,snap,eval);
        }
        var signal=new BrowserSignal("2.2.0",true,Url:"https://play.games.example/",Blocked:true,
            Source:"12345678123456781234567812345678");
        var report=Send(policy,new("report",Signal:signal));
        check(report.Reporting?.Budget==tabs && report.Requests.Length==0 &&
            history.Timeline("mia",zone).Items.Any(e=>e.Event=="blocked" && e.Target=="play.games.example" && e.Note?.Contains("Games budget")==true),
            "Chrome delivers the category cutoff and keeps the actual reason in history");
        check(Send(noRequests,new("status")).Options is {Site:false,Time:false} &&
            Send(noRequests,new("profile","study")).Feedback!=History.RequestSent,"Chrome respects active profile permissions");
        var grant=policy with {Rules=new(policy.Rules){["mia"]=policy.Rules["mia"].Permit("site","games.example",now.AddHours(1),now)}};
        check(!Send(grant,new("status")).Approved.Contains("games.example"),
            "Chrome cannot replay a site grant over an exhausted category");
        var category=Send(policy,new("category","games",Explanation:"Group project"));
        check(category.Family is {Profile:"Homework",AskCategory:true} && category.Requests is
            [{Kind:"category",Target:"games",Label:"Games",Explanation:"Group project"}],"named Chrome category request and child explanation");
        var switching=Send(policy,new("profile","free"));
        check(switching.Requests.Any(w=>w.Label=="Free time") && switching.Requests.All(w=>w.Kind!="together"),
            "profile request reaches the Chrome inbox without sibling requests");
        var pending=history.Requests("mia");
        check(pending.Length==3 && pending.All(w=>w.IsPastDay(now.AddDays(1),zone)) &&
            pending.Single(w=>w.Kind=="category").ForDisplay(home,device).Label=="Games" &&
            pending.Single(w=>w.Kind=="profile").ForDisplay(home,device).Label=="Free time","all three one-time requests end at local midnight");
        history.ExpireTimeRequests(now.AddDays(1),zone);
        check(history.Requests("mia").All(w=>w.Status=="expired"),"settle group, profile and category requests at midnight");

        List<Slice> Seconds(Policy p,DateTimeOffset start)
        {
            List<Slice> pending=[];
            var meter=new Meter(Usage.Empty(),zone);
            meter.Sample("mia",start,1,"blocks",pending,policy:p);
            meter.Sample("mia",start.AddSeconds(5),1,"blocks",pending,policy:p);
            return pending;
        }
        var edges=Seconds(policy,now.AddMinutes(15).AddSeconds(-2));
        check(edges is [{Seconds:2,Segment.Profile:"Homework"},{Seconds:3,Segment.Profile:"Free time"}],
            "a poll crossing a scheduled profile boundary splits the measured interval");
        var run=new FamilyLive(new(){{"mia",new("free",now.AddMilliseconds(2250))}},[]);
        var manual=Seconds(policy with {Live=run},now);
        check(manual is [{Seconds:3,Segment.Profile:"Free time"},{Seconds:2,Segment.Profile:"Homework"}],
            "a fractional temporary deadline splits billing at the next measured second");
        var joint=new Joint("film","movie","mia",["mia","noah"],false,now,now.AddMilliseconds(1800));
        var grouped=Seconds(policy with {Live=FamilyLive.Empty with {Joint=joint}},now);
        check(grouped is [{Seconds:2,Segment.Joint:"film"},{Seconds:3,Segment.Joint:null}],
            "personal charges resume after a partial poll funded by a joint allowance");
        var days=new Meter(Usage.Empty(),zone);
        days.Ledger(day).Set("mia","category","games",11);
        _=days.Ledger(day.AddDays(1));
        check(days.Ledger(day).Get("mia","category","games")==11,"adjacent local days survive midnight billing");
        _=days.Ledger(day.AddDays(2));
        check(days.Ledger(day).Get("mia","category","games")==0,"old in-memory balances are evicted without touching stored totals");

        var abc=policy with {Rules=new(policy.Rules){["other"]=policy.Rules["mia"]}};
        ledger.Set("other","pool","afternoon",60*60);
        check(BudgetEngine.Pool(abc,"mia",ledger) is {Used:3600,Remaining:4500},"editing pool membership cannot refund time already spent");

        var control=new Control(device,files,new TestTime(now),true);
        control.Apply("mia",new(1,"activate",Minutes:40,Key:"free"));
        var active=files.LoadPolicy(device);
        var off=Plan(home with {Features=home.Features with {Profiles=false}});
        control.Import(FamilySettings.From(off),active.Revision);
        check(files.LoadPolicy(device).Live?.Manual.Count==0,"an import that disables profiles clears the override");
        var entry=JsonSerializer.SerializeToNode(FamilySettings.From(policy),Files.Json)!.AsObject();
        entry["family"]!["children"]!["mia"]!["features"]!.AsObject().Remove("exemptions");
        var config=files.PathOf("draft.json");
        File.WriteAllText(config,entry.ToJsonString());
        Reject(()=>FamilySettings.Read(config),"incomplete schema 3 imports cannot reset a family switch");
    }
}
