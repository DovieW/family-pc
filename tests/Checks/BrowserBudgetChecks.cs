using System.Text.Json;
using FamilyPC;

internal static class BrowserBudgetChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(root,"browser-budgets"));
        Demo.Create(files);
        var db=new History(files.PathOf("reports/budgets.db"));
        db.Save(Usage.Empty(),[],new(2026,12,20));
        var device=files.LoadDevice();
        var child=device.Children[0];
        var zone=device.Zone();
        var now=DateTimeOffset.Parse("2026-12-20T23:58:55Z");
        var day=DateOnly.FromDateTime(now.Date);
        var options=new ChildOptions(WebHistory:true,FullHistory:true,InternetControl:true,RequireChrome:true);
        var requestsOnly=new ChildOptions(WebHistory:false,Accounting:"input");
        check(!ReportingMode.NeedsFocus(requestsOnly) && ReportingMode.NeedsFocus(options) &&
            ReportingMode.NeedsFocus(requestsOnly with{RequireChrome=true,InternetControl=true}) &&
            !ReportingMode.NeedsFocus(options with{Activity=false,InternetControl=false}),
            "requests-only reporting does not expect a foreground observation when website and media tracking are off");
        var rule=files.LoadPolicy(device).Rules[child.Id] with
        {
            Options=options,SiteLimits=new(){{"play.example",1},{"book.play.example",2}},
            BlockedSites=["ads.book.play.example","other.example"],
            Sites=["typing.com","book.play.example","film.play.example"]
        };
        var off=rule with {Options=options with {Activity=false,Requests=false,RequireChrome=false}};
        check(new Recovery().Check(off,now,true,true,true,true,false).Extension.State=="disabled",
            "turning off requests and tracking removes optional Chrome warnings");
        const string a="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",b="bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        var focused=new BrowserSignal("2.1.0",true,true,"https://live.play.example/video?lesson=4","Video",Source:a);
        var inactive=new BrowserSignal("2.1.0",Source:b);
        var browser=new BrowserActivity();
        var usage=Usage.Empty();
        var meter=new Meter(usage,zone);
        List<Slice> pending=[];
        void Accept(BrowserSignal message,int seconds)=>browser.Accept(child.Id,options,message,now.AddSeconds(seconds),true,db,zone);
        BrowserReading Last()=>browser.Read(child.Id)!;
        for(int i=0;i<=60;i++)
        {
            if(i%30==0)Accept(focused,i);
            if(i%30==1)Accept(inactive,i);
            var at=now.AddSeconds(i);
            if(i%5==0)meter.Sample(child.Id,at,1,"chrome",pending,Last().Reporting(at,true)?Last().Page:null);
        }
        db.Save(usage,pending,day);
        var totals=db.WebsiteSeconds(child.Id,day);
        var report=db.Report(child.Id,day,day);
        check(report.Current.Total==60 && totals["live.play.example"]==60 && report.Visits.Length==1 && Last().Playing,
            "two Chrome profiles meter the full foreground minute without duplicating visits");
        check(rule.ExhaustedDomains(new Dictionary<string,int>{{"live.play.example",59}}).Length==0 &&
            rule.ExhaustedDomains(totals).SequenceEqual(["play.example"]),
            "the PC ends a website allowance exactly at the daily domain budget");
        var atLimit=now.AddMinutes(1);
        var exhausted=rule.ExhaustedDomains(totals);
        var effective=rule.ApplyBudgets(atLimit,exhausted);
        TabBudget? Budget(Rule active,bool enforce=true,bool unlocked=true)=>TabBudget.For(active,exhausted,enforce,unlocked);
        var limit=Budget(effective)!;
        check(limit.Stopped.Order().SequenceEqual(["ads.book.play.example","play.example"]) && limit.Allowed.Length==0 &&
            !effective.Sites.Contains("film.play.example"),"open tabs and Chrome policy get the same exhausted domains, excluding unrelated rules");
        var grant=rule.Permit("site","book.play.example",atLimit.AddMinutes(5),atLimit);
        check(Budget(grant.Effective(atLimit,totals))!.Allowed.SequenceEqual(["book.play.example"]) &&
            Budget(grant.Effective(atLimit.AddMinutes(5),totals))!.Allowed.Length==0 &&
            Budget(rule.Permit("site","play.example",atLimit.AddHours(1),atLimit).Effective(atLimit,totals))!.Stopped.Length==0,
            "temporary website exceptions lift a cutoff only in the approved scope and duration");
        check(Budget(effective,false)==null && Budget(effective,true,false)==null &&
            new[]{options with{Activity=false},options with{Websites=false},options with{SiteLimits=false},options with{WebHistory=false}}
                .All(o=>Budget(effective with{Options=o})==null && (rule with{Options=o}).ExhaustedDomains(totals).Length==0),
            "disabled settings, preview and other Windows sessions never receive a tab cutoff");
        var snapshot=new BudgetSnapshot(limit,atLimit,day);
        ReportingMode Mode(BrowserSignal message,DateTimeOffset at,bool enforce=true,Rule? policy=null)=>
            ChromeRequests.Handle(JsonSerializer.SerializeToUtf8Bytes(new ChromeRequest("report",Signal:message),ChromeRequests.Json),
                db,child,enforce,policy??effective,rule.At(at.DateTime,60),at,browser,true,zone,budget:snapshot).Reporting!;
        check(Mode(inactive,atLimit).Budget==limit && Mode(inactive,atLimit,false).Budget==null &&
            Mode(inactive with{Probe=true},atLimit).Budget==null &&
            Mode(inactive,atLimit,true,effective with{Options=options with{WebHistory=false}}).Budget==null &&
            Mode(inactive,atLimit.AddSeconds(5)).Budget==null && (snapshot with{At=now}).Read(atLimit,zone)==null,
            "the native report delivers only fresh, enforced tab cutoffs for this local day");
        check(Last().At==atLimit && Last().Source==a && !Last().Reporting(atLimit.AddSeconds(76),true),
            "background signals never renew a vanished foreground reporter");
        var original=Last().Page!.Id;
        Accept(focused with {Source=b},70);
        var next=Last();
        Accept(inactive with {Source=a},71);
        check(Last()==next && next.Source==b && next.Page!=null && next.Page.Id!=original,
            "a new foreground profile takes over immediately and ignores a late blur");
        Accept(inactive,72);
        check(Last().Page==null && !Last().Playing && !Last().Reporting(now.AddSeconds(72),true) &&
            Last().Reporting(now.AddSeconds(72),false),"the owning blur clears media and cannot certify a focused Chrome tab");
        Accept(focused with {Version="2.0.0",Source=null},73);
        check(!Last().Current,"a legacy single-profile reporter cannot claim verified coverage");
        Accept(focused with {Version="2.0.0"},74);
        check(!Last().Current,"version support and an opaque source are both required for current reporting");
        bool invalid=false;
        try {Accept(focused with{Source="a profile name"},74);}
        catch(InvalidDataException){invalid=true;}
        check(invalid,"reject non-opaque Chrome worker IDs");
        Accept(focused,75);
        Accept(inactive with {CutoffFailed=true},76);
        var recovery=new Recovery();
        var status=recovery.Check(rule,now,true,true,true,true,true,cutoffFailed:true);
        check(browser.CutoffFailed(child.Id,now.AddSeconds(80)) && !browser.CutoffFailed(child.Id,now.AddSeconds(92)) &&
            status.Extension.Detail.Contains("open tab") &&
            recovery.Check(rule,now.AddMinutes(2),true,true,true,true,true,cutoffFailed:true).PauseChrome &&
            !recovery.Check(rule,now.AddMinutes(3),true,true,true,true,true).PauseChrome,
            "a failed cutoff in another window is visible, requests recovery when required and clears after success");
        browser.Clear(child.Id);
        check(!browser.CutoffFailed(child.Id,now.AddSeconds(80)) && browser.Read(child.Id)==null,
            "a console change clears the previous profile's cutoff warning");
    }
}
