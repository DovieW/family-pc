using System.Text.Json;
using System.Text.Json.Nodes;
using FamilyPC;

internal static class CalendarChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(root,"calendar"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var start=new DateTimeOffset(2026,12,21,9,0,0,TimeSpan.Zero);
        var day=DateOnly.FromDateTime(start.Date);
        var clock=new TestTime(start);
        var parent=new Control(device,files,clock,false);
        Policy Policy()=>files.LoadPolicy(device);
        Rule Current()=>Policy().Rules["mia"];
        void Save(Change edit)=>parent.Apply("mia",edit with {Revision=Policy().Revision});
        void Invalid(Action edit,string label)
        {
            try{ edit(); }
            catch(Exception e) when(e is InvalidDataException or JsonException){check(true,label);return;}
            throw new Exception("Should reject "+label);
        }
        Save(new(0,"calendar",Key:"Monday",Day:new(70,[new("09:00","10:00"),new("13:00","24:00")])));
        var rule=Current();
        check(rule.At(start.DateTime,0).Budget==70 && rule.At(start.DateTime.AddHours(1),0).Reason=="schedule" &&
            rule.At(start.DateTime.AddHours(4),0).Reason=="available" && rule.At(start.DateTime.AddHours(14),0).Reason=="available",
            "weekly overrides support disjoint windows, exact close and end of day");
        check(rule.NextHours(start.DateTime)!.EndsWith("13:00") && rule.Day(day.AddDays(1)).Minutes==90,"next window and weekday fallback");
        check(rule.NextHours(start.DateTime,0)==rule.NextHours(start.Date.AddHours(23.5),0) &&
            rule.NextHours(start.DateTime,0)!.EndsWith("07:00"),"a used-up daily limit skips later windows today");
        Invalid(()=>Save(new(0,"calendar",Key:"2026-02-31",Day:new(0,[]))),"invalid holiday");
        Invalid(()=>Save(new(0,"calendar",Key:"Monday",Day:new(90,[new("07:00","10:00"),new("09:30","14:00")]))),"overlap");
        Save(new(0,"calendar",Key:"2026-12-21",Day:new(55,[])));
        check(Current().At(start.DateTime,0).Reason=="schedule" && Current().Day(day).Minutes==55,"holiday overrides weekday");
        Save(new(0,"grant",Mode:"hours",Minutes:15));
        rule=Current();
        check(rule.At(start.DateTime,0,start).Reason=="available" &&
            rule.At(start.DateTime.AddMinutes(15),0,start.AddMinutes(15)).Reason=="schedule" &&
            rule.At(start.DateTime,3300,start).Reason=="limit" && (rule with {Paused=true}).At(start.DateTime,0,start).Reason=="paused",
            "hours exceptions expire and respect pauses and budget");
        Save(new(0,"calendar",Key:"2026-12-21"));
        Save(new(0,"revoke",Mode:"hours"));
        Save(new(0,"options",Options:new(IdleLockMinutes:17,WebHistory:true,InternetControl:true,FullHistory:true)));
        Save(new(0,"options",Options:Current().Controls with {IdleLockMinutes=0}));
        check(Current().Controls.SavedIdleMinutes==17 && !Current().Controls.LocksAfter(long.MaxValue),"preserve idle duration while off");
        var idle=TimeSpan.FromMinutes(4);
        check(Current().Chargeable(idle,true) && !Current().Chargeable(idle,false) &&
            !(rule with {Options=new(Accounting:"input")}).Chargeable(idle,true) &&
            (rule with {Options=new(Accounting:"unlocked")}).Chargeable(idle,false),"playback, input and unlocked modes");
        Save(new(0,"siteLimit",Site:"typing.com",Minutes:2));
        var used=new Dictionary<string,int>{{"www.typing.com",90},{"typing.com",30}};
        check(Current().Effective(start,used).BlockedSites!.Contains("typing.com"),"daily website limits aggregate subdomains");
        Save(new(0,"grant",Mode:"site",Key:"typing.com"));
        check(Current().Effective(start,used).Sites.Contains("typing.com") &&
            !Current().Effective(start.AddMinutes(30),used).Sites.Contains("typing.com"),"site grant temporarily overrides the cap");
        Save(new(0,"app",App:"game",Minutes:0));
        Save(new(0,"grant",Mode:"app",Key:"game",Minutes:60));
        Save(new(0,"grant",Mode:"internet",Key:"game",Duration:"today"));
        var active=Current().Effective(start);
        check(!active.Apps!.ContainsKey("game") && active.Network.Contains("game") &&
            Current().Effective(start.AddHours(1)).Apps!.ContainsKey("game") && !Current().Effective(start.AddHours(15)).Network.Contains("game"),
            "separate app and internet deadlines");
        Invalid(()=>Save(new(0,"grant",Mode:"chromeRecovery",Minutes:61)),"excessive recovery exception");
        var db=files.History;
        db.ObservePermissions(Policy(),start);
        Save(new(0,"revoke",Mode:"app",Key:"game"));
        db.ObservePermissions(Policy(),start.AddMinutes(31));
        var events=db.Timeline("mia",device.Zone());
        check(events.Items.Any(e=>e.Event=="revoked"&&e.Kind=="app") && events.Items.Any(e=>e.Event=="expired"&&e.Kind=="site"),
            "observe both revocation and expiry");
        db.Submit("mia","site","gallery.example",start);
        var wish=db.Requests("mia").Single();
        clock.Time=start.AddMinutes(15);
        db.Submit("mia","remind",wish.Id,clock.Time);
        Save(new(0,"approve",RequestId:wish.Id,Note:"Enjoy the exhibit"));
        check(!Current().Sites.Contains(wish.Target) && Current().Effective(clock.Time.AddMinutes(29)).Sites.Contains(wish.Target) &&
            !Current().Effective(clock.Time.AddMinutes(30)).Sites.Contains(wish.Target),"ordinary approval is temporary for 30 minutes");
        db.RecordAnswers(Policy());
        db.RecordAnswers(Policy());
        var first=db.Timeline("mia",device.Zone(),day,day,requestsOnly:true,size:2);
        var last=db.Timeline("mia",device.Zone(),day,day,first.Before,requestsOnly:true,size:2);
        check(first.Items.Select(e=>e.Event).SequenceEqual(["approved","reminded"]) && last.Items.Single().Event=="requested" &&
            db.Requests("mia").Single().Note=="Enjoy the exhibit" && last.Before==null,
            "request timeline has stable page boundaries and permanent replies");
        check(db.Timeline("mia",device.Zone(),day.AddDays(-1),day.AddDays(-1)).Items.Length==0 &&
            db.Timeline("noah",device.Zone(),search:"gallery").Items.Length==0,"old dates never show today's request or another child's events");
        check(db.Submit("mia","time",null,start,day)==History.RequestSent &&
            db.Submit("mia","time",null,start,day)!=History.RequestSent,"one cutoff per local day");
        var file=files.PathOf("export.json");
        var doc=JsonSerializer.SerializeToNode(FamilySettings.From(Policy()),Files.Json)!;
        check(doc["schema"]!.GetValue<int>()==3 && !doc.ToJsonString().Contains("gallery.example") &&
            !doc.ToJsonString().Contains("grants"),"schema 3 excludes runtime exceptions and activity");
        var missing=doc.DeepClone();
        missing["profiles"]!["mia"]!["options"]!.AsObject().Remove("webHistory");
        File.WriteAllText(file,missing.ToJsonString());
        Invalid(()=>FamilySettings.Read(file),"partial schema 2");
        doc["schema"]=1; doc.AsObject().Remove("family");
        foreach(var key in new[]{"backups","renewCertificate","notifications","inventory"})doc["computer"]!.AsObject().Remove(key);
        foreach(var entry in doc["profiles"]!.AsObject())
        {
            var profile=entry.Value!.AsObject();
            foreach(var key in new[]{"schedule","internetApps","siteLimits"})profile.Remove(key);
            var flags=profile["options"]!.AsObject();
            foreach(var key in flags.Select(k=>k.Key).Skip(16).ToArray())flags.Remove(key);
        }
        File.WriteAllText(file,doc.ToJsonString());
        var restored=FamilySettings.Read(file).Merge(Policy(),device).Rules["mia"];
        check(restored.Day(day).Minutes==70 && restored.Controls.FullHistory && restored.DomainLimits["typing.com"]==2,
            "schema 1 import preserves newer choices");
    }
}
