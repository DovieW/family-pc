using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace FamilyPC;

// Values omitted from an older policy keep the behavior of that release.
// Zero idle minutes disables automatic locking. Account pauses stay independent.
public sealed record ChildOptions(
    bool Activity = true, bool DailyLimit = true, bool Hours = true, bool FiveMinuteWarning = true,
    int IdleLockMinutes = 0, bool Websites = true, bool BlockIncognito = true, bool AppLimits = true,
    bool Requests = true, bool Reminders = true, bool ChromeRequests = true,
    bool AskTime = true, bool AskSite = true, bool AskApp = true, bool AskInstall = true, bool AskUsb = true,
    bool Weekdays = true, bool Exceptions = true, bool AutoRequest = true, bool AskInternet = true,
    bool WebHistory = false, bool FullHistory = false, bool SiteLimits = true, bool ProgramControl = false,
    bool InternetControl = false, bool RequireChrome = false, bool RecoverCompanion = true, bool RequireCompanion = true,
    int SavedIdleMinutes = 10, int InactiveMinutes = 3, int WarningMinutes = 5, string Accounting = "playback", bool BlockGuest = false)
{
    public static readonly ChildOptions Defaults = new();

    public void Validate()
    {
        Guard.That(IdleLockMinutes is >=0 and <=240 && SavedIdleMinutes is >=1 and <=240,
            "Use 1 to 240 minutes for idle lock or 0 to turn it off.");
        Guard.That(InactiveMinutes is >=1 and <=60 && WarningMinutes is >=1 and <=60 &&
            Accounting is "playback" or "input" or "unlocked", "Choose a time-counting mode and intervals from 1 to 60 minutes.");
    }

    public bool LocksAfter(long idleTicks) => IdleLockMinutes > 0 &&
        idleTicks >= TimeSpan.FromMinutes(IdleLockMinutes).Ticks;

    public bool CanAsk(string kind) => Requests && kind switch
    {
        "time" => AskTime && Activity && DailyLimit,
        "site" => AskSite && Websites,
        "app" => AskApp && Activity && AppLimits,
        "internet" => AskInternet && InternetControl,
        "install" => AskInstall,
        "usb" => AskUsb,
        "remind" => Reminders,
        _ => false
    };
}

public sealed record ComputerOptions(bool HardwareStatus = false, bool Power = true, bool OpenSsh = true,
    bool Tailscale = true, bool Codex = true, bool AdminStartup = true, bool ApplicationControl = true,
    bool AutomaticUpdates = true, bool Backups = true, bool RenewCertificate = true,
    bool Notifications = true, bool Inventory = true)
{
    public static readonly ComputerOptions Defaults = new();
}

// A repository file contains stable rules and opaque child IDs only. Pauses,
// replies, temporary USB access, bonus time and identity records stay local.
public sealed record ProfileSettings(Plan School, Plan Weekend, string[] Sites, string WebMode,
    string[] BlockedSites, Dictionary<string,int> Apps, bool BlockStorage,
    string ShareMode, ChildOptions Options, CalendarRules? Schedule = null,
    string[]? InternetApps = null, Dictionary<string,int>? SiteLimits = null)
{
    public static ProfileSettings From(Rule rule) => new(rule.School, rule.Weekend, rule.Sites, rule.WebMode,
        rule.BlockedSites ?? [], rule.Apps ?? [], rule.BlockStorage, rule.ShareMode, rule.Controls, rule.Calendar, rule.Network, rule.DomainLimits);

    public Rule Apply(Rule current) => current with
    {
        School = School, Weekend = Weekend, Sites = Sites, WebMode = WebMode, BlockedSites = BlockedSites,
        Apps = Apps, BlockStorage = BlockStorage, ShareMode = ShareMode, Options = Options,
        Schedule = Schedule, InternetApps = InternetApps, SiteLimits = SiteLimits,
        AllowStorageUntil = BlockStorage && current.BlockStorage ? current.AllowStorageUntil : null
    };
}

