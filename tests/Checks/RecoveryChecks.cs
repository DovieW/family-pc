using FamilyPC;
internal static class RecoveryChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var start=DateTimeOffset.Parse("2026-12-21T12:00:00Z");
        var ok=Protection.Applied("applied");
        var issue=Protection.Missing("conflict");
        var coverage=new Coverage(ok,ok,issue,issue,ok,issue,"reading.example",true);
        check(coverage.Issues().Keys.SequenceEqual(["Windows launch rules","Internet controls","USB storage"]) &&
            coverage.Visible(new(Activity:false,WebHistory:true)) is {Domain:null,Playing:false} &&
            coverage.Visible(new(WebHistory:true)) is {Domain:"reading.example",Playing:true},
            "parent alerts include every unavailable control and instantly honor visibility switches");
        var privacy=new ChildOptions(Websites:false,BlockGuest:true);
        var withPrivacy=Recovery.BrowserStatus("off",privacy,true);
        check(withPrivacy.State=="applied" && withPrivacy.Detail.Contains("Incognito") &&
            withPrivacy.Detail.Contains("Guest") && !withPrivacy.Detail.Contains("Edge") &&
            Recovery.BrowserStatus("off",privacy,false).State=="configured" &&
            Recovery.BrowserStatus("pending",privacy,true).State=="configured" &&
            Recovery.BrowserStatus("conflict",privacy,true).State=="unavailable" &&
            Recovery.BrowserStatus("off",new(),true).State=="unavailable" &&
            Recovery.BrowserStatus("off",privacy with{BlockGuest=false,BlockIncognito=false},true).State=="disabled",
            "Chrome privacy status stays visible with site filtering off and never fabricates a successful write");
        var state=new Recovery();
        Rule rule=new(new(15,"08:00","18:00"),new(15,"08:00","18:00"),[],
            Options:new(InternetControl:true,RequireChrome:true));
        RecoveryActions Tick(int seconds,bool app=true,bool chrome=false,bool open=true,bool unlocked=true,bool enforce=true) =>
            state.Check(rule,start.AddSeconds(seconds),enforce,unlocked,app,open,chrome);
        check(!Tick(0,false).Restart && Tick(10,false).Restart && !Tick(11,false).Restart,
            "visible companion recovery is rate limited");
        var early=Tick(119,false);
        var due=Tick(120,false);
        check(!early.Lock && !early.PauseChrome && due.Lock && due.PauseChrome,"two-minute recovery cutoff is inclusive");
        check(!Tick(121,false,enforce:false).Lock && !Tick(121,false,enforce:false).PauseChrome,"preview never enforces recovery");
        rule=rule.Permit("chromeRecovery","",start.AddSeconds(150),start);
        check(Tick(122,false) is {Lock:true,PauseChrome:false} && Tick(150) is {Lock:false,PauseChrome:true},
            "independent timed parent exception expires without changing rules");
        var missing=new Recovery();
        var exception=rule.Permit("companionRecovery","",start.AddMinutes(5),start);
        RecoveryActions Missing(int seconds)=>missing.Check(exception,start.AddSeconds(seconds),true,true,false,true,false);
        _=Missing(0);
        check(Missing(149) is {Lock:false,PauseChrome:false} && Missing(150) is {Lock:false,PauseChrome:true} &&
            Missing(299) is {Lock:false,PauseChrome:true} && Missing(300) is {Lock:true,PauseChrome:true},
            "independent repair timers resume Chrome suspension and return to sign-in at their own deadlines");
        check(Tick(151,open:false).Extension.State=="configured" && !Tick(360,open:false).PauseChrome,
            "normal browser close never triggers suspension");
        check(!Tick(361).PauseChrome && !Tick(368,chrome:true).PauseChrome && Tick(369,chrome:true).Extension.State=="verified",
            "new browser start gets a clean grace period and verification on report");
        check(!Tick(372,false,unlocked:false).Restart && !Tick(890,false,unlocked:false).Lock,"do not recover or lock a switched session");
        rule=rule with {Options=new(AppLimits:false,RecoverCompanion:false)};
        Tick(900,false);
        check(Tick(1020,false) is {Lock:false,PauseChrome:false,Restart:false},"independently disabled protections");
        var allowance=new DayCutoff();
        var day=DateOnly.FromDateTime(start.DateTime);
        var zero=rule.At(start.DateTime,900);
        var remaining=rule.At(start.DateTime,895);
        check(!allowance.Reached(true,true,rule,zero,day) && !allowance.Reached(true,true,rule,remaining,day) &&
            allowance.Reached(true,true,rule,zero,day) && !allowance.Reached(true,true,rule,zero,day),
            "only the active transition to cutoff creates a request");
        check(!allowance.Reached(true,true,rule,remaining,day) &&
            !allowance.Reached(true,true,rule with {Options=new(AutoRequest:false)},zero,day),
            "auto-request switch is respected at cutoff");
    }
}
