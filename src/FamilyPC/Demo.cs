namespace FamilyPC;

public static class Demo
{
    public static FamilyPlan Examples()
    {
        var features=new Features(Profiles:true,Schedule:true,Vacation:true,Budgets:true,Exemptions:true,Shared:true,
            Together:true,Messages:true,Wishlist:true,SwitchUser:true,Timeline:true,Digest:true,AskProfile:true,
            AskCategory:true,AskTogether:true,Explanations:true,Simulator:true,Reasons:true);
        ChildPlan Example(int play)=>new(features,
            [new("study","Homework",WebMode:"approved",Limits:new(){{"games",0}}),
             new("free","Free time",Limits:new(){{"games",play}}),new("trip","Vacation",180,[new("08:00","21:00")])],
            Enum.GetNames<DayOfWeek>().SelectMany(day=>new Assignment[]{
                new("study","14:00","16:00",day),new("free","16:00","18:00",day)}).ToArray(),
            [new("school","Schoolwork",-1,["winword"],["typing.com","khanacademy.org"],true),
             new("games","Games",play,["blocks"],["games.example"]),new("movies","Videos",30,[],["video.example"])]);
        return new(new(){{"mia",Example(45)},{"noah",Example(30)}},
            [new("afternoon","Family time","cap",180,new(){{"mia",45},{"noah",45}}),
             new("movie","Movie night","together",90,new(){{"mia",0},{"noah",0}})],true);
    }

    // A separate fictional household for UI walkthroughs. Never touch an enrolled store.
    public static void Showcase(Files files)
    {
        var device=files.LoadDevice();
        var policy=files.LoadPolicy(device);
        var now=new DemoTime().GetUtcNow();
        var day=DateOnly.FromDateTime(now.Date);
        var rule=policy.Rules["mia"] with
        {
            Options=new(WebHistory:true,FullHistory:true,RequireChrome:true,ProgramControl:true,InternetControl:true,
                IdleLockMinutes:10,BlockGuest:true),
            Apps=new(){{"mspaint",30},{"blocks",0}},SiteLimits=new(){{"typing.com",25}},
            InternetApps=["chrome","learn"],Schedule=new(new(){{"Saturday",new(120,[new("08:00","12:00"),new("14:00","18:30")])}},
                new(){{day.AddDays(3).ToString("yyyy-MM-dd"),new(150,[new("08:30","19:00")])}}),
            Grants=[new("site","library.example",now.AddMinutes(22))]
        };
        policy.Rules["mia"]=rule;
        policy=policy with {Family=Examples()};
        Files.Write(files.PolicyFile,policy);
        var usage=files.LoadUsage() with {Health=new()
        {
            ["Family PC"]="Sample household · Preview",["Chrome reporting"]="Sample signal received",
            ["Local backup"]="Sample verified snapshot · 14 copies",["Automatic updates"]="Waiting for the quiet window",
            ["AC power"]="Sleep and hibernation disabled on AC",["OpenSSH"]="Running · Automatic",["Codex CLI"]="Check · Awaiting administrator task"
        }};
        var preview=Protection.Pending("Preview only");
        usage.Now["mia"]=new("active","preview",null,"chrome",true,"preview",true,
            new(Protection.Verified("Dashboard connected"),Protection.Verified("Reporting · v2.2.0"),preview,preview,preview,preview,
            "typing.com",false));
        var history=files.History;
        history.Save(usage,[],day);
        foreach(var child in device.Children)
        {
            Files.Write(files.PathOf($"reports/inventory-{child.Id}.json"),new ProgramSnapshot(now.AddMinutes(-5),
                [new("Google Chrome","Google LLC","Sample","Computer","64-bit list","chrome"),new("Learn Studio","Sample publisher","3.2","Computer","64-bit list","learn"),
                 new("Blocks","Sample games","1.4","Profile"),new("Paint","Microsoft","Example","Package")],
                ["chrome","learn","blocks"],["reader"],false));
        }
        history.Event("","installed","product","Learn Studio",now.AddDays(-3),"Computer · 64-bit list · Sample publisher · 3.1 · learn.exe");
        history.Event("mia","installed","product","Blocks",now.AddDays(-2),"Profile · Sample games · 1.4");
        history.Event("","updated","product","Learn Studio",now.AddHours(-3),"Computer · 64-bit list · Sample publisher · 3.1 → 3.2 · learn.exe");
        history.Event("mia","removed","product","Reading practice",now.AddHours(-1),"Profile · Sample lessons · 2.0");
        history.Weekly("noah",DateOnly.FromDateTime(now.Date),now);
        history.Event("","alert","computer","Codex CLI",now.AddHours(-2));
        history.Event("mia","granted","site","library.example",now.AddMinutes(-8));
        history.Send("mia","Alex","Dinner is at six. Please finish your project before then.",now.AddMinutes(-10));
        history.ChildAction("mia",policy.Plan.For("mia").Features,"wish-game","Space explorer",now.AddMinutes(-34));
        history.Submit("mia","internet","blocks",now.AddMinutes(-27));
        history.Submit("mia","time",null,now.AddMinutes(-5));
        history.Event("mia","blocked","site","games.example",now.AddMinutes(-15),"Games budget used up · Homework");
        history.Seen("mia",new(Guid.NewGuid().ToString("N"),now.AddMinutes(-15),new("games.example","https://games.example/",null),true),device.Zone());
        history.Seen("mia",new(Guid.NewGuid().ToString("N"),now.AddMinutes(-6),new("library.example","https://library.example/exhibits","The Solar System")),device.Zone());
    }

