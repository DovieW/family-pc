using System.Text.Json;
using FamilyPC;

internal static class MidnightChecks
{
    public static void Run(string root,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(root,"midnight"));
        Demo.Create(files);
        var device=files.LoadDevice() with {TimeZone="Eastern Standard Time"};
        var db=files.History;
        var zone=device.Zone();
        var midnight=DateTimeOffset.Parse("2026-12-21T05:00:00Z");
        var before=midnight.AddMinutes(-30);
        var clock=new TestTime(midnight.AddSeconds(-1));
        var control=new Control(device,files,clock,false);
        Policy Latest()=>files.LoadPolicy(device);
        var child=device.Children[0];
        var rule=Latest().Rules[child.Id];
        ChromeStatus Chrome(string action)=>ChromeRequests.Handle(
            JsonSerializer.SerializeToUtf8Bytes(new ChromeRequest(action),ChromeRequests.Json),
            db,child,true,rule,rule.At(clock.Time.DateTime,0),clock.Time,zone:zone,latest:Latest);
        db.Submit("mia","site","book.example",before,zone:zone);
        db.Submit("mia","usb",null,before,zone:zone);
        db.Submit("mia","time",null,before,zone:zone);
        db.Submit("noah","time",null,before,zone:zone);
        var old=Chrome("status").Requests.Single(w=>w.Kind=="time");
        var approved=db.Requests("noah").Single(w=>w.Kind=="time");
        check(old.Status=="pending" && db.Pending(clock.Time,zone)==5,"requests stay open until the PC's local midnight");
        control.Apply("noah",new(1,"approve",RequestId:approved.Id,Note:"Enjoy!"));
        clock.Time=midnight;
        var home=JsonSerializer.SerializeToElement(control.Dashboard(),Files.Json);
        check(home.GetProperty("displayZone").GetString()=="America/New_York" &&
            device.LocalTime(midnight).Hour==0 && device.LocalTime(midnight.AddSeconds(-1)).Day==20 &&
            device.LocalTime(DateTimeOffset.Parse("2026-06-21T04:00:00Z")).Hour==0,
            "parent timestamps use the configured Windows time zone across winter and summer midnights");
        var list=home.GetProperty("children").EnumerateArray().Single(c=>c.GetProperty("id").GetString()=="mia")
            .GetProperty("requests").EnumerateArray();
        check(list.Single(w=>w.GetProperty("id").GetString()==old.Id).GetProperty("status").GetString()=="expired" &&
            Chrome("status").Requests.Single(w=>w.Id==old.Id).Status=="expired" && db.Pending(midnight,zone)==3,
            "dashboard, Chrome and notification badge agree on midnight before the worker polls");
        foreach(var action in new[]{"approve","decline"})
        {
            bool rejected=false;
            try {control.Apply("mia",new(2,action,RequestId:old.Id));}
            catch(InvalidDataException) {rejected=true;}
            check(rejected && Latest().Revision==2,"a stale "+action+" cannot change the new day's allowance");
        }
        var timed=db.Requests("mia").Single(w=>w.Id==old.Id);
        check(timed.Description()=="15 more minutes today" && (timed with {Status="expired"}).Description()=="15 more minutes",
            "the child archive never promises extra time today for an old decision");
        var retry=Chrome("time");
        check(retry.Feedback==History.RequestSent && retry.Requests.Count(w=>w.Kind=="time" && w.Status=="pending")==1,
            "a new request gets a fresh pending slot in the first second of a new day");
        db.RecordAnswers(Latest());
        db.ExpireTimeRequests(midnight,zone);
        db.ExpireTimeRequests(midnight.AddSeconds(5),zone);
        var events=db.Timeline("mia",zone,requestsOnly:true).Items;
        check(events.Count(e=>e.Event=="expired" && e.RequestId==old.Id && e.At==midnight)==1 &&
            db.Requests("mia").Count(w=>w.Status=="pending")==3 &&
            db.Submit("mia","remind",old.Id,midnight.AddMinutes(1),zone:zone)!="Reminder sent.",
            "one permanent expiry event, no stale reminder, and other requests remain open");
        check(db.Requests("noah").Single(w=>w.Id==approved.Id) is {Status:"approved",Note:"Enjoy!"} &&
            db.Timeline("noah",zone).Items.All(e=>e.Event!="expired"),
            "a pre-midnight parent reply survives a new request before worker synchronization");
        check(new AlertOptions().Notice(events.Single(e=>e.Event=="expired"),"Mia",0,midnight)==null,
            "an unanswered time request is never announced as a lost permission");
        var dst=DateTimeOffset.Parse("2027-03-14T05:00:00Z");
        db.Submit("dst","time",null,dst,new(2027,3,14),zone);
        var first=db.Requests("dst").Single();
        db.ExpireTimeRequests(dst.AddHours(23).AddSeconds(-1),zone);
        check(db.Requests("dst").Single().Status=="pending" &&
            db.Submit("dst","time",null,dst.AddHours(23),new(2027,3,15),zone)==History.RequestSent &&
            db.Requests("dst").Single(w=>w.Id==first.Id) is {Status:"expired"} done && done.Updated==dst.AddHours(23),
            "the automatic cutoff starts fresh after a 23-hour daylight-saving day");
        db.ExpireTimeRequests(dst.AddDays(10),zone);
        check(db.Requests("dst").Single(w=>w.Id!=first.Id).Updated==dst.AddHours(47),
            "a return after several days records the original midnight, not the boot time");
    }
}
