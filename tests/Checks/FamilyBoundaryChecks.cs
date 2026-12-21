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

        foreach(bool personal in new[]{false,true})
        {
            var room=new Files(Path.Combine(root,personal?"charge-each":"charge-joint"));
            Directory.CreateDirectory(room.PathOf("control"));
            Directory.CreateDirectory(room.PathOf("reports"));
            Files.Write(room.PathOf("device.json"),device);
            Files.Write(room.PolicyFile,policy);
            var db=room.History;
            db.Save(Usage.Empty(),[],day);
            Policy Latest()=>room.LoadPolicy(device);
            db.Submit("mia","together","noah",now,zone:zone,latest:Latest,explanation:"Movie night");
            var request=db.Requests("mia").Single();
            var parent=new Control(device,room,new TestTime(now),true);
            parent.Apply("mia",new(1,"approve",RequestId:request.Id,Minutes:15,Personal:personal,Note:"Enjoy!"),"Jamie");
            var approved=Latest();
            db.RecordAnswers(approved);
            check(approved.Live?.Joint is {Host:"mia",Members:["mia","noah"]} session &&
                session.Personal==personal && session.Until==now.AddMinutes(15) &&
                db.Requests("mia").Single() is {Actor:"Jamie",Note:"Enjoy!",Status:"approved",Explanation:"Movie night"},
                $"Together approval records the parent's choice and both messages (personal={personal})");
            Reject(()=>db.Submit("mia","together","noah",now.AddMinutes(2),zone:zone,latest:Latest),
                "an active Together session cannot generate a second request");
            var measured=Usage.Empty();
            var meter=new Meter(measured,zone,db);
            List<Slice> samples=[];
            for(int i=0;i<=3;i++)meter.Sample("mia",now.AddSeconds(i*5),1,"paint",samples,policy:approved);
            db.Save(measured,samples,day);
            var loaded=db.Snapshot();
            var spent=db.Ledger(day,loaded);
            check(loaded.Seconds("mia",day)==15 && loaded.Seconds("noah",day)==0 &&
                spent.Regular("mia",15)==(personal?15:0) && spent.Regular("noah",0)==(personal?15:0) &&
                spent.Get("mia","pool","movie")== (personal?0:15) && spent.Get("noah","pool","movie")==0 &&
                spent.Get("noah","guestApp","paint")==15 && db.Spans("mia",day) is [{Seconds:15}],
                $"reloaded history bills the selected allowance and keeps one physical session (personal={personal})");
            var hostWeek=db.Digest("mia",day,zone);
            var guestWeek=db.Digest("noah",day,zone);
            var activeGroup=BudgetEngine.Evaluate(approved,"mia",now.AddSeconds(15),zone,spent,k=>db.Totals(k,day,spent));
            check(hostWeek is {Hosted:15,Joined:0,Seconds:15} && guestWeek is {Hosted:0,Joined:15,Seconds:0} &&
                activeGroup.View.Group is {Remaining:885,Members:["mia","noah"]} currentGroup && currentGroup.Personal==personal &&
                activeGroup.View.Together is {Hosted:15,Joined:0} &&
                BudgetEngine.Pool(approved,"noah",spent,true) is {Hosted:0,Joined:15},
                "daily and weekly reports distinguish hosting from joining without duplicating the physical total");
            check(db.Digest("mia",day.AddDays(6),zone).Hosted==15 &&
                db.Digest("noah",day.AddDays(7),zone).Joined==0 && db.Digest("mia",day.AddDays(-1),zone).Hosted==0,
                "the selected week includes the first and last days and excludes adjacent activity");
            check(db.Submit("mia","together","noah",now.AddMinutes(15),zone:zone,latest:Latest)==History.RequestSent,
                "a new Together request is possible at the exact end of an approved session");
        }

        history.Weekly("mia",day.AddDays(3),now.AddDays(3));
        var alert=history.NewestEvent();
        check(history.WeeklyEvent(device,alert)==("mia",day.AddDays(-1)) &&
            history.WeeklyEvent(device with {Children=[device.Children[1]]},alert)==null &&
            history.ProgramEvent(device,alert)==null,"a weekly link requires a known child and resolves the previous Sunday");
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
        var plain=Plan(home with {Features=new()});
        check(Send(plain,new("status")).Family==null,"hide all family options when disabled");
        var onlyProfiles=Send(Plan(home with {Features=new(Profiles:true)}),new("status")).Family;
        var onlyExplanations=Send(Plan(home with {Features=new(Explanations:true)}),new("status")).Family;
        check(onlyProfiles is {Profile:"Everyday",Categories.Length:0,Explain:false} &&
            onlyExplanations is {Profile:null,Categories.Length:0,Explain:true},
            "Chrome profile and explanation controls are independent");
        var catchAll=Plan(home with {Features=new(Budgets:true),Categories=[..home.Categories,new("other","Other",20,[],[])]});
        var browserRules=Send(catchAll,new("status")).Family;
        check(browserRules is {Profile:null,Categories.Length:4} &&
            browserRules.Categories.Single(c=>c.Fallback).Id=="other" &&
            browserRules.Categories.Single(c=>c.Id=="games").Sites is ["games.example"] &&
            browserRules.Categories.Single(c=>c.Id=="school") is {Remaining:null,Sites.Length:2},
            "Chrome receives exact category domains, unlimited exceptions and the fallback");
        ChromeCategory[] Restrictions(ChildOptions options)=>Send(catchAll with {Rules=new(catchAll.Rules)
            {["mia"]=catchAll.Rules["mia"] with {Options=options}}},new("status")).Family!.Categories;
        var withoutHistory=Restrictions(new(WebHistory:false));
        var withoutSites=Restrictions(new(WebHistory:true,Websites:false));
        check(withoutHistory.Length==3 && withoutHistory.All(c=>c.Remaining!=null) &&
            withoutHistory.Concat(withoutSites).All(c=>c.Sites.Length==0 && !c.Fallback),
            "Chrome gets no site assignments when history or website controls are off");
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
        Reject(()=>Send(policy,new("category","school")),"cannot request more time for an unlimited category");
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
        check(history.Pending(now,zone)==4 && history.Pending(now.AddDays(1),zone)==1,
            "the notification badge drops expired one-time requests before the next worker check");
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
        var exact=new FamilyLive(new(){{"mia",new("free",now.AddSeconds(2))}},[]);
        check(Seconds(policy with {Live=exact},now) is [{Seconds:2,Segment.Profile:"Free time"},{Seconds:3,Segment.Profile:"Homework"}],
            "a billed second exactly at expiry belongs to the next profile with no redundant split");
        var joint=new Joint("film","movie","mia",["mia","noah"],false,now,now.AddMilliseconds(1800));
        Files.Write(files.PolicyFile,policy with {Live=FamilyLive.Empty with {Joint=joint}});
        using(var live=LiveView.Create(device,files,true))
            check((live.Ask(child,"demo") as Microsoft.AspNetCore.Http.IStatusCodeHttpResult)?.StatusCode==422,
                "an approved together session disables a new Live View at the service boundary");
        Files.Write(files.PolicyFile,policy);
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
        var revision=files.LoadPolicy(device).Revision;
        control.Apply("mia",new(revision,"family",Family:policy.Plan));
        JsonElement Dashboard(bool demo=false)=>JsonSerializer.SerializeToElement(
            new Control(device,files,new TestTime(now),demo).Dashboard(),Files.Json).GetProperty("children")[0];
        check(Dashboard().GetProperty("partners").EnumerateArray().Select(p=>p.GetString()).SequenceEqual(["noah"]),
            "the dashboard lists eligible siblings and excludes the requesting child");
        var current=files.LoadPolicy(device);
        var offline=current.Rules["mia"] with {Options=new(ProgramControl:true,InternetControl:true),
            InternetApps=[],School=new(1,"08:00","18:00")};
        current.Rules["mia"]=offline;
        Files.Write(files.PolicyFile,current);
        var usage=Usage.Empty() with {Updated=now,Revision=current.Revision};
        usage.Days["mia"]=new(){{day,60}};
        bool OfflineView(Protection label,int rev,bool demo=false)
        {
            var off=Protection.Off();
            usage.Now["mia"]=new("active","written",App:"winword",Coverage:new(off,off,label,off,off,off));
            history.Save(usage with {Revision=rev},[],day);
            return Dashboard(demo).GetProperty("time").GetProperty("exemptOnly").GetBoolean();
        }
        check(OfflineView(Protection.OfflineOnly,current.Revision) &&
            !OfflineView(Protection.Applied("Launch rules"),current.Revision) &&
            !OfflineView(Protection.OfflineOnly,current.Revision-1) &&
            !OfflineView(Protection.OfflineOnly,current.Revision,true),
            "only a live worker receipt matching this policy can display offline-only access");
        var entry=JsonSerializer.SerializeToNode(FamilySettings.From(policy),Files.Json)!.AsObject();
        entry["family"]!["children"]!["mia"]!["features"]!.AsObject().Remove("exemptions");
        var config=files.PathOf("draft.json");
        File.WriteAllText(config,entry.ToJsonString());
        Reject(()=>FamilySettings.Read(config),"incomplete schema 3 imports cannot reset a family switch");
    }
}
