using FamilyPC;
using System.Globalization;

// Each entry has a corresponding root cause and pre-fix reproduction in the mutation ledger.
// Run all cases before reporting failures so the original failures are independently visible.
internal static class MutationRegressions
{
    public static void Run(string dir,Action<bool,string> check)
    {
        var failures=new List<string>();
        void Expect(string name,bool pass,string observed)
        {
            if (pass) check(true,name);
            else failures.Add($"{name} ({observed})");
        }

        DateTimeOffset start=new(2026,12,21,12,0,0,TimeSpan.Zero);
        var day=DateOnly.FromDateTime(start.DateTime);
        var usage=Usage.Empty();
        var meter=new Meter(usage,TimeZoneInfo.Utc);
        List<Slice> samples=[];
        foreach(int ms in new[]{0,4750,10000,14750,20000})
            meter.Sample("kid",start.AddMilliseconds(ms),1,"paint",samples);
        var charged=usage.Seconds("kid",day);
        int recorded=samples.Sum(s=>s.Seconds);
        Expect("MT-001  timer jitter preserves all 20 seconds",charged==20 && recorded==20,
            $"charged {charged}, history {recorded}");
        meter.Sample("gap",start,1);
        var gap=meter.Sample("gap",start.AddMilliseconds(15001),1);
        Expect("MT-001  overlong gaps are excluded before rounding",gap==0,$"charged {gap}");

        var history=new History(Path.Combine(dir,"calendar.db"));
        var previous=CultureInfo.CurrentCulture;
        try
        {
            // A service and a signed-in administrator can use different Windows regional settings.
            CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("th-TH");
            history.Save(Usage.Empty(),[new("kid",day,12,"paint",10)],day);
            CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
            var first=history.FirstDay("kid",day.AddDays(1));
            var total=history.Day("kid",day).Hours.Sum();
            Expect("MT-002  permanent history uses the same date across calendars",first==day && total==10,
                $"first day {first:yyyy-MM-dd}, history {total}");
        }
        finally { CultureInfo.CurrentCulture=previous; }

        var files=new Files(Path.Combine(dir,"permissions"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var clock=new TestTime(start);
        var control=new Control(device,files,clock,false);
        files.History.Submit("mia","usb",null,start);
        var wish=files.History.Requests("mia").Single();
        control.Apply("mia",new(1,"usb",Paused:false));
        control.Apply("mia",new(2,"approve",RequestId:wish.Id));
        var rule=files.LoadPolicy(device).Rules["mia"];
        Expect("MT-003  approving a pending request preserves an existing permanent storage allowance",
            !rule.StorageBlocked(start.AddMinutes(16)) && rule.AllowStorageUntil==null,
            $"blocked after 16 minutes {rule.StorageBlocked(start.AddMinutes(16))}");

        // An app name supplied by a child is normalized on entry and processed again on approval.
        // A name must stay identical or be rejected before the request can reach a parent.
        control.Apply("mia",new(3,"app",App:"paint",Minutes:0));
        bool rejected=false;
        try { files.History.Submit("mia","app","Paint.exe.exe",start); }
        catch(InvalidDataException) { rejected=true; }
        Expect("Ambiguous app names are rejected on entry",rejected,"accepted repeated suffix");

        // Vary a single live permission across observer ticks. Extending it must
        // never emit an end event into the phone's durable alert queue.
        var archive=files.History;
        control.Apply("mia",new(4,"grant",Mode:"site",Key:"learning.example",Minutes:15));
        archive.ObservePermissions(files.LoadPolicy(device),start);
        var cursor=archive.NewestEvent();
        clock.Time=start.AddMinutes(1);
        control.Apply("mia",new(5,"grant",Mode:"site",Key:"learning.example",Minutes:30));
        archive.ObservePermissions(files.LoadPolicy(device),clock.Time);
        var events=archive.After(cursor);
        Expect("MT-004  extending live access does not notify parents of a revocation",
            events.Length==1 && events[0].Event=="extended",
            "observed "+string.Join(", ",events.Select(e=>e.Event)));

        // All of the membership checks in Together() survived the first pass.
        // The approval path requires every participant to have activity enabled.
        var household=files.LoadPolicy(device) with {Family=Demo.Examples()};
        var guest=household.Rules["noah"];
        household.Rules["noah"]=guest with {Paused=false,Options=guest.Controls with {Activity=false}};
        bool refused=false;
        try {archive.Submit("mia","together","noah",start,zone:device.Zone(),latest:()=>household);}
        catch(InvalidDataException){refused=true;}
        var pending=archive.Requests("mia").Any(w=>w.Kind=="together" && w.Status=="pending");
        Expect("MT-007  together requests exclude siblings whose activity tracking is off",
            refused && !pending,$"refused {refused}, pending {pending}");

        if (failures.Count>0) throw new Exception(string.Join(Environment.NewLine,failures));
    }
}
