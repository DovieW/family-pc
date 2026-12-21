using FamilyPC;
using System.Text.Json;

internal static class EdgeChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(root,"edges"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var at=new DateTimeOffset(2026,12,21,0,0,0,TimeSpan.Zero);
        var day=DateOnly.FromDateTime(at.Date);
        var clock=new TestTime(at);
        var admin=new Control(device,files,clock,false);
        var db=files.History;
        Policy Policy()=>files.LoadPolicy(device);
        Rule Rule()=>Policy().Rules["mia"];
        void Save(Change edit)=>admin.Apply("mia",edit with {Revision=Policy().Revision});
        void Invalid(Action edit,string label)
        {
            try {edit();}
            catch(InvalidDataException) {check(true,label);return;}
            throw new Exception("Accepted "+label);
        }

        check(!new UpdateSettings("owner/app","",5,5).InWindow(5),"invalid empty update window stays closed");
        var options=new ChildOptions(SavedIdleMinutes:1,InactiveMinutes:1,WarningMinutes:1);
        options.Validate();
        (options with {SavedIdleMinutes=240,InactiveMinutes=60,WarningMinutes=60,Accounting="unlocked"}).Validate();
        (options with {Accounting="input"}).Validate();
        foreach(var bad in new[]{options with {SavedIdleMinutes=0},options with {SavedIdleMinutes=241},
            options with {InactiveMinutes=0},options with {InactiveMinutes=61},options with {WarningMinutes=0},
            options with {WarningMinutes=61},options with {Accounting="background"}})
            Invalid(bad.Validate,"invalid saved interval or accounting mode");
        check(!(options with {AskInternet=false,InternetControl=true}).CanAsk("internet") &&
            !options.CanAsk("internet") && (options with {InternetControl=true}).CanAsk("internet"),
            "requesting internet requires both controls");
        check(!Rule().Chargeable(TimeSpan.FromMinutes(3),false) &&
            Rule().Chargeable(TimeSpan.FromMinutes(3).Add(TimeSpan.FromTicks(-1)),false),
            "idle threshold stops counting at the exact boundary");
        new DayPlan(90,[new("00:00","12:00"),new("12:00","24:00")]).Validate();
        var setup=FamilySettings.From(Policy());
        var child=setup.Profiles["mia"];
        foreach(var missing in new[]{child with {Schedule=null},child with {InternetApps=null},child with {SiteLimits=null}})
        {
            var partial=setup with {Profiles=new(setup.Profiles){["mia"]=missing}};
            Invalid(()=>partial.Merge(Policy(),device),"incomplete child settings");
        }
        var pc=Policy() with { Computer=new(Inventory:false,Notifications:false) };
        var legacy=setup with { Schema=1 };
        check(legacy.Merge(pc,device).Checks is {Inventory:false,Notifications:false},
            "legacy computer import preserves v2 switches that were turned off");
        check(setup.Merge(pc,device).Checks is {Inventory:true,Notifications:true},
            "schema 2 explicitly replaces v2 computer switches");

        foreach(string action in new[]{"blockSite","unblockSite","addSite","removeSite","siteLimit"})
        {
            Save(new(0,"grant",Mode:"site",Key:"reading.example"));
            Save(new(0,action,Site:"reading.example",Minutes:5));
            check(!Rule().Has("site","reading.example",at),"explicit "+action+" retires temporary site access");
        }
        Save(new(0,"blockSite",Site:"reading.example"));
        Save(new(0,"grant",Mode:"site",Key:"reading.example",Minutes:60));
        Save(new(0,"grant",Mode:"site",Key:"reading.example",Minutes:15));
        check(Rule().Effective(at.AddMinutes(59)).Sites.Contains("reading.example") &&
            !Rule().Effective(at).BlockedSites!.Contains("reading.example") &&
            Rule().Effective(at.AddHours(1)).BlockedSites!.Contains("reading.example"),
            "a shorter grant preserves the existing deadline and releases the exact domain block");
        Save(new(0,"grant",Mode:"chromeRecovery",Minutes:60));
        db.ObservePermissions(Policy(),at);
        clock.Time=at.AddHours(1);
        Save(new(0,"pause",Paused:false));
        check(Rule().Grants?.Length==0,"next edit removes expired permission records");
        db.ObservePermissions(Policy(),clock.Time);
        check(db.Timeline("mia",device.Zone()).Items.Count(e=>e.Event=="expired")==2,
            "observer classifies the exact deadline as expiration");
        foreach(string kind in new[]{"chromeRecovery","companionRecovery"})
        {
            Invalid(()=>Save(new(0,"grant",Mode:kind,Minutes:61,Duration:"minutes")),
                kind+" cannot exceed one hour");
            Invalid(()=>Save(new(0,"grant",Mode:kind,Duration:"today")),
                kind+" cannot run until midnight");
            Save(new(0,"grant",Mode:kind,Minutes:60,Duration:"minutes"));
            var until=clock.Time.AddHours(1);
            check(Rule().Has(kind,"",until.AddTicks(-1)) && !Rule().Has(kind,"",until),
                kind+" accepts the explicit parent duration and ends exactly on the hour");
            Save(new(0,"revoke",Mode:kind));
        }
        foreach(int n in new[]{1,1440})
        {
            Save(new(0,"usb",Minutes:n));
            check(Rule().AllowStorageUntil==clock.Time.AddMinutes(n),"storage timer accepts "+n+" minutes");
        }
        Invalid(()=>Save(new(0,"usb",Minutes:0)),"zero storage duration");
        Invalid(()=>Save(new(0,"usb",Minutes:1441)),"excessive storage duration");
        Save(new(0,"usb",Minutes:15));
        check(Rule().AllowStorageUntil==clock.Time.AddDays(1),"approving less USB time preserves a longer existing timer");

        Wish Request(string kind)=>new("a",kind,"learn",at,at,0,"pending");
        foreach(var name in new[]{"site","internet","app"})
            check(Request(name).Approval(1)==new Change(1,"grant",Mode:name,Key:"learn"),
                "default "+name+" request is temporary");
        check(Request("internet").Approval(1,"permanent")==new Change(1,"internet",Paused:false,App:"learn") &&
            Request("usb").Approval(1,"permanent")==new Change(1,"usb",Paused:false),
            "permanent requests release storage and internet restrictions");
        db.Submit("mia","time",null,at);
        string id=db.Requests("mia").Single().Id;
        Invalid(()=>Save(new(0,"decline",RequestId:id,Note:"not\ntoday")),"embedded control in a short reply");
        Invalid(()=>Save(new(0,"decline",RequestId:id,Note:new string('a',201))),"oversized reply");
        Save(new(0,"decline",RequestId:id,Note:new string('a',200)));
        db.RecordAnswers(Policy());
        var history=db.Timeline("mia",device.Zone(),day,day,requestsOnly:true);
        check(history.Items.Length==2 && history.Items[0] is {Event:"declined",Note.Length:200},
            "record the first answer immediately without requiring a second observation");
        db.RecordAnswers(Policy());
        db.RecordAnswers(Policy());
        db.Event("mia","blocked","site","next.example",at.AddDays(1));
        check(db.Timeline("mia",device.Zone(),day,day,requestsOnly:true).Items.Length==2 &&
            db.Timeline("mia",device.Zone(),day,day,search:"next.example").Items.Length==0,
            "repeat answer processing and next midnight do not spill into this day");

        var state=new Recovery();
        var attempts=new[]{0,10,30,65,100,101,120,180}.Select(n=>
            state.Check(Rule(),at.AddSeconds(n),true,true,false,false,false)).ToArray();
        check(attempts.Count(a=>a.Restart)==4 && attempts[^1] is {Restart:false,Lock:true},
            "stop retrying after the last scheduled recovery");
        var browser=new BrowserActivity();
        var rule=Rule() with {Options=options with {WebHistory=true,FullHistory=true}};
        var data=JsonSerializer.SerializeToUtf8Bytes(new ChromeRequest("report",Signal:new("2.1.0",true,false,
            "https://books.example/chapters","Flight of the Heron",Source:"11111111111111111111111111111111")),ChromeRequests.Json);
        ChromeStatus Handle(BrowserActivity? pipe,TimeZoneInfo? zone)=>ChromeRequests.Handle(data,db,device.Children[0],true,
            rule,rule.At(at.DateTime,0),at,pipe,true,zone);
        Invalid(()=>Handle(null,device.Zone()),"report without a listener");
        Invalid(()=>Handle(browser,null),"report without a time zone");
        check(Handle(browser,device.Zone()).Reporting?.Level=="full" && browser.Read("mia")!.Alive(at.AddSeconds(75)) &&
            !browser.Read("mia")!.Alive(at.AddSeconds(75).AddTicks(1)) &&
            db.Report("mia",day,day,search:"Heron").Visits.Single().Host=="books.example",
            "the Chrome bridge records page titles and observes the exact heartbeat window");
    }
}
