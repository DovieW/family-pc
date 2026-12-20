using FamilyPC;
using System.Text.Json;

internal static class Boundaries
{
    private static bool Invalid(Action fn)
    {
        try { fn(); return false; }
        catch (InvalidDataException) { return true; }
    }

    public static void Run(string dir, Action<bool,string> check)
    {
        var files=new Files(Path.Combine(dir,"boundaries"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var policy=files.LoadPolicy(device);
        var rule=policy.Rules["mia"];
        var clock=new TestTime(new DateTimeOffset(2026,12,21,12,0,0,TimeSpan.Zero));
        var now=clock.Time;
        var day=DateOnly.FromDateTime(now.Date);
        var control=new Control(device,files,clock,false);
        var meterUsage=Usage.Empty();
        var meter=new Meter(meterUsage,TimeZoneInfo.Utc);
        var slices=new List<Slice>();
        meter.Sample("a",now.AddSeconds(-15),1,"word",slices);
        check(meter.Sample("a",now,1,"other",slices)==15 && slices.Count==1 &&
            slices[0]==new Slice("a",day,11,"word",15),"include exactly 15 seconds with no empty hour at the end");
        meter.Sample("a",now.AddDays(6),null);
        check(meterUsage.Seconds("a",day)==15,"keep the oldest of seven dashboard days");
        meter.Sample("a",now.AddDays(7),null);
        check(meterUsage.Seconds("a",day)==0,"only the summary expires after seven days");
        slices.Clear();
        meter.Sample("b",now,2,"word",slices);
        check(meter.Sample("b",now.AddMilliseconds(750),2,"word",slices)==0 && slices.Count==0,
            "a partial second cannot be charged early");
        meter.Sample("b",now.AddMilliseconds(750),2,"word",slices);
        check(meter.Sample("b",now.AddMilliseconds(1100),2,"word",slices)==1,"duplicate timestamps preserve partial seconds");
        meter.Sample("b",now.AddMilliseconds(1900),null);
        meter.Sample("b",now.AddMilliseconds(2000),3);
        check(meter.Sample("b",now.AddMilliseconds(2550),3)==1,"no fractional carry to another session");
        meter.Sample("c",now.AddHours(12).AddSeconds(-2.25),3,"word",slices);
        meter.Sample("c",now.AddHours(12).AddSeconds(3.25),3,"paint",slices);
        check(meterUsage.Seconds("c",day)==3 && meterUsage.Seconds("c",day.AddDays(1))==2 &&
            slices.Where(s=>s.Child=="c").Sum(s=>s.Seconds)==5,"history and limit agree across a fractional midnight");

        var empty=new History(Path.Combine(dir,"missing.db"));
        check(empty.Snapshot().Updated==DateTimeOffset.MinValue && empty.Day("x",day).Hours.Sum()==0 &&
            empty.FirstDay("x",day)==day && empty.Requests("x").Length==0,"empty database before first save");
        var usage=Usage.Empty() with {Updated=now,Revision=1};
        usage.Now["mia"]=new("active","preview",App:"word");
        var archive=files.History;
        archive.Save(usage, [new("x",day,9,"word",5), new("x",day.AddDays(1),9,"word",18)],day);
        archive.Save(usage, [new("x",day,9,"word",7),new("x",day,9,"paint",20),new("x",day,10,"word",3)],day);
        var report=archive.Day("x",day);
        check(report.Hours[9]==32 && report.Hours[10]==3 && report.Apps.SequenceEqual([new("paint",20),new("word",15)]),
            "merge repeated writes by hour and sort apps by total duration");
        check(archive.FirstDay("x",day.AddDays(3))==day && archive.Day("x",day.AddDays(1)).Hours.Sum()==18,
            "find the first active date without mixing earlier activity into later days");
        check(control.HistoryFor("mia",day).Date==day && Invalid(()=>control.HistoryFor("other",day)),
            "history allows today for enrolled children only");
        JsonElement Home()=>JsonSerializer.SerializeToElement(control.Dashboard(),Files.Json);
        var home=Home();
        var person=home.GetProperty("children")[0];
        check(home.GetProperty("applied").GetBoolean() && home.GetProperty("updated").GetDateTimeOffset()==now &&
            person.GetProperty("reading").GetProperty("app").GetString()=="word","fresh snapshot reports applied policy and app");
        var days=person.GetProperty("days");
        check(days.GetArrayLength()==7 && days[0].GetProperty("date").Deserialize<DateOnly>()==day.AddDays(-6) &&
            days[6].GetProperty("date").Deserialize<DateOnly>()==day,"seven-day summary includes today");
        foreach(int offset in new[]{-6,-5,35,36})
        {
            clock.Time=now.AddSeconds(offset);
            var state=Home();
            bool fresh=offset is -5 or 35;
            check(state.GetProperty("fresh").GetBoolean()==fresh && state.GetProperty("applied").GetBoolean()==fresh &&
                (state.GetProperty("children")[0].GetProperty("reading").ValueKind==JsonValueKind.Object)==fresh,
                $"dashboard freshness at {offset} seconds");
        }
        clock.Time=now;
        int revision=1;
        void Apply(string action,int? minutes=null,string? site=null,string? app=null,string? mode=null) =>
            control.Apply("mia",new(revision++,action,Minutes:minutes,Site:site,App:app,Mode:mode));
        Rule Current()=>files.LoadPolicy(device).Rules["mia"];
        Apply("bonus",30);
        Apply("bonus",60);
        check(Current().BonusMinutes==90 && !Home().GetProperty("applied").GetBoolean(),"bonus stacks while new policy awaits worker");
        Apply("resetBonus");
        check(Current().BonusMinutes==0 && Current().BonusDate==null,"reset clears the bonus date and amount");
        Apply("app",0,app:"mspaint");
        Apply("app",app:"mspaint");
        check(!Current().Apps!.ContainsKey("mspaint"),"remove app limit");
        Apply("blockSite",site:"one.test");
        Apply("blockSite",site:"two.test");
        Apply("unblockSite",site:"one.test");
        check(Current().BlockedSites!.SequenceEqual(["two.test"]),"unblock one domain without removing the other");
        Apply("usb",15);
        check(!Current().StorageBlocked(now.AddMinutes(15).AddTicks(-1)) && Current().StorageBlocked(now.AddMinutes(15)),
            "entire temporary storage window and exact expiry");
        foreach(string mode in new[]{"ask","off","signin"})
        {
            Apply("shareMode",mode:mode);
            check(Current().ShareMode==mode,"sharing preference "+mode);
        }
        var demo=new Control(device,files,clock,true);
        clock.Time=now.AddDays(1);
        var preview=JsonSerializer.SerializeToElement(demo.Dashboard(),Files.Json);
        check(preview.GetProperty("applied").GetBoolean() && preview.GetProperty("fresh").GetBoolean() &&
            preview.GetProperty("children")[0].GetProperty("reading").GetProperty("state").GetString()=="active" &&
            preview.GetProperty("children")[1].GetProperty("reading").GetProperty("state").GetString()=="locked",
            "preview distinguishes paused and available children");
        Validate(rule,device,policy,check);
    }

    private static void Validate(Rule rule,Device device,Policy policy,Action<bool,string> check)
    {
        new Plan(0,"00:00","23:59").Validate();
        new Plan(1440,"00:00","23:59").Validate();
        check(Invalid(()=>new Plan(1,"08:00","08:00").Validate()),"zero-length window rejected");
        check(Invalid(()=>(policy with {Revision=0}).Validate(device)) &&
            Invalid(()=>(policy with {Rules=new() {["mia"]=rule,["unlisted"]=rule}}).Validate(device)),
            "validate policy revision and every child identity");
        var minimal=JsonSerializer.Deserialize<Rule>(JsonSerializer.Serialize(new{rule.School,rule.Weekend,rule.Sites},Files.Json),Files.Json)!;
        check(!minimal.Paused && minimal.BlockStorage && minimal.ShareMode=="signin","default policy when optional fields are omitted");
        var sites=Enumerable.Range(1,200).Select(n=>$"s{n}.example").ToArray();
        var blocked=Enumerable.Range(1,200).Select(n=>$"b{n}.example").ToArray();
        var apps=Enumerable.Range(1,100).ToDictionary(n=>$"app{n}",_=>1440);
        var answers=Enumerable.Range(1,32).ToDictionary(_=>Guid.NewGuid().ToString("N"),_=>new Outcome("approved",DateTimeOffset.UnixEpoch));
        (rule with {Sites=sites,BlockedSites=blocked,Apps=apps,Answers=answers,BonusMinutes=1440}).Validate();
        var invalid=new (string,Rule)[]{
            ("negative bonus",rule with {BonusMinutes=-1}),
            ("bonus above the ceiling",rule with {BonusMinutes=1441}),
            ("negative app time",rule with {Apps=new(){["paint"]=-1}}),
            ("unrecognized answer",rule with {Answers=new(){[Guid.NewGuid().ToString("N")]=new("other",DateTimeOffset.UnixEpoch)}}),
            ("invalid request id",rule with {Answers=new(){["bad"]=new("approved",DateTimeOffset.UnixEpoch)}}),
            ("oversized approved list",rule with {Sites=[..sites,"other.example"]}),
            ("oversized blocked list",rule with {BlockedSites=[..blocked,"other.example"]}),
            ("duplicate approvals",rule with {Sites=["x.test","x.test"]}),
            ("duplicate blocks",rule with {BlockedSites=["x.test","x.test"]}),
            ("unnormalized approved domain",rule with {Sites=["S.test"]}),
            ("unnormalized blocked domain",rule with {BlockedSites=["B.test"]}),
            ("overlapping domain lists",rule with {BlockedSites=[rule.Sites[0]]})
        };
        foreach(var (name,entry) in invalid) check(Invalid(entry.Validate),"reject "+name);
        foreach(var app in new[]{"paint.","paint .exe","paint..exe","c:/paint"})
            check(Invalid(()=>Guard.App(app)),"reject noncanonical app "+app);
        string longest=string.Join('.',new string('a',63),new string('b',63),new string('c',63),new string('d',61));
        check(Guard.Domain("a.co")=="a.co" && Guard.Domain(longest)==longest &&
            Invalid(()=>Guard.Domain(longest+"x")),"domain length boundaries");
    }
}
