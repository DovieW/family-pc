using FamilyPC;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class SettingsChecks
{
    internal static void Run(string root, Action<bool,string> check)
    {
        void Reject<T>(Action action,string label) where T:Exception
        {
            try { action(); }
            catch (T) { check(true,label);return; }
            throw new Exception("Expected rejection: "+label);
        }
        var files=new Files(Path.Combine(root,"settings"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var policy=files.LoadPolicy(device);
        var rule=policy.Rules["mia"];
        var defaults=rule.Controls;
        var time=new DateTimeOffset(2026,12,21,9,0,0,TimeSpan.Zero);
        var date=DateOnly.FromDateTime(time.DateTime);
        var admin=new Control(device,files,new TestTime(time),true);
        check(rule.Options==null && defaults==new ChildOptions() && policy.Computer==null &&
            policy.Checks==new ComputerOptions() && !policy.Checks.HardwareStatus && policy.Checks.AutomaticUpdates,
            "older policies keep existing limits, with hardware reporting and idle lock off");

        void Catalog<T>(T value,OptionGroup[] groups,string label)
        {
            var fields=JsonSerializer.SerializeToElement(value,Files.Json).EnumerateObject()
                .Where(p=>p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False).Select(p=>p.Name);
            var previous=new HashSet<string>();
            foreach(var item in groups.SelectMany(g=>g.Items))
                if(item.Requires!=null && !previous.Contains(item.Requires) ||
                   item.AlsoRequires!=null && !previous.Contains(item.AlsoRequires) || !previous.Add(item.Key))
                    throw new Exception("Duplicate or unordered dependency "+item.Key);
            check(previous.SetEquals(fields),label);
        }
        Catalog(defaults,OptionsCatalog.Child,"both child editors contain every switch once in dependency order");
        Catalog(policy.Checks,OptionsCatalog.Computer,"both computer editors contain every switch once in dependency order");
        check(!defaults.LocksAfter(long.MaxValue),"zero idle lock never disconnects");
        foreach(int minutes in new[]{1,7,240})
        {
            var idle=new ChildOptions(IdleLockMinutes:minutes);
            idle.Validate();
            long boundary=TimeSpan.FromMinutes(minutes).Ticks;
            check(!idle.LocksAfter(-1) && !idle.LocksAfter(0) && !idle.LocksAfter(boundary-1) &&
                idle.LocksAfter(boundary) && idle.LocksAfter(boundary+1),"idle lock includes exact minute "+minutes);
        }
        foreach(int minutes in new[]{-1,241})
            Reject<InvalidDataException>(()=>admin.Apply("mia",new(1,"options",Options:new(IdleLockMinutes:minutes))),
                "invalid idle lock never saved "+minutes);
        Reject<InvalidDataException>(()=>admin.Apply("mia",new(1,"options")),"reject empty child options");
        Reject<InvalidDataException>(()=>admin.Apply("mia",new(1,"computer")),"reject empty computer options");
        var types=new Dictionary<string,ChildOptions>
        {
            ["time"]=new(AskTime:false),["site"]=new(AskSite:false),["app"]=new(AskApp:false),
            ["install"]=new(AskInstall:false),["usb"]=new(AskUsb:false),["remind"]=new(Reminders:false)
        };
        var none=new ChildOptions(Requests:false);
        check(!defaults.CanAsk("anything") && types.Keys.All(k=>defaults.CanAsk(k) && !none.CanAsk(k)),
            "master request switch and unknown request kinds");
        foreach(var (disabled,options) in types)
            check(types.Keys.All(k=>options.CanAsk(k)==(k!=disabled)),"independent request switch "+disabled);
        var off=new ChildOptions(Activity:false,IdleLockMinutes:9);
        check(!off.CanAsk("app") && !off.CanAsk("time") && off.CanAsk("install") && off.CanAsk("site") &&
            !new ChildOptions(DailyLimit:false).CanAsk("time") && !new ChildOptions(Websites:false).CanAsk("site") &&
            !new ChildOptions(AppLimits:false).CanAsk("app"),"only request actions supported by active rules");
        var test=rule with {Options=off,Apps=new(){["paint"]=0}};
        var limit=test.At(time.DateTime,5400);
        check(limit.Reason=="available" && test.At(time.Date,5400).Reason=="schedule" &&
            (test with { Paused=true }).At(time.DateTime,5400).Reason=="paused","tracking off leaves hours and pause independent");
        var flexible=test with {Options=new ChildOptions(Hours:false)};
        check(flexible.At(time.Date,5399).Reason=="available" && flexible.At(time.Date,5400).Reason=="limit" &&
            (test with {Options=new ChildOptions(DailyLimit:false)}).At(time.DateTime,5400).Reason=="available",
            "hours and allowance can be disabled separately");
        bool Restricted(ChildOptions controls)=>AppState.Calculate(test with {Options=controls},limit,[],true).Restricted.Contains("paint");
        check(Restricted(defaults) && !Restricted(off) && !Restricted(new(AppLimits:false)),"disabled limits leave foreground apps alone");
        admin.Apply("mia",new(1,"options",Options:off));
        var allOff=new ComputerOptions(false,false,false,false,false,false,false,false);
        if (OperatingSystem.IsWindows())
        {
            var health=Health.Inspect(files,allOff);
            check(new[]{"OpenSSH","SSH listener","SSH remote check","Tailscale service","Tailscale connection","Codex remote check","AC power","Codex CLI","Codex startup",
                "Windows sign-in","Administrator startup","Application Identity","AppLocker","Sign-in hardware"}.All(k=>!health.ContainsKey(k))
                && health["Automatic updates"].StartsWith("Off") && health.ContainsKey("Family PC worker"),
                "disabled Windows diagnostics and updates leave core service health");
            var hardware=Health.Inspect(files,allOff with {HardwareStatus=true});
            check(hardware["Sign-in hardware"].Contains("camera(s)") && hardware.Count==health.Count+1,
                "opt-in Windows hardware counts use SetupAPI without opening the camera");
        }
        Reject<StalePolicyException>(()=>admin.Apply("noah",new(1,"computer",Computer:allOff)),"PC changes respect child revision");
        admin.Apply("noah",new(2,"computer",Computer:allOff));
        var current=files.LoadPolicy(device);
        check(current.Revision==3 && current.Checks==allOff && current.Rules["mia"].Controls==off &&
            current.Rules["noah"].Controls==defaults && current.Rules["noah"].Paused,
            "one child and computer preferences persist independently");
        admin.Apply("mia",new(3,"options",Options:off));
        check(files.LoadPolicy(device).Checks==allOff,"child edits preserve PC preferences");
        Files.Write(files.PolicyFile,current);
        var dashboard=JsonSerializer.SerializeToElement(admin.Dashboard(),Files.Json);
        check(dashboard.GetProperty("children")[0].GetProperty("reading").GetProperty("app").ValueKind==JsonValueKind.Null,
            "display clears the last foreground app as soon as activity is disabled");
        check(!dashboard.GetProperty("computer").GetProperty("openSsh").GetBoolean() &&
            dashboard.GetProperty("children")[0].GetProperty("options").GetProperty("idleLockMinutes").GetInt32()==9,
            "phone reports current computer and child preferences");
        string answer=Guid.NewGuid().ToString("N");
        current.Rules["mia"]=current.Rules["mia"] with {Paused=true, BonusDate=date,BonusMinutes=45,
            Apps=new(){["paint"]=25},AllowStorageUntil=time.AddMinutes(13),Answers=new(){[answer]=new("approved",time)}};
        Files.Write(files.PolicyFile,current);
        var path=files.PathOf("settings.json");
        int Command(string name,params string[] args)
        {
            using var output=new StringWriter();
            using var error=new StringWriter();
            return SettingsCommand.Run([name,files.PathOf(""),path,..args],output,error);
        }
        check(Command("export-settings")==0 && Command("export-settings")==1,"exports require a new file");
        var json=File.ReadAllText(path);
        check(new[]{"Mia","Noah","S-1-","192.168.",answer,"paused","bonus","allowStorageUntil","answers","requests\": [","science.example","msedge"}
            .All(name=>!json.Contains(name,StringComparison.Ordinal)),"portable rules omit names, SID, network, history, requests and temporary grants");
        var settings=FamilySettings.Read(path);
        check(SettingsDiff.Between(current,settings.Merge(current,device)).Count==0,
            "unchanged repository file has no differences including during temporary grants");
        var changed=settings with {Computer=allOff with { HardwareStatus=true },Profiles=new(settings.Profiles)};
        changed.Profiles["mia"]=changed.Profiles["mia"] with
        {
            School=new(80,"09:00","16:00"),Weekend=new(40,"09:00","20:00"),Sites=["library.example"],
            BlockedSites=["typing.com"],Apps=new() {["paint"]=0,["draw"]=20},ShareMode="off",BlockStorage=false,
            WebMode="blocked",Options=off with {IdleLockMinutes=15, AskApp=false}
        };
        var differences=SettingsDiff.Between(current,changed.Merge(current,device));
        check(differences.Count==10+rule.Sites.Length+1 && differences.All(d=>d.Profile is null or "mia") &&
            differences.Contains(new SettingChange(null,"Camera and sensor status","Off","On")) &&
            differences.Contains(new SettingChange("mia","Site · typing.com","Approved","Blocked")) &&
            differences.Contains(new SettingChange("mia","App · paint","25 min","Blocked")) &&
            differences.Contains(new SettingChange("mia","App · draw","No limit","20 min")) &&
            differences.Contains(new SettingChange("mia","Idle lock","9 min","15 min")),
            "review shows child, PC, app, website and schedule changes before import");
        check(settings.Profiles.Count==2 && settings.Computer==allOff && settings.Profiles["mia"].Options==off &&
            settings.Profiles["mia"].Apps["paint"]==25,"file retains only long-term rules and switches");
        Reject<InvalidDataException>(()=>(settings with {Schema=4}).Merge(current,device),"reject unknown settings version");
        Reject<InvalidDataException>(()=>(settings with {Profiles=[]}).Merge(current,device),"reject empty profile set");
        var extra=new Dictionary<string,ProfileSettings>(settings.Profiles) {["unknown"]=settings.Profiles["mia"]};
        Reject<InvalidDataException>(()=>(settings with {Profiles=extra}).Merge(current,device),"reject additional profile");
        extra.Remove("mia");
        Reject<InvalidDataException>(()=>(settings with {Profiles=extra}).Merge(current,device),"reject a different profile with same count");
        var missing=new Dictionary<string,ProfileSettings>(settings.Profiles){["mia"]=null!};
        Reject<InvalidDataException>(()=>(settings with {Profiles=missing}).Merge(current,device),"reject null profile in matching roster");
        Reject<InvalidDataException>(()=>(rule with {Sites=[null!]}).Validate(),"reject null approval in imported site list");
        Reject<InvalidDataException>(()=>(rule with {BlockedSites=[null!]}).Validate(),"reject null domain in imported block list");
        var usb=settings.Profiles["mia"] with {BlockStorage=false};
        check(usb.Apply(current.Rules["mia"]).AllowStorageUntil==null &&
            settings.Profiles["mia"].Apply(current.Rules["mia"] with {BlockStorage=false}).AllowStorageUntil==null,
            "USB policy change clears obsolete temporary exception");
        check(Command("apply-settings")==2 && Command("apply-settings","0")==2 &&
            Command("apply-settings","2")==3 && files.LoadPolicy(device).Revision==3,"imports require current revision");
        foreach(string key in new[]{"activity","idleLockMinutes","askTime","websites"})
        {
            var doc=JsonNode.Parse(json)!;
            doc["profiles"]!["mia"]!["options"]!.AsObject().Remove(key);
            File.WriteAllText(path,doc.ToJsonString());
            check(Command("apply-settings","3")==1,"reject incomplete profile without "+key);
        }
        File.WriteAllText(path,json.Replace("\"power\": false","\"power\": false, \"power\": true"));
        check(Command("apply-settings","3")==1,"reject duplicate switches");
        File.WriteAllText(path,json.Replace("\"openSsh\"","\"openShell\""));
        check(Command("apply-settings","3")==1,"reject misspelled computer setting");
        settings.Profiles["mia"]=settings.Profiles["mia"] with {Options=new(IdleLockMinutes:241)};
        Files.Write(path,settings);
        check(Command("check-settings")==1 && Command("apply-settings","3")==1 &&
            files.LoadPolicy(device).Revision==3,"invalid settings cannot replace live policy");
        settings.Profiles["mia"]=settings.Profiles["mia"] with {Options=new(IdleLockMinutes:3),Sites=["school.example"]};
        Files.Write(path,settings with {Computer=new(HardwareStatus:true)});
        check(Command("check-settings")==0 && files.LoadPolicy(device).Revision==3,"check is read-only");
        using var report=new StringWriter();
        check(SettingsCommand.Run(["check-settings",files.PathOf(""),path],report,TextWriter.Null)==0,"review portable changes");
        var diff=JsonNode.Parse(report.ToString())!;
        string review=diff["review"]!.GetValue<string>();
        check(review.Length==64 && diff["changes"]!.GetValue<int>()==diff["comparison"]!.AsArray().Count &&
            diff["comparison"]!.AsArray().Any(x=>x!["setting"]!.GetValue<string>()=="Site · school.example") &&
            !report.ToString().Contains(answer),"CLI review lists per-setting differences without live data");
        var reviewedFile=File.ReadAllText(path);
        Files.Write(path,settings);
        check(Command("apply-settings","3",review)==3 && files.LoadPolicy(device).Revision==3,
            "edited settings cannot reuse the prior file review");
        File.WriteAllText(path,reviewedFile);
        check(Command("apply-settings","3",review)==0 && Command("apply-settings","3",review)==3,"one application per reviewed revision");
        var imported=files.LoadPolicy(device);
        var result=imported.Rules["mia"];
        check(imported.Revision==4 && imported.Checks.HardwareStatus && result.Sites.SequenceEqual(["school.example"]) &&
            result.Controls.IdleLockMinutes==3 && result.Paused && result.BonusMinutes==45 && result.BonusDate==date &&
            result.AllowStorageUntil==time.AddMinutes(13) && result.Answers?[answer].Status=="approved" &&
            files.History.Requests("noah").Single().Target=="science.example","reapply updates rules and keeps live state and history");
        Reject<InvalidDataException>(()=>Files.Write(path,new string('x',1024*1024)),"oversized writes are refused");
        check(FamilySettings.Read(path).Profiles.Count==2,"failed export leaves previous file intact");
    }
}