    public static void Create(Files files,bool detailed=false)
    {
        var device = new Device("Family PC", "demo.example.test", "192.168.1.20", "UTC", false,
            [new("mia", "Mia", "S-1-5-21-1-2-3-1001"), new("noah", "Noah", "S-1-5-21-1-2-3-1002")]);
        var policy = new Policy(1, new()
        {
            ["mia"] = new(new(90, "07:00", "19:30"), new(120, "08:00", "20:00"), ["khanacademy.org", "scratch.mit.edu", "typing.com"]),
            ["noah"] = new(new(60, "08:00", "18:00"), new(90, "08:00", "19:00"), ["pbskids.org", "typing.com"], true)
        });
        var now = new DemoTime().GetUtcNow();
        var usage = Usage.Empty() with { Updated = now, Revision = 1 };
        usage.Now["mia"] = new("active", "preview", null, "msedge", true, ShareReady:true);
        usage.Now["noah"] = new("locked", "preview");
        static Dictionary<DateOnly, int> Week(DateTimeOffset now, int[] minutes) =>
            minutes.Select((m, i) => (day: DateOnly.FromDateTime(now.Date).AddDays(i - 6), m))
                .ToDictionary(v => v.day, v => v.m * 60);
        usage.Days["mia"] = Week(now, [38, 62, 27, 0, 73, 52, 44]);
        usage.Days["noah"] = Week(now, [15, 20, 40, 25, 0, 32, 18]);
        Directory.CreateDirectory(files.PathOf("control"));
        Directory.CreateDirectory(files.PathOf("reports"));
        Files.Write(files.PathOf("device.json"), device);
        Files.Write(files.PolicyFile, policy);
        var slices = new List<Slice>();
        foreach (var (id, days) in usage.Days)
        {
            foreach (var (day, seconds) in days)
            {
                slices.Add(new(id, day, 10, "winword", seconds / 4));
                slices.Add(new(id, day, 12, "mspaint", seconds / 4));
                if(detailed && id=="mia")
                {
                    var at=new DateTimeOffset(day.ToDateTime(new TimeOnly(15,0)),TimeSpan.Zero);
                    slices.Add(new(id,day,15,"chrome",seconds/2,new(Guid.NewGuid().ToString("N"),at,
                        new("typing.com","https://typing.com/lessons/unit-4?practice=1#lesson","Keyboard practice · Home row")),
                        new(at.ToUnixTimeSeconds(),"Homework","Schoolwork",null,"",true,
                            [new("mia","category","school",seconds/2),new("mia","offset","",-seconds/2)])));
                }
                else slices.Add(new(id, day, 15, "msedge", seconds / 2));
            }
        }
        files.History.Save(usage, slices, DateOnly.FromDateTime(now.Date));
        files.History.Submit("noah", "site", "science.example", now.AddMinutes(-20));
        if(detailed)Showcase(files);
    }
}

public class DemoTime : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(DateTime.UtcNow.Date.AddHours(15).AddMinutes(14), TimeSpan.Zero);
}
