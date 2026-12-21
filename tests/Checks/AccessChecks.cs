using FamilyPC;
internal static class AccessChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const string chrome=@"C:\Program Files\Google\Chrome\Application\chrome.exe";
        const string game=@"C:\Program Files (x86)\Gaming\Blocks.EXE";
        var catalog=new ProgramCatalog(true,[chrome,game]);
        var c=new Child("a","Alex","S-1-5-21-1-2-3-1001");
        var d=new Child("b","Robin","S-1-5-21-1-2-3-1002");
        foreach(var path in new[]{@"C:\Users\Alex\app.exe",@"C:\Program Files\App\..\a.exe",
            @"C:\Program Files\App\*\a.exe",@"C:\Program Files\Test\familypc.exe",@"\\server\Program Files\A\game.exe",
            @"C:\Program Files\App\file:stream.exe",@"C:\Program Files\App\foo.cmd"})
        {
            bool rejected=false;
            try{_=ProgramCatalog.Name(path);}catch(InvalidDataException){rejected=true;}
            check(rejected,"catalog rejects non-application or unreviewable path "+path);
        }
        var options=new ChildOptions(InternetControl:true,ProgramControl:true);
        var r=new Rule(new(30,"08:00","20:00"),new(30,"08:00","20:00"),[],Apps:new(){{"blocks",0}},
            Options:options,InternetApps:["chrome","blocks","missing"]);
        var blocked=AccessIntent.For(c,r,new(60,["blocks"]),false).Resolve(catalog);
        check(blocked.Internet.Allowed is [chrome] && blocked.UnknownInternet is ["missing"] && blocked.Launch.Blocked is [game],
            "only a locally reviewed internet approval applies, subject to program limits");
        var paused=AccessIntent.For(d,r,new(60,[]),true).Resolve(catalog);
        check(paused.Internet.Allowed is [game] && paused.Launch.Blocked.Length==0,
            "reporter loss affects Chrome internet only");
        // Independent expected values from Microsoft's fwpmu.h, also checked
        // against the installed SDK and the live filtering API on Windows CI.
        check(InternetRule.V4==new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82") &&
            InternetRule.V6==new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4"),
            "WFP connect layer IDs match the Microsoft SDK");
        check(InternetRule.AppId==new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971") &&
            InternetRule.UserId==new Guid("af043a0a-b34d-4f86-979c-c90371af6e66"),
            "WFP condition IDs match the Microsoft SDK");
        var rules=InternetRule.Plan([blocked.Internet,paused.Internet]).ToArray();
        foreach(var layer in new[]{InternetRule.V4,InternetRule.V6})
        {
            check(rules.Where(x=>x.Layer==layer && x.Sid==c.Sid).Select(x=>x.Path).ToArray() is [chrome,null] &&
                rules.Where(x=>x.Layer==layer && x.Sid==d.Sid).Select(x=>x.Path).ToArray() is [game,null],
                "Windows per-user network exceptions and default deny "+layer);
        }
        check(!InternetRule.Plan([]).Any() && InternetRule.Plan([new(c.Sid,[])]).All(i=>!i.Allow),
            "no filter for disabled profiles and no implicit internet exception");
        FilterReceipt filter=new(Guid.NewGuid(),22,InternetRule.V4,0x1001,1,true);
        FilterReceipt allow=new(Guid.NewGuid(),23,InternetRule.V4,0x1002,2,true);
        check(FilterReceipt.Matches([filter,allow],[allow,filter]) &&
            !FilterReceipt.Matches([filter,allow],[filter,filter]),"verify the set of Windows registrations independent of order");
        foreach(var wrong in new[]{filter with {Key=Guid.NewGuid()},filter with {Id=33},filter with {Layer=InternetRule.V6},
            filter with {Action=0x1002},filter with {Conditions=2},filter with {Enabled=false}})
            check(!FilterReceipt.Matches([filter],[wrong]),"same count with different registration must be reconciled");
        var now=DateTimeOffset.UtcNow;
        var last=new AccessReceipt(blocked.Intent.Key,Protection.Applied("launch"),Protection.Applied("network"),now);
        check(AccessReceipt.Current(blocked.Intent,last,now,now.AddSeconds(90))==last &&
            AccessReceipt.Current(blocked.Intent,last,now,now.AddSeconds(91)).Internet.State=="unavailable" &&
            AccessReceipt.Current(blocked.Intent,null,now,now.AddMinutes(3)).Launch.State=="unavailable" &&
            AccessReceipt.Current(paused.Intent,last,now,now.AddSeconds(5)).Internet.State=="configured",
            "never claim an old result for a stale worker or changed child controls");
        if(OperatingSystem.IsWindows())check(InternetRules.LayoutMatches(),"native WFP x64 layout");
    }
}
