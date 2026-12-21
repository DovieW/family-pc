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
        var rules=InternetRule.Plan([blocked.Internet,paused.Internet]).ToArray();
        foreach(var layer in new[]{InternetRule.V4,InternetRule.V6})
        {
            check(rules.Where(x=>x.Layer==layer && x.Sid==c.Sid).Select(x=>x.Path).ToArray() is [chrome,null] &&
                rules.Where(x=>x.Layer==layer && x.Sid==d.Sid).Select(x=>x.Path).ToArray() is [game,null],
                "Windows per-user network exceptions and default deny "+layer);
        }
        check(!InternetRule.Plan([]).Any() && InternetRule.Plan([new(c.Sid,[])]).All(i=>!i.Allow),
            "no filter for disabled profiles and no implicit internet exception");
        if(OperatingSystem.IsWindows())check(InternetRules.LayoutMatches(),"native WFP x64 layout");
    }
}
