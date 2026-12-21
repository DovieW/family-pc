using System.Text.Json;
using FamilyPC;

internal static class ProfileAccessChecks
{
    public static void Run(string root,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(root,"profile-permissions"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var db=files.History;
        DateTimeOffset start=new(2026,12,21,15,20,0,TimeSpan.Zero);
        var clock=new TestTime(start);
        var control=new Control(device,files,clock,true);
        var zone=device.Zone();
        var plan=Demo.Examples();
        var mia=plan.For("mia");
        plan.Children["mia"]=mia with {Profiles=mia.Profiles.Select(p=>p.Id=="study"
            ?p with {BlockStorage=true,Apps=new(){{"paint",0}},BlockedSites=["library.example"],InternetApps=[]}:p).ToArray()};
        var initial=files.LoadPolicy(device) with {Family=plan};
        initial.Rules["mia"]=initial.Rules["mia"] with {BlockStorage=false,WebMode="blocked",InternetApps=["paint"]};
        initial.Rules["noah"]=initial.Rules["noah"] with {Paused=false};
        initial.Validate(device);
        Files.Write(files.PolicyFile,initial);
        Policy Policy()=>files.LoadPolicy(device);
        Rule Active()=>Policy().Resolve("mia",clock.Time,zone).Rule;
        void Change(Change command)=>control.Apply("mia",command with {Revision=Policy().Revision});
        JsonElement Dashboard()=>JsonSerializer.SerializeToElement(control.Dashboard(),Files.Json).GetProperty("children")[0];
        void Observe()=>db.ObservePermissions(Policy(),clock.Time,zone);
        check(Active().StorageBlocked(clock.Time) && !Policy().Rules["mia"].BlockStorage,
            "Homework can block removable storage on an account with an unrestricted Everyday rule");
        db.Submit("mia","usb",null,start,zone:zone,latest:Policy);
        var wish=db.Requests("mia").Single(w=>w.Kind=="usb");
        Change(new(0,"approve",Minutes:15,RequestId:wish.Id));
        db.RecordAnswers(Policy());
        check(!Active().StorageBlocked(clock.Time) && Active().AllowStorageUntil==start.AddMinutes(15) &&
            !Policy().Rules["mia"].BlockStorage && db.Requests("mia").Single(w=>w.Id==wish.Id).Status=="approved",
            "a timed approval really opens USB in a restrictive profile without editing Everyday");
        Observe();
        var cursor=db.NewestEvent();
        control.Import(FamilySettings.From(Policy()),Policy().Revision);
        check(Active().AllowStorageUntil==start.AddMinutes(15),"a settings round trip preserves a profile USB timer");
        Change(new(0,"usb",Minutes:5));
        check(Active().AllowStorageUntil==start.AddMinutes(15),"a shorter profile exception cannot end an existing timer");
        Change(new(0,"revoke",Mode:"usb"));
        Observe();
        check(Active().StorageBlocked(clock.Time) && Policy().Rules["mia"] is {BlockStorage:false,AllowStorageUntil:null} &&
            db.After(cursor).Single(e=>e.Kind=="usb").Event=="revoked",
            "ending a timed USB exception restores the profile without blocking Everyday");
        var status=Dashboard();
        check(status.GetProperty("storageBlocked").GetBoolean() && !status.GetProperty("storageDefault").GetBoolean() &&
            status.GetProperty("storageProfile").GetBoolean(),"the dashboard separates active storage restrictions from Everyday");
        cursor=db.NewestEvent();
        Change(new(0,"usb",Minutes:15));
        foreach(var (kind,key) in new[]{("site","library.example"),("app","paint"),("internet","paint")})
            Change(new(0,"grant",Mode:kind,Key:key,Minutes:15));
        Observe();
        clock.Time=start.AddMinutes(15).AddTicks(-1);
        check(!Active().StorageBlocked(clock.Time),"the profile timer still allows USB just before expiry");
        clock.Time=clock.Time.AddTicks(1);
        Observe();
        check(Active().StorageBlocked(clock.Time) && Dashboard().GetProperty("storageBlocked").GetBoolean() &&
            Dashboard().GetProperty("allowStorageUntil").ValueKind==JsonValueKind.Null &&
            db.After(cursor).Where(e=>e.Event=="expired").Select(e=>e.Kind).Order().SequenceEqual(["app","internet","site","usb"]),
            "timer expiry follows the active profile for USB, sites, programs and internet");
        Change(new(0,"usb",Minutes:25));
        Observe();
        clock.Time=start.AddMinutes(40);
        Observe();
        check(!Active().StorageBlocked(clock.Time) && !Dashboard().GetProperty("storageBlocked").GetBoolean() &&
            db.Timeline("mia",zone).Items.First(e=>e.Kind=="usb").Event=="timer ended",
            "the dashboard and history recognize restored Everyday access after a profile switch");
        Change(new(0,"usb",Minutes:60));
        Change(new(0,"family",Family:Demo.Examples()));
        check(Policy().Rules["mia"].AllowStorageUntil==null,"removing the last USB restriction removes the unused timer");
        Change(new(0,"joint",Members:["noah"],Minutes:15));
        check(Dashboard().GetProperty("storageBlocked").GetBoolean(),
            "the active host's dashboard shows a guest's stricter removable storage rule");
        Change(new(0,"usb",Minutes:15));
        check(Dashboard().GetProperty("storageBlocked").GetBoolean() && Policy().Rules["mia"].AllowStorageUntil==null,
            "an exception on an unrestricted host cannot release another participant's storage rule");
    }
}