public sealed record FamilySettings(int Schema, ComputerOptions Computer, Dictionary<string,ProfileSettings> Profiles, FamilyPlan? Family=null)
{
    // Repository imports and dashboard changes replace a whole set of switches.
    // An incomplete edit must never silently turn disabled controls back on.
    // Existing device policies can still omit newly introduced settings.
    public static void RequireCompleteOptions(JsonSerializerOptions json,bool legacy=false)
    {
        json.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        json.AllowDuplicateProperties = false;
        json.PropertyNameCaseInsensitive = false;
        json.NumberHandling = JsonNumberHandling.Strict;
        json.RespectNullableAnnotations = true;
        json.RespectRequiredConstructorParameters = true;
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type == typeof(ChildOptions) || info.Type == typeof(ComputerOptions) || info.Type == typeof(Features))
            {
                foreach (var field in info.Properties.ToArray())
                {
                    field.IsRequired = !legacy || !NewFields.Contains(field.Name);
                }
            }
            if (info.Type == typeof(FamilyPlan) || info.Type == typeof(SharedPool) || info.Type == typeof(Category))
                foreach (var field in info.Properties)
                    field.IsRequired = true;
            if (info.Type == typeof(ProfileSettings))
                foreach (var field in info.Properties.ToArray())
                    if (field.Name is "schedule" or "internetApps" or "siteLimits")
                    {
                        field.IsRequired = !legacy;
                    }
        });
        json.TypeInfoResolver = resolver;
    }

    private static readonly HashSet<string> NewFields = [
        "blockGuest","weekdays","exceptions","autoRequest","askInternet","webHistory","fullHistory","siteLimits",
        "programControl","internetControl","requireChrome","recoverCompanion","requireCompanion",
        "savedIdleMinutes","inactiveMinutes","warningMinutes","accounting",
        "backups","renewCertificate","notifications","inventory"
    ];

    public static FamilySettings Read(string path)
    {
        var raw=Files.Read<JsonElement>(path);
        Guard.That(raw.ValueKind==JsonValueKind.Object && raw.TryGetProperty("schema",out _),"Missing settings version.");
        var format = new JsonSerializerOptions(Files.Json);
        var legacy=raw.GetProperty("schema").ValueKind==JsonValueKind.Number &&
            raw.GetProperty("schema").TryGetInt32(out var version) && version==1;
        RequireCompleteOptions(format,legacy);
        var parsed=raw.Deserialize<FamilySettings>(format) ?? throw new InvalidDataException("Empty settings.");
        Guard.That(parsed.Schema==3 ? parsed.Family!=null : parsed.Schema is 1 or 2 && parsed.Family==null,
            "Use schema 3 for family settings.");
        if(legacy)
        {
            const string wrong="Use schema 3 for new settings.";
            Guard.That(!raw.GetProperty("computer").EnumerateObject().Any(p=>NewFields.Contains(p.Name)),wrong);
            foreach(var profile in raw.GetProperty("profiles").EnumerateObject())
                Guard.That(profile.Value.ValueKind==JsonValueKind.Object &&
                    !profile.Value.EnumerateObject().Any(p=>p.Name is "schedule" or "internetApps" or "siteLimits") &&
                    !profile.Value.GetProperty("options").EnumerateObject().Any(p=>NewFields.Contains(p.Name)),wrong);
        }
        return parsed;
    }

    private static T KeepNew<T>(T before,T imported)
    {
        var old=JsonSerializer.SerializeToNode(before,Files.Json)!.AsObject();
        var updated=JsonSerializer.SerializeToNode(imported,Files.Json)!.AsObject();
        foreach (var key in NewFields)
            if (old.ContainsKey(key)) updated[key]=old[key]?.DeepClone();
        return updated.Deserialize<T>(Files.Json)!;
    }

    public static FamilySettings From(Policy policy) => new(3, policy.Checks,
        policy.Rules.ToDictionary(kv => kv.Key, kv => ProfileSettings.From(kv.Value)),policy.Plan);

    public Policy Merge(Policy current, Device device)
    {
        Guard.That(Schema is 1 or 2 or 3 && (Schema!=3 || Family!=null) && Profiles.Count == current.Rules.Count &&
            current.Rules.Keys.All(k => Profiles.TryGetValue(k, out var profile) && profile != null),
            "Check the settings version and all enrolled profile IDs.");
        Rule Map(string id,Rule original)
        {
            var profile=Profiles[id];
            if (Schema==1)
                profile=profile with {Options=KeepNew(original.Controls,profile.Options),Schedule=original.Calendar,
                    InternetApps=original.Network,SiteLimits=original.DomainLimits};
            Guard.That(profile.Schedule!=null && profile.InternetApps!=null && profile.SiteLimits!=null,
                "Supply the complete schedule, internet apps and website limits.");
            return profile.Apply(original);
        }
        var updated = new Policy(checked(current.Revision + 1),
            current.Rules.ToDictionary(kv => kv.Key, kv => Map(kv.Key,kv.Value)),
            Schema==1?KeepNew(current.Checks,Computer):Computer,Schema==3?Family:current.Family,current.Live);
        updated.Validate(device);
        return updated;
    }
}

