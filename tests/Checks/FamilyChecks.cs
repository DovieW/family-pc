using FamilyPC;
using System.Text.Json;

internal static class FamilyChecks
{
    public static void Run(string root,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(root,"family"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var history=files.History;
        var time=new DateTimeOffset(2027,2,8,15,20,0,TimeSpan.Zero);
        var day=DateOnly.FromDateTime(time.Date);
        var zone=device.Zone();
        var clock=new TestTime(time);
        var control=new Control(device,files,clock,true);
        var plan=Demo.Examples();
        var config=plan.For("mia");
        var family=files.LoadPolicy(device) with {Family=plan};
        family.Rules["mia"]=family.Rules["mia"] with {Options=new(WebHistory:true)};
        family.Rules["noah"]=family.Rules["noah"] with {Paused=false};
        family.Validate(device);
        Files.Write(files.PolicyFile,family);
        var current=family.Resolve("mia",time,zone);
        check(current.Id=="study" && current.Rule.Sites.SequenceEqual(family.Rules["mia"].Sites),"profile inherits everyday rules");
        check(family.Resolve("mia",time.AddMinutes(40),zone).Id=="free" &&
            config.Next(time,zone)==new Transition(time.AddMinutes(40),"Free time"),"end-exclusive schedule and upcoming profile");
        check(config.Next(time.AddMinutes(-80),zone)?.Name=="Free time","opening boundary inclusive");
        var vacation=config with {Schedule=[..config.Schedule,new("trip","00:00","24:00",From:day,To:day.AddDays(2))]};
        vacation.Validate(current.Rule);
        Resolved Pick(DateTimeOffset at,Activation? m=null)=>vacation.Resolve(current.Rule,at,zone,m);
        check(Pick(time).Name=="Vacation" && Pick(time.AddDays(2)).Rule.Day(day.AddDays(2)).Minutes==180 &&
            Pick(time.AddDays(3)).Id=="study","vacation includes final date then falls back");
        var manual=new Activation("free",time.AddMinutes(20));
        check(Pick(time,manual).Id=="free" && Pick(manual.Until,manual).Id=="trip","manual override expires at exact boundary");
        check((vacation with {Features=new()}).Resolve(current.Rule,time,zone,manual).Id=="everyday","disabled profile ignores timers");
        check((config with {Features=new(Profiles:true)}).Resolve(current.Rule,time,zone,manual).Id=="free",
            "manual profiles work independently of weekly schedules");
        void Invalid(Action a,string label)
        {
            try {a();}catch(InvalidDataException){check(true,label);return;}
            check(false,label);
        }
        Invalid(()=>(config with {Schedule=[..config.Schedule,new("free","15:00","16:00","Monday")]}).Validate(current.Rule),"reject schedule overlap");
        Invalid(()=>(config with {Categories=[..config.Categories,new("dup","Another",10,["blocks"],[])]}).Validate(current.Rule),"reject duplicate category membership");
        Invalid(()=>(plan with {Pools=[..plan.Pools,plan.Pools[0] with {Id="clash"}]}).Validate(family),"reject overlapping pools");
        check(current.Classify("chrome","news.typing.com")?.Id=="school" && current.Classify("chrome","nottyping.com")==null,
            "domain suffix at label boundary");
        var ledger=new DayLedger(day);
        Evaluation Eval(Policy p,DateTimeOffset at,string app="blocks",string? site=null)=>
            BudgetEngine.Evaluate(p,"mia",at,zone,ledger,_=>new([],[]),app,site);
        check(!Eval(family,time).View.Allowed && Eval(family,time).BlockedApps.Contains("blocks"),"homework blocks games immediately");
        ledger.Set("mia","category","games",45*60);
        check(!Eval(family,time.AddHours(1)).View.Allowed,"profile switch keeps category seconds at cutoff");
        ledger.Set("mia","category","games",45*60-1);
        check(Eval(family,time.AddHours(1)).View.Allowed,"last category second is available");
        var notice=new Warnings();
        var sample=Eval(family,time.AddHours(1));
        check(notice.Check(sample,time.AddHours(1),zone)?.Contains("Games")==true && notice.Check(sample,time.AddHours(1),zone)==null,
            "category warnings do not repeat");
        ledger.Set("mia","category","games",0);
        notice.Check(Eval(family,time.AddHours(1)),time.AddHours(1),zone);
        check(notice.Check(sample,time.AddHours(1),zone)!=null,"added time rearms warning");
        ledger.Set("mia","pool","afternoon",135*60);
        check(Eval(family,time).Decision.Reason=="limit" && BudgetEngine.Pool(family,"noah",ledger)?.Remaining==45*60,
            "one sibling cannot consume another reservation");
        ledger.Set("mia","pool","afternoon",0);
        ledger.Set("noah","pool","afternoon",60*60);
        check(BudgetEngine.Pool(family,"mia",ledger) is {Reserved:2700,Flexible:4500,Remaining:7200},"reserved time spent first");
        ledger=new(day);
        var extra=family with {Family=plan with {Pools=[new("extra","Extra","extra",10,new(){{"mia",0},{"noah",0}})]}};
        ledger.Allocate(new("mia",day,15,"paint",10),90*60-5,extra,time,zone);
        check(ledger.Get("mia","pool","extra")==5 && Eval(extra,time).Decision.Remaining==595,"crossing personal limit spends only overflow");
        var topUp=extra with {Rules=new(extra.Rules){["mia"]=extra.Rules["mia"] with {BonusDate=day,BonusMinutes=15}}};
        check(Eval(topUp,time).Decision.Remaining==595+15*60 && ledger.Regular("mia",5405)==5400,
            "shared extra minutes never consume a later personal top-up");
        var larger=extra with {Live=new(new(){{"mia",new("trip",time.AddMinutes(30))}},[])};
        check(Eval(larger,time).Decision.Remaining==595+90*60,
            "a larger profile preserves all minutes already paid from the extra pool");
        ledger.Set("mia","pool","extra",600);
        check(Eval(extra,time).Decision.Reason=="limit","extra pool exhausted");
        ledger=new(day);
        var joint=new Joint("film","movie","mia",["mia","noah"],false,time,time.AddHours(1));
        var group=family with {Live=FamilyLive.Empty with {Joint=joint}};
        ledger.Allocate(new("mia",day,15,"paint",12),0,group,time,zone);
        check(ledger.Regular("mia",12)==0 && ledger.Get("mia","pool","movie")==12 &&
            ledger.Get("noah","pool","movie")==0,"joint allowance bills once");
        check(!Eval(group,time,"chrome","typing.com").Effective.Sites.Contains("khanacademy.org"),"together intersects site permissions");
        ledger.Allocate(new("mia",day,15,"paint",12),12,group with {Live=group.Runtime with {Joint=joint with {Personal=true}}},time,zone);
        check(ledger.Regular("mia",24)==12 && ledger.Regular("noah",0)==12,"personal session counts both children");
        var paused=group with {Rules=new(group.Rules){["noah"]=group.Rules["noah"] with {Paused=true}}};
        check(Eval(paused,time).EndJoint && BudgetEngine.Session(group,"mia",joint.Until)==null,"joint session ends on pause or expiry");
        check(Eval(paused,time) is {Decision.Reason:"paused",Decision.Remaining:0,View.Allowed:false,Effective.ShareMode:"off"} &&
            Eval(group,joint.Until) is {EndJoint:true,Decision.Reason:"paused",View.Allowed:false},
            "an ended group waits for the lock instead of giving both siblings host access");
        var strict=group with {Rules=new(group.Rules){
            ["mia"]=group.Rules["mia"] with {BlockStorage=false,Options=new ChildOptions(WebHistory:true,Accounting:"input",
                RequireCompanion:false,BlockIncognito:false,IdleLockMinutes:20,InactiveMinutes:2,InternetControl:true),
                InternetApps=["chrome","paint"],Grants=[new("companionRecovery","",time.AddMinutes(10)),
                    new("chromeRecovery","",time.AddMinutes(10)),new("internet","paint",time.AddMinutes(5))]},
            ["noah"]=group.Rules["noah"] with {School=new(120,"08:00","15:23"),Apps=new(){{"paint",0}},InternetApps=["chrome"],
                Options=new ChildOptions(Accounting:"unlocked",IdleLockMinutes:5,BlockGuest:true,RequireChrome:true,ProgramControl:true,
                    InternetControl:true,InactiveMinutes:5,WebHistory:true,FullHistory:true)}}};
        var combined=Eval(strict,time,"paint");
        check(combined.View is {Allowed:false} && combined.Effective is {ShareMode:"off",BlockStorage:true,Network:["chrome"]} &&
            combined.BlockedApps.Contains("paint") && combined.Effective.Active(time).Length==0,
            "the host cannot weaken the guest's program, recovery, USB, network or sharing restrictions");
        var options=combined.Effective.Controls;
        check(BudgetEngine.Monitoring(strict,"mia",joint)==options &&
            options is {RequireChrome:true,RequireCompanion:true,ProgramControl:true,BlockIncognito:true,BlockGuest:true,
                IdleLockMinutes:5,InactiveMinutes:5,WebHistory:true,FullHistory:false,Accounting:"unlocked"},
            "shared accounting follows the stricter timer and preserves host privacy");
        check(combined.Decision.Remaining==180 && new Warnings().Check(combined,time,zone)?.Contains("Together time · 3 min")==true &&
            Eval(strict,time.AddMinutes(3)) is {EndJoint:true,Decision.Reason:"schedule",View.Allowed:false},
            "a guest closing window warns the host and ends the session at the scheduled time");
        ledger.Set("noah","category","movies",29*60);
        var movie=Eval(strict,time,"chrome","video.example");
        check(movie.View.GroupActivityRemaining==60 && new Warnings().Check(movie,time,zone)?.Contains("Together activity · 1 min")==true,
            "a guest activity approaching its own limit warns the host");
        ledger.Set("mia","pool","movie",90*60);
        check(Eval(group,time) is {EndJoint:true,Decision.Reason:"limit",PersonalTopUpUseful:false},
            "the group cannot keep watching after joint time runs out by asking for host minutes");
        ledger.Set("mia","pool","afternoon",135*60);
        check(Eval(family,time).PersonalTopUpUseful==false,"no automatic personal request when the shared cap is binding");
        var usage=Usage.Empty();
        var meter=new Meter(usage,zone,history);
        List<Slice> pending=[];
        for(int i=0;i<=4;i++)meter.Sample("mia",time.AddSeconds(i*5),1,"winword",pending,policy:family);
        history.Save(usage,pending,day);
        ledger=history.Ledger(day,history.Snapshot());
        check(usage.Seconds("mia",day)==20 && ledger.Regular("mia",20)==0 && ledger.Get("mia","category","school")==20,
            "exempt activity counted in reports only");
        check(history.Spans("mia",day) is [{Seconds:20,Profile:"Homework",App:"winword"}],"adjacent intervals merge");
        check(history.Digest("mia",day,zone).Seconds==20,"weekly digest physical time");
        var preview=control.Simulate("mia",new(day,"15:20","blocks",Used:10));
        check(!preview.View.Allowed && files.LoadPolicy(device).Revision==1,"simulation resolves real rules without writes");
        var draft=ProfileSettings.From(family.Rules["mia"]) with {Options=new(WebHistory:true,InternetControl:true),InternetApps=["paint"]};
        var net=control.Simulate("mia",new(day,"15:20","paint",Everyday:draft,Access:"internet"));
        var deniedNet=control.Simulate("mia",new(day,"15:20","winword",Everyday:draft,Access:"internet"));
        var typing=control.Simulate("mia",new(day,"15:20",Site:"typing.com",Everyday:draft));
        check(net.View is {Allowed:true,Explanation:"paint is on the internet allowlist"} &&
            deniedNet.View is {Allowed:false,Explanation:"winword is outside the internet allowlist"} &&
            typing.View is {Allowed:false,Explanation:"chrome is outside the internet allowlist"},
            "the simulator separates program launch, internet access and the browser's network access");
        check(control.Simulate("mia",new(day,"15:20",Access:"usb")) is {View.Allowed:false,View.Explanation:"USB storage is blocked"} &&
            control.Simulate("mia",new(day,"15:20",Access:"usb",Everyday:draft with {BlockStorage=false})) is {View.Allowed:true},
            "USB simulation evaluates the proposed storage rule without changing it");
        check(control.Simulate("mia",new(day,"06:00",Access:"usb",Everyday:draft with {BlockStorage=false})) is
            {View.Allowed:false,Decision.Reason:"schedule"},"a simulated USB approval cannot override the schedule");
        check(!control.Simulate("mia",new(day,"15:20",Everyday:draft with {Options=new(Activity:false)})).Limited,
            "disabled accounting shows no daily limit");
        Invalid(()=>control.Simulate("mia",new(day,"15:20",Access:"internet")),"internet simulation requires an application");
        Invalid(()=>control.Simulate("mia",new(day,"15:20",Access:"unsupported")),"reject unknown simulation modes");
        Invalid(()=>control.Simulate("mia",new(day,"15:20",Categories:new(){{"old",15}})),"reject stale category overrides");
        var noSimulation=family with {Family=plan with {Children=new(plan.Children)
            {["mia"]=config with {Features=config.Features with {Simulator=false}}}}};
        Files.Write(files.PolicyFile,noSimulation);
        Invalid(()=>control.Simulate("mia",new(day,"15:20",Draft:plan)),"a draft cannot re-enable a disabled simulator");
        Files.Write(files.PolicyFile,family);
        history.Event("mia","blocked","app","paint",time,"Program limit");
        history.Event("noah","blocked","app","letters",time);
        history.Event("mia","requested","usb","",time);
        check(history.Timeline("mia",zone,blockedOnly:true).Items is [{Target:"paint",Note:"Program limit"}],
            "recent restrictions filter by child and event independently of timeline recording");
        var serial=JsonSerializer.Serialize(FamilySettings.From(group),Files.Json);
        check(!serial.Contains("film") && !serial.Contains("S-1-") && serial.Contains("Homework"),"only portable configuration exported");
        var old=FamilySettings.From(family) with {Schema=2,Family=null};
        check(old.Merge(family,device).Plan.For("mia").Profiles.Length==3,"schema 2 import preserves profiles");
        Policy Latest()=>files.LoadPolicy(device);
        history.Submit("mia","profile","free",time,zone:zone,latest:Latest,explanation:"Project finished");
        var request=history.Requests("mia").Single(w=>w.Kind=="profile");
        check(request.Explanation=="Project finished","child explanation survives a reload");
        control.Apply("mia",new(1,"approve",RequestId:request.Id,Minutes:10),"Alex");
        history.RecordAnswers(Latest());
        check(Latest().Resolve("mia",time,zone).Id=="free" && history.Requests("mia").First().Actor=="Alex","named approval starts one-time profile");
        control.Apply("mia",new(2,"credit",Minutes:15,Key:"games"));
        check(Eval(Latest(),time).View.Categories.Single(c=>c.Id=="games").Minutes==60,"one category gets extra time today");
        control.Apply("mia",new(3,"joint",Members:["noah"],Minutes:20,Personal:true));
        check(Latest().Live?.Joint is {Personal:true},"parent can opt into personal charging");
        Invalid(()=>control.Apply("mia",new(4,"joint",Members:["noah"])),"reject overlapping sessions");
        control.Apply("mia",new(4,"endJoint",Key:Latest().Live!.Joint!.Id));
        control.Apply("mia",new(5,"blockSite",Site:"games.example"),"Jamie");
        var edit=history.Edits().First();
        check(edit.Actor=="Jamie" && edit.Restorable && history.ReviewEdit(edit.Id,Latest()).Preview.Changes.Length==1,"review configuration history");
        control.Apply("mia",new(6,"pause",true));
        control.Apply("mia",new(7,"restore",Edit:edit.Id));
        check(Latest().Revision==8 && Latest().Rules["mia"].Paused && Latest().Rules["mia"].BlockedSites?.Length==0 &&
            history.Requests("mia").First().Status=="approved" && history.Spans("mia",day).Length==1,"undo keeps pause, usage and approvals");
        control.Apply("mia",new(8,"blockSite",Site:"games.example"));
        var revision=history.Edits().First();
        control.Apply("mia",new(9,"app",App:"paint",Minutes:30));
        var selection=history.ReviewEdit(revision.Id,Latest()).Preview.Changes.Single(x=>x.Path.EndsWith("blockedSites")).Path;
        control.Apply("mia",new(10,"restore",Edit:revision.Id,Paths:[selection]));
        check(Latest().Rules["mia"].Apps?["paint"]==30 && Latest().Rules["mia"].BlockedSites?.Length==0,
            "restore selected settings without replacing later edits");
        control.Message("mia","See you at six","Jamie");
        var letter=history.Letters("mia").Single();
        history.ChildAction("noah",config.Features,"read",letter.Id.ToString(),time);
        check(history.Letters("mia")[0].Read==null && history.Letters("noah").Length==0,"message isolation");
        history.ChildAction("mia",config.Features,"read",letter.Id.ToString(),time);
        check(history.Letters("mia")[0].Read!=null,"read receipt");
        history.ChildAction("mia",config.Features,"wish-game","Space",time);
        check(history.Wishes("mia").Length==1 && history.Wishes("noah").Length==0 && history.Requests("mia").Length==1,
            "wish list separate from approval inbox");
        var phones=new Pairings(files,clock);
        var alex=phones.CreateParent("Alex");
        var jamie=phones.CreateParent("Jamie");
        var first=phones.Redeem(phones.Issue(alex))!;
        var second=phones.Redeem(phones.Issue(jamie))!;
        check(phones.Name(phones.Find(first)!)=="Alex" && phones.Name(phones.Find(second)!)=="Jamie","pairing binds a parent");
        phones.RemoveParent(alex);
        check(phones.Find(first)==null && phones.Find(second)!=null,"removing a parent affects only their phones");
    }
}
