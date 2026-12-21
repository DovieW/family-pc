using FamilyPC;

internal static class ConversionChecks
{
    public static void Run(string root,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(root,"conversions"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var clock=new TestTime(DateTimeOffset.Parse("2026-12-21T18:00:00Z"));
        var control=new Control(device,files,clock,false);
        var db=files.History;
        Policy Policy()=>files.LoadPolicy(device);
        void Change(Change change)=>control.Apply("mia",change with {Revision=Policy().Revision});
        void Observe()=>db.ObservePermissions(Policy(),clock.Time);
        Change(new(0,"app",App:"blocks",Minutes:0));
        Change(new(0,"siteLimit",Site:"typing.com",Minutes:1));
        foreach(var (kind,target) in new[]{("site","library.example"),("app","blocks"),("internet","blocks"),("usb","")})
        {
            if(kind=="usb")Change(new(0,"usb",Minutes:30));
            else Change(new(0,"grant",Mode:kind,Key:target));
            db.Submit("mia",kind,target,clock.Time);
        }
        Change(new(0,"grant",Mode:"site",Key:"typing.com"));
        Observe();
        long cursor=db.NewestEvent();
        clock.Time=clock.Time.AddMinutes(1);
        foreach(var request in db.Requests("mia"))
            Change(new(0,"approve",RequestId:request.Id,Duration:"permanent"));
        db.RecordAnswers(Policy());
        Observe();
        Observe();
        var events=db.After(cursor);
        check(events.Where(e=>e.Event=="made permanent").Select(e=>e.Kind).Order().SequenceEqual(["app","internet","site","usb"]) &&
            events.All(e=>e.Event!="revoked" && new AlertOptions().Notice(e,"Mia",0,clock.Time)==null),
            "approving four kinds of temporary access permanently produces four accurate events and no revocation notices");
        Change(new(0,"revoke",Mode:"site",Key:"typing.com"));
        Observe();
        var revoked=db.After(cursor).Single(e=>e.Event=="revoked");
        check(revoked.Target=="typing.com" && new AlertOptions().Notice(revoked,"Mia",0,clock.Time)?.Title=="Permission revoked",
            "ending a temporary budget override still reports the revocation on a previously approved site");
        Change(new(0,"grant",Mode:"site",Key:"typing.com",Minutes:10));
        Observe();
        clock.Time=clock.Time.AddHours(2);
        Observe();
        check(db.After(cursor).Single(e=>e.Event=="expired").Target=="typing.com",
            "only the real temporary override expires after permanent approvals");

        cursor=db.NewestEvent();
        Change(new(0,"blockSite",Site:"ads.library.example"));
        foreach(var (kind,target) in new[]{("app","blocks"),("internet","blocks"),("site","library.example"),
            ("site","read.library.example"),("site","ads.library.example"),("site","learn.typing.com")})
            Change(new(0,"grant",Mode:kind,Key:target,Minutes:10));
        Observe();
        Change(new(0,"revoke",Mode:"app",Key:"blocks"));
        Change(new(0,"revoke",Mode:"site",Key:"library.example"));
        Change(new(0,"revoke",Mode:"site",Key:"ads.library.example"));
        Observe();
        clock.Time=clock.Time.AddMinutes(10);
        Observe();
        var timers=db.After(cursor);
        check(db.Timeline("mia",device.Zone()).Items.Count(e=>e.Event=="timer ended" &&
            e.Note=="The saved rule still allows access.")==4 && timers.All(e=>e.Note==null) &&
            timers.Count(e=>new AlertOptions().Notice(e,"Mia",0,clock.Time)!=null)==2,
            "ending redundant app, internet and site timers keeps the saved allowance without a loss-of-access alert");
        check(timers.Single(e=>e.Event=="revoked").Target=="ads.library.example" &&
            timers.Single(e=>e.Event=="expired").Target=="learn.typing.com",
            "an explicit block and an inherited site budget still produce real revocation and expiration notices");
    }
}