// Shared labels and dependencies keep the desktop and web editors in sync.
// Every data key is checked against the serialized options in the rule tests.
public sealed record SwitchInfo(string Key, string Title, string Hint, string? Requires = null, string? AlsoRequires = null);
public sealed record OptionGroup(string Title, SwitchInfo[] Items);
public static class OptionsCatalog
{
    public static readonly OptionGroup[] Child =
    [
        new("Time and activity", [
            new("activity","Record activity","Count active time and app names. Previous history stays on the PC."),
            new("dailyLimit","Daily allowance","Stop computer time when the daily allowance runs out.","activity"),
            new("hours","Scheduled hours","Apply the weekday and weekend start and end times."),
            new("fiveMinuteWarning","Time warning","Warn before time runs out. Set the lead time below.","dailyLimit"),
            new("weekdays","Weekly schedule","Use custom days instead of the usual weekday and weekend defaults."),
            new("exceptions","Special dates","Apply saved holiday hours and allowances."),
            new("recoverCompanion","Recover child dashboard","Restart the visible app after a lost connection."),
            new("requireCompanion","Protect app limits","Return to sign-in after two minutes without app reporting.","activity")
        ]),
        new("Apps and browsing", [
            new("websites","Filter websites","Apply saved site rules in Chrome and Edge."),
            new("blockGuest","Block Chrome Guest","Prevent guest profiles on this child account."),
            new("blockIncognito","Block Chrome Incognito","Prevent private windows in managed Chrome profiles."),
            new("appLimits","App limits","Apply daily program limits while recording activity.","activity"),
            new("programControl","Windows launch rules","Use the reviewed child AppLocker baseline when provisioned."),
            new("internetControl","Approved internet apps","Only listed programs can go online after network setup."),
            new("requireChrome","Require Chrome reporting","Pause Chrome internet after two minutes without a report.","websites","internetControl"),
            new("webHistory","Website history","Record active websites and time. My time shows when this is on.","activity"),
            new("fullHistory","URLs and page titles","Save detailed visits locally, with sensitive URL fields filtered.","webHistory"),
            new("siteLimits","Website time limits","Count usage by domain and apply saved limits.","webHistory","websites")
        ]),
        new("Requests", [
            new("requests","Allow requests","Children can ask for help. Existing replies stay available."),
            new("reminders","Remind a parent","Allow a reminder every 15 minutes.","requests"),
            new("chromeRequests","Chrome popup","Let this child ask for a site or time from Chrome.","requests")
        ]),
        new("What this child can ask for", [
            new("askTime","Extra time","15 more minutes when the daily allowance is on.","requests","dailyLimit"),
            new("autoRequest","Ask at cutoff","Send one request when the active child runs out of time.","askTime"),
            new("askInternet","Internet for an app","Ask to connect an approved program.","requests","internetControl"),
            new("askSite","Website access","Ask for a site when filtering is on.","requests","websites"),
            new("askApp","App access","Ask to lift an app limit when limits are on.","requests","appLimits"),
            new("askInstall","Install a program","An adult still chooses and runs the installer.","requests"),
            new("askUsb","Use a USB drive","Ask for 15 minutes of removable storage access.","requests")
        ])
    ];
    public static readonly OptionGroup[] Computer =
    [
        new("Updates", [
            new("automaticUpdates","Automatic updates","Use the signed feed and quiet window if configured. Recovery stays on."),
            new("backups","Local backups","Make verified, encrypted recovery snapshots on this computer."),
            new("renewCertificate","Renew local certificate","Renew the dashboard certificate under the installed local authority."),
            new("notifications","Phone alerts","Allow subscribed parents to receive request and health alerts."),
            new("inventory","Program inventory","List installed and recently observed programs for parents.")
        ]),
        new("PC health checks", [
            new("hardwareStatus","Camera and sensor status","Count connected devices. No camera access or facial recognition."),
            new("power","Sleep and power","Check sleep and hibernation on AC power."),
            new("adminStartup","Administrator startup","Check the configured task and sign-in status.")
        ]),
        new("Windows protection", [
            new("applicationControl","Windows application control","Check AppLocker and Application Identity.")
        ]),
        new("Remote administration", [
            new("openSsh","SSH","Check the service and local port 22."),
            new("tailscale","Tailscale","Check whether the service is running."),
            new("codex","Codex CLI","Check the process owner and startup task when configured.")
        ])
    ];
}
