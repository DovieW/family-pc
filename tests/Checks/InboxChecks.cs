using FamilyPC;

internal static class InboxChecks
{
    public static void Run(string dir,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(dir,"inbox"));
        Demo.Create(files);
        var db=files.History;
        var device=files.LoadDevice();
        var start=new DateTimeOffset(2026,12,21,12,0,0,TimeSpan.Zero);
        var clock=new TestTime(start);
        var control=new Control(device,files,clock,false);
        const string sent="Request sent.";
        var name=new string('x',60);
        check(db.Submit("a","install",name,start)==sent,"60-character installer name");
        var request=db.Requests("a").Single();
        check(db.Submit("a","remind",request.Id,start.AddMinutes(15))=="Reminder sent." &&
            db.Submit("a","remind",request.Id,start.AddMinutes(29))!="Reminder sent.","cooldown restarts after sending a reminder");
        var result=db.Requests("a").Single();
        check(result.Reminders==1 && result.Updated==start.AddMinutes(15),"record one reminder and its timestamp");
        for(int batch=0;batch<2;batch++)
        {
            var now=start.AddMinutes(batch*10);
            for(int i=0;i<8;i++)
                if (db.Submit("b","site",$"school{i}.test",now)!=sent) throw new Exception("rejected valid request");
            check(db.Submit("b","time",null,now)!=sent && db.Requests("b").Count(w=>w.Status=="pending")==8,
                "eight pending requests maximum");
            var answered=db.Requests("b").Where(w=>w.Status=="pending").ToDictionary(w=>w.Id,_=>new Outcome("declined",now));
            var policy=new Policy(1,new(){["b"]=files.LoadPolicy(device).Rules["mia"] with {Answers=answered}});
            db.RecordAnswers(policy);
        }
        check(db.Submit("b","time",null,start.AddMinutes(59))!=sent &&
            db.Submit("b","time",null,start.AddHours(1))==sent,"16 submissions per rolling hour with exact expiry");

        db.Submit("mia","site","keep.test",start);
        var pending=db.Requests("mia").Single();
        for(int i=1;i<=33;i++)
        {
            clock.Time=start.AddMinutes(i*5);
            if (db.Submit("mia","site",$"later{i}.test",clock.Time)!=sent) throw new Exception("request refused");
            var wish=db.Requests("mia").Single(w=>w.Target==$"later{i}.test");
            clock.Time=clock.Time.AddSeconds(10);
            control.Apply("mia",new(i,"decline",RequestId:wish.Id));
            var policy=files.LoadPolicy(device);
            if(i==1)
            {
                var overlay=db.Requests("mia",policy.Rules["mia"].Answers).Single(w=>w.Id==wish.Id);
                check(overlay.Status=="declined" && overlay.Updated==clock.Time,"show the parent's response and timestamp before worker sync");
            }
            db.RecordAnswers(policy);
        }
        var recent=db.Requests("mia");
        check(recent.Length==25 && recent[0]==pending && recent[1].Target=="later33.test" &&
            recent.Skip(1).All(w=>w.Status=="declined"),"keep old pending requests ahead of the latest 24 decisions");
        check(files.LoadPolicy(device).Rules["mia"].Answers?.Count==32 && recent[^1].Target=="later10.test",
            "bound the decision cache while retaining request history");
        control.Apply("mia",new(34,"approve",RequestId:pending.Id,Duration:"permanent"));
        check(files.LoadPolicy(device).Rules["mia"].Sites.Contains("keep.test"),"an older pending website can still be approved");
        clock.Time=clock.Time.AddHours(2);
        db.Submit("mia","usb",null,clock.Time);
        var usb=db.Requests("mia").Single(w=>w.Kind=="usb");
        control.Apply("mia",new(35,"approve",RequestId:usb.Id));
        var grant=files.LoadPolicy(device).Rules["mia"];
        check(!grant.StorageBlocked(clock.Time.AddMinutes(14)) && grant.StorageBlocked(clock.Time.AddMinutes(15)),
            "a USB request grants the full temporary window when normally blocked");
    }
}
