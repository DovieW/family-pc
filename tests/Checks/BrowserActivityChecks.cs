using FamilyPC;

internal static class BrowserActivityChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        var db=new History(Path.Combine(root,"browsing.db"));
        var start=new DateTimeOffset(2026,12,21,9,0,0,TimeSpan.Zero);
        var day=DateOnly.FromDateTime(start.Date);
        var usage=Usage.Empty();
        db.Save(usage,[new Slice("one",day.AddDays(-1),18,"paint",120)],day);
        var browser=new BrowserActivity();
        var opts=new ChildOptions(WebHistory:true,FullHistory:true);
        var sample=new BrowserSignal("2.1.0",true,true,"https://birds.example/lesson/3?q=robin#beak","Birds today",Source:"11111111111111111111111111111111");
        BrowserReading? Send(BrowserSignal s,ChildOptions settings,bool awake=true)
        {
            browser.Accept("one",settings,s,start,awake,db,TimeZoneInfo.Utc);
            return browser.Read("one");
        }
        var off=Send(sample,new());
        check(off?.Page==null && db.Report("one",day,day).Visits.Length==0,"website reporting disabled by default");
        var background=Send(sample,opts,false);
        check(background?.Page==null,"ignore the wrong foreground or locked session");
        check(Send(sample with {Probe=true,Focused=false,Audible=false,Url=null,Title=null},opts)==background,
            "asking for reporting preferences cannot satisfy a missing report");
        var active=Send(sample,opts)!;
        check(active.Playing && active.Alive(start.AddSeconds(60)) && !active.Alive(start.AddSeconds(90)) &&
            active.Page?.Page.Url==sample.Url && active.Page!.Page.Title=="Birds today","reporting heartbeat, active address and title");
        check(Send(sample,opts)!.Page?.Id==active.Page!.Id,"repeated heartbeat does not add visits");
        var meter=new Meter(usage,TimeZoneInfo.Utc);
        List<Slice> pending=[];
        meter.Sample("one",start,5,"chrome",pending,active.Page);
        meter.Sample("one",start.AddSeconds(8),5,"paint",pending,active.Page);
        meter.Sample("one",start.AddSeconds(14),5,"paint",pending,active.Page);
        db.Save(usage,pending,day);
        var report=db.Report("one",day,day);
        check(report.Current.Total==14 && report.Current.Websites.Single().Seconds==8 &&
            report.Previous.Total==120 && report.Visits.Single().Seconds==8 &&
            db.WebsiteSeconds("one",day)["birds.example"]==8,"one clock records application and domain and previous period");
        var limited=Send(sample with {Url="https://tree.example/private"},opts with{FullHistory=false});
        check(limited!.Page!.Page is {Url:null,Title:null,Host:"tree.example"},"domain-only never stores a detail");
        check(Send(sample with {Blocked=true,Audible=false,Title=null},opts)!.Page==null,"a denied page is never metered");
        var first=db.Report("one",day,day,size:2);
        var second=db.Report("one",day,day,before:first.Before,size:2);
        check(first.Visits.Length==2 && first.Visits[0].Blocked && second.Visits.Single().Title=="Birds today" &&
            db.Report("one",day,day,search:"robin").Visits.Length==2 && !db.Report("two",day,day).Visits.Any(),
            "browser report filters, pagination and account separation");
        var stripped=PageInfo.Parse("https://user:private@site.example/lesson?q=123&code=private#access_token=private","Title",true);
        check(stripped?.Url=="https://site.example/lesson?q=123" &&
            PageInfo.Parse("https://school.example/reset/private",null,true)?.Url==null &&
            PageInfo.Parse("https://school.example/?to=https%3A%2F%2Flogin.example%2Fprivate",null,true)?.Url=="https://school.example/" &&
            PageInfo.Parse("file:///private","Passwords",true)==null,"worker strips userinfo, secret-bearing parameters, recovery links and local files");
        browser.Clear("one");
        check(browser.Read("one")==null,"user switch clears the browser state");
    }
}
