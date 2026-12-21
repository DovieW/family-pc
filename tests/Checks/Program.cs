using FamilyPC;
using System.Text.Json;
using PrivacyAction = FamilyPC.ChromePrivacy.Action;

if(args is ["--wfp-rehearsal"])
{
    if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
    WindowsNetworkChecks.Run();
    return;
}

if (args is ["--profile-clocks"])
{
    ProfileClocks.Run();
    return;
}

if (args is ["--shared-clocks"])
{
    SharedClocks.Run();
    return;
}

if (args is ["--endurance",var hours])
{
    Endurance.Run(int.Parse(hours,System.Globalization.CultureInfo.InvariantCulture));
    return;
}

if (args is ["check-package",var package])
{
    // Exercise the actual signing and Windows package extraction code with
    // temporary synthetic trust. No production key, executable or service runs.
    var sandbox=Directory.CreateTempSubdirectory("package-test-");
    try
    {
        var path=Path.Combine(sandbox.FullName,ReleaseInfo.Archive);
        File.Copy(package,path);
        var keys=Path.Combine(sandbox.FullName,"ephemeral");
        ReleaseInfo.NewKey(keys,"example/family");
        var metadata=ReleaseInfo.Sign(keys,path);
        var verified=ReleaseInfo.Verify(Files.Read<UpdateSettings>(Path.Combine(keys,"updates.json")),
            File.ReadAllBytes(Path.Combine(sandbox.FullName,ReleaseInfo.Manifest)),
            File.ReadAllBytes(Path.Combine(sandbox.FullName,ReleaseInfo.Signature)));
        if(verified!=metadata)throw new InvalidDataException("Package verification failed.");
        Console.WriteLine(JsonSerializer.Serialize(new{sha256=verified.Sha256,version=verified.Version,
            bytes=verified.Bytes,testSignatureVerified=true}));
    }
    catch(InvalidDataException error)
    {
        Console.Error.WriteLine(error.Message);
        Environment.ExitCode=1;
    }
    finally{sandbox.Delete(true);}
    return;
}

if (args is ["service-check", var serviceRoot] && Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted")
{
    await Network.CheckedService(new Files(serviceRoot));
    return;
}

if (args is ["chrome-fixture", var archive])
{
    await ChromeFixture.Run(archive);
    return;
}

int checks = 0;
void Check(bool result, string label)
{
    if (!result) throw new Exception("Failed: " + label);
    Console.WriteLine("PASS  " + label);
    ++checks;
}
void Reject<T>(Action action, string label) where T : Exception
{
    try { action(); } catch (T) { Check(true, label); return; }
    throw new Exception("Unexpected success: " + label);
}

var dir = Directory.CreateTempSubdirectory();
var mutant = args is ["--mutant"];
try
{
    var files = new Files(dir.FullName);
    Demo.Create(files);
    var device = files.LoadDevice();
    var policy = files.LoadPolicy(device);
    var rule = policy.Rules["mia"];
    BrowserChecks.Run(rule,Check,mutant);
    SettingsChecks.Run(dir.FullName,Check);
    Check(ChromePrivacy.Disabled == 1 && ChromePrivacy.Policy == "IncognitoModeAvailability" &&
        ChromePrivacy.Path == @"Software\Policies\Google\Chrome", "Chrome per-user Incognito policy");
    Check(ChromePrivacy.Plan(false,false,null)==PrivacyAction.Ignore,"preview leaves a new profile unchanged");
    Check(ChromePrivacy.Plan(false,true,1)==PrivacyAction.Retained,"preview reports retained Incognito policy");
    Check(ChromePrivacy.Plan(true,false,null)==PrivacyAction.Apply,"disable Incognito on first enforcement");
    Check(ChromePrivacy.Plan(true,false,1)==PrivacyAction.Ignore,"leave an existing restriction unowned");
    Check(ChromePrivacy.Plan(true,true,1)==PrivacyAction.Ignore,"avoid repeated registry writes");
    Check(ChromePrivacy.Plan(true,true,0)==PrivacyAction.Apply,"restore managed restriction");
    foreach (var external in new object[]{0,2,"1",1L})
        Check(ChromePrivacy.Plan(true,false,external)==PrivacyAction.Conflict,"preserve externally managed Chrome settings");
    Check(rule.ShareMode == "signin","default sharing requires local sign-in choice");
    Reject<InvalidDataException>(() => (rule with {ShareMode="invalid"}).Validate(),"sharing mode allowlist");
    await LiveChecks.Run(device,Check);
    await ServiceChecks.Run(Check);
    await ReleaseTests.Run(dir.FullName,Check,mutant);
    Reject<InvalidDataException>(()=>new CheckSettings(device.Children[0].Sid).Validate(device),"child identity cannot be the maintenance account");
    new CheckSettings("S-1-5-21-1-2-3-5555",@"\Family\CLI").Validate(device);
    Reject<InvalidDataException>(()=>new CheckSettings("S-1-5-21-1-2-3-5555",@"\\other\task").Validate(device),"health checks stay local");
    DateTime mon = new(2026, 12, 21, 7, 0, 0);
    Check(rule.At(mon.AddSeconds(-1), 0).Reason == "schedule", "before start");
    Check(rule.At(mon, 0).Remaining == 5400 && rule.At(mon, 0).Reason == "available", "start inclusive");
    Check(rule.At(mon.AddHours(12.5), 1).Reason == "schedule", "end exclusive");
    Check(rule.At(mon, 5400).Reason == "limit", "daily budget exact boundary");
    Check(rule.At(mon.AddDays(-1).AddHours(1), 0).Budget == 120, "weekend budget");
    var bonus = rule with { BonusDate = DateOnly.FromDateTime(mon), BonusMinutes = 15 };
    Check(bonus.At(mon, 5400).Remaining == 900, "bonus increases budget");
    Check(bonus.At(mon.AddDays(1), 5400).Reason == "limit", "bonus expires at midnight");
    Check(bonus.At(mon.AddHours(-1), 0).Reason == "schedule", "bonus respects hours");
    Check((bonus with { Paused = true }).At(mon, 0).Reason == "paused", "pause survives extra time");
    Reject<InvalidDataException>(() => (device with { Children = [device.Children[0], device.Children[0]] }).Validate(), "duplicate enrollment");
    Reject<InvalidDataException>(() => (device with { Address = "0.0.0.0" }).Validate(), "no wildcard bind");
    Reject<InvalidDataException>(() => (device with { Address = "100.101.102.103" }).Validate(), "no tailnet console");
    Reject<InvalidDataException>(() => new Plan(10, "20:30", "08:00").Validate(), "overnight range rejected");
    Reject<InvalidDataException>(() => new Plan(1441, "07:00", "08:00").Validate(), "budget capped");
    foreach (var bad in new[] { "*", "*.example.org", "a..test", "127.0.0.1", "https://a.com", "a.com:80", "a.com/y", "a.123", "example.org\nother.org" })
        Reject<InvalidDataException>(() => Guard.Domain(bad), "invalid domain " + bad.Replace("\n", ""));
    Check(Guard.Domain(" WWW.Typing.com. ") == "www.typing.com", "domain normalization");

    var usages = Usage.Empty();
    var meter = new Meter(usages, TimeZoneInfo.Utc);
    var t = new DateTimeOffset(mon,TimeSpan.Zero);
    Check(meter.Sample("a", t, 1) == 0, "no charge at startup");
    Check(meter.Sample("a", t.AddSeconds(5), 1) == 5, "active time");
    Check(meter.Sample("a", t.AddSeconds(10), null) == 5, "idle or locked");
    Check(meter.Sample("a", t.AddSeconds(15), 1) == 5, "unlocked");
    Check(meter.Sample("a", t.AddSeconds(20), 2) == 5, "switched sessions");
    Check(meter.Sample("a", t.AddHours(2), 2) == 5, "sleep gap");
    Check(meter.Sample("b", t.AddHours(2), 1) == 0, "separate child");
    meter.Sample("a", t.AddHours(17).AddSeconds(-3), 1);
    Check(meter.Sample("a", t.AddHours(17).AddSeconds(2), 1) == 2 &&
        usages.Seconds("a", DateOnly.FromDateTime(mon)) == 8, "midnight split");
    meter.Sample("a",t.AddDays(8),null);
    Check(usages.Days["a"].Count == 0, "rolling retention");
    var clock = new TestTime(t);
    var control = new Control(device,files,clock,false);
    control.Apply("mia", new(1,"pause",true));
    Check(files.LoadPolicy(device).Rules["mia"].Paused, "pause survives reload");
    Reject<StalePolicyException>(() => control.Apply("mia", new(1,"pause",false)), "stale edit rejected");
    Reject<InvalidDataException>(() => control.Apply("other", new(2,"bonus",Minutes:30)), "unenrolled child rejected");
    Reject<InvalidDataException>(() => control.Apply("mia", new(2,"addSite",Site:"*")), "invalid edit rejected");
    Check(files.LoadPolicy(device).Revision == 2, "failed edits leave version unchanged");
    int wins = 0;
    Parallel.For(0, 10, _ =>
    {
        try { control.Apply("mia", new(2,"bonus",Minutes:15)); Interlocked.Increment(ref wins); }
        catch (StalePolicyException) { }
    });
    Check(wins == 1 && files.LoadPolicy(device).Rules["mia"].BonusMinutes == 15, "concurrent edits serialize");
    control.Apply("mia", new(3,"addSite",Site:"School.Example"));
    Check(files.LoadPolicy(device).Rules["mia"].Sites.Contains("school.example"), "approve domain");
    control.Apply("mia", new(4,"removeSite",Site:"school.example"));
    Check(!files.LoadPolicy(device).Rules["mia"].Sites.Contains("school.example"), "remove approval");
    var json = JsonSerializer.Serialize(control.Dashboard(),Files.Json);
    Check(!json.Contains("S-1-5-21-") && !json.Contains(device.Address), "dashboard excludes SID and server address");
    var auth = new Pairings(files,clock);
    var code = auth.Issue();
    Check(auth.Redeem("wrong") == null, "incorrect pairing");
    var key = auth.Redeem(code)!;
    Check(key.Length == 64 && auth.Redeem(code) == null, "one-time pairing");
    var phone = new Pairings(files,clock).Find(key)!;
    Check(phone != null && !File.ReadAllText(files.PathOf("control/phones.json")).Contains(key), "restarts and hashed phone records");
    auth.Revoke(phone!.Id);
    Check(auth.Find(key) == null, "device revocation");
    code = auth.Issue();
    clock.Time = t.AddMinutes(10);
    Check(auth.Redeem(code) == null, "pairing timeout");
    key = auth.Redeem(auth.Issue())!;
    clock.Time = t.AddDays(91);
    Check(auth.Find(key) == null, "session expiry");
    control.Apply("mia",new(5,"blockSite",Site:"typing.com"));
    var blocked = files.LoadPolicy(device).Rules["mia"];
    Check(!blocked.Sites.Contains("typing.com") && blocked.BlockedSites!.Contains("typing.com"), "moving a site to blocked removes approval");
    control.Apply("mia",new(6,"addSite",Site:"typing.com"));
    Check(!files.LoadPolicy(device).Rules["mia"].BlockedSites!.Contains("typing.com"), "approval removes prior block");
    control.Apply("mia",new(7,"webMode",Mode:"blocked"));
    Check(files.LoadPolicy(device).Rules["mia"].WebMode == "blocked", "allow except list");
    Reject<InvalidDataException>(() => control.Apply("mia",new(8,"app",App:"explorer",Minutes:0)), "protect shell");
    control.Apply("mia",new(8,"app",App:"Mspaint.EXE",Minutes:10));
    var apps = files.LoadPolicy(device).Rules["mia"];
    Check(!AppState.Calculate(apps,apps.At(mon,0),new() { ["mspaint"]=599 },true).Restricted.Contains("mspaint"), "app under budget");
    Check(AppState.Calculate(apps,apps.At(mon,0),new() { ["mspaint"]=600 },true).Restricted.Contains("mspaint"), "app limit");
    Check(!AppState.Calculate(apps,apps.At(mon,0),new() { ["mspaint"]=601 },false).Restricted.Any(), "preview keeps apps available");
    control.Apply("mia",new(9,"app",App:"mspaint",Minutes:0));
    apps = files.LoadPolicy(device).Rules["mia"];
    Check(AppState.Calculate(apps,apps.At(mon,0),new(),true).Restricted.Contains("mspaint"), "block before first use");
    var today = DateOnly.FromDateTime(mon);
    var samples = new List<Slice>();
    var meter2 = new Meter(Usage.Empty(), TimeZoneInfo.Utc);
    meter2.Sample("x", t.AddSeconds(-3), 2, "winword",samples);
    meter2.Sample("x", t.AddSeconds(2), 2, "msedge",samples);
    Check(samples.Count == 2 && samples[0].Seconds + samples[1].Seconds == 5,"split activity at hour");
    files.History.Save(Usage.Empty(),samples,today);
    var day = files.History.Day("x",today);
    Check(day.Hours[6] == 3 && day.Hours[7] == 2 && day.Apps.Single().App == "winword","SQLite hourly report");
    Check(files.History.Day("y",today).Apps.Length == 0,"history isolation");
    files.History.Save(Usage.Empty(),[],today.AddDays(30));
    files.History.Save(Usage.Empty(),[],today.AddYears(10));
    Check(files.History.Day("x",today).Apps.Single().Seconds == 5,"permanent history after ten years");
    Check(files.History.FirstDay("x",today.AddYears(10)) == today,"archive starts on first active day");
    Check(control.HistoryFor("mia",today).Date == today, "past dates remain selectable");
    Reject<InvalidDataException>(() => control.HistoryFor("mia",today.AddYears(1)),"future dates rejected");
    var inbox=files.History;
    var moment=clock.Time;
    Check(inbox.Submit("mia","time",null,moment)=="Request sent.", "child request");
    Check(inbox.Submit("mia","time",null,moment)!="Request sent.", "deduplicated pending request");
    var timeWish=inbox.Requests("mia").Single();
    Check(inbox.Submit("mia","remind",timeWish.Id,moment.AddMinutes(14))!="Reminder sent.", "reminder cooldown");
    Check(inbox.Submit("noah","remind",timeWish.Id,moment.AddMinutes(16))!="Reminder sent.", "cannot nudge a sibling request");
    Check(inbox.Submit("mia","remind",timeWish.Id,moment.AddMinutes(15))=="Reminder sent.", "nudge after 15 minutes");
    Reject<InvalidDataException>(()=>control.Apply("noah",new(10,"approve", RequestId:timeWish.Id)), "request belongs to correct child");
    control.Apply("mia",new(10,"approve", RequestId:timeWish.Id));
    Check(files.LoadPolicy(device).Rules["mia"].BonusMinutes == 15,"approval grants time");
    Reject<InvalidDataException>(()=>control.Apply("mia",new(11,"approve",RequestId:timeWish.Id)),"one decision per request");
    inbox.RecordAnswers(files.LoadPolicy(device));
    Check(inbox.Requests("mia").Single().Status=="approved", "decision archived in SQLite");
    inbox.Submit("mia","install","Paint",moment);
    var install=inbox.Requests("mia").First(w=>w.Kind=="install");
    control.Apply("mia",new(11,"approve",RequestId:install.Id));
    Check(files.LoadPolicy(device).Rules["mia"].Answers![install.Id].Status=="adult needed","install still requires adult");
    inbox.Submit("mia","site","science.example",moment);
    var web=inbox.Requests("mia").First(w=>w.Kind=="site");
    control.Apply("mia",new(12,"decline",RequestId:web.Id));
    Check(!files.LoadPolicy(device).Rules["mia"].Sites.Contains("science.example"),"decline leaves website blocked");
    Reject<InvalidDataException>(()=>inbox.Submit("mia","install","C:\\setup.exe",moment), "no executable paths in requests");
    control.Apply("mia",new(13,"usb",Minutes:15));
    var usb=files.LoadPolicy(device).Rules["mia"];
    Check(!usb.StorageBlocked(moment) && usb.StorageBlocked(moment.AddMinutes(15)), "temporary storage permission expires");
    Check(files.LoadPolicy(device).Rules["noah"].StorageBlocked(moment),"storage access isolated by child");
    MutationRegressions.Run(dir.FullName,Check);
    Boundaries.Run(dir.FullName,Check);
    InboxChecks.Run(dir.FullName,Check);
    CalendarChecks.Run(dir.FullName,Check);
    FamilyChecks.Run(dir.FullName,Check);
    FamilyBoundaryChecks.Run(dir.FullName,Check);
    ProfileAccessChecks.Run(dir.FullName,Check);
    FamilyTimingChecks.Run(dir.FullName,Check);
    if(!mutant)
    {
        SharedClocks.Run();
        ProfileClocks.Run();
    }
    EdgeChecks.Run(dir.FullName,Check);
    BrowserActivityChecks.Run(dir.FullName,Check);
    BrowserBudgetChecks.Run(dir.FullName,Check);
    RecoveryChecks.Run(Check);
    AccessChecks.Run(Check);
    WorkspaceChecks.Run(Check);
    InventoryChecks.Run(dir.FullName,Check);
    SupportChecks.Run(device,Check);
    ActivationChecks.Run(dir.FullName,Check);
    MidnightChecks.Run(dir.FullName,Check);
    ConversionChecks.Run(dir.FullName,Check);
    await AlertChecks.Run(dir.FullName,Check);
    UpgradeChecks.Run(dir.FullName,Check);
    if(!mutant)RecoveryStorageChecks.Run(dir.FullName,Check);
    await ChromeChecks.Run(dir.FullName,Check);
    ReadOnlyHistory.Run(dir.FullName,Check);
    if (!mutant) await Network.Test(files,device,Check);
    Console.WriteLine($"{checks} checks passed");
}
catch (Exception error) when (mutant)
{
    Console.Error.WriteLine("TEST FAILURE "+error.GetType().Name+" "+error.Message);
    Environment.ExitCode=1;
}
finally { dir.Delete(true); }

sealed class TestTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Time { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Time;
}
