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
    bool AskTime = true, bool AskSite = true, bool AskApp = true, bool AskInstall = true, bool AskUsb = true)
{
    public static readonly ChildOptions Defaults = new();

    public void Validate() => Guard.That(IdleLockMinutes is >= 0 and <= 240,
        "Use 1 to 240 minutes for idle lock or 0 to turn it off.");

    public bool LocksAfter(long idleTicks) => IdleLockMinutes > 0 &&
        idleTicks >= TimeSpan.FromMinutes(IdleLockMinutes).Ticks;

    public bool CanAsk(string kind) => Requests && kind switch
    {
        "time" => AskTime && Activity && DailyLimit,
        "site" => AskSite && Websites,
        "app" => AskApp && Activity && AppLimits,
        "install" => AskInstall,
        "usb" => AskUsb,
        "remind" => Reminders,
        _ => false
    };
}

public sealed record ComputerOptions(bool HardwareStatus = false, bool Power = true, bool OpenSsh = true,
    bool Tailscale = true, bool Codex = true, bool AdminStartup = true, bool ApplicationControl = true,
    bool AutomaticUpdates = true)
{
    public static readonly ComputerOptions Defaults = new();
}

// A repository file contains stable rules and opaque child IDs only. Pauses,
// replies, temporary USB access, bonus time and identity records stay local.
public sealed record ProfileSettings(Plan School, Plan Weekend, string[] Sites, string WebMode,
    string[] BlockedSites, Dictionary<string,int> Apps, bool BlockStorage,
    string ShareMode, ChildOptions Options)
{
    public static ProfileSettings From(Rule rule) => new(rule.School, rule.Weekend, rule.Sites, rule.WebMode,
        rule.BlockedSites ?? [], rule.Apps ?? [], rule.BlockStorage, rule.ShareMode, rule.Controls);

    public Rule Apply(Rule current) => current with
    {
        School = School, Weekend = Weekend, Sites = Sites, WebMode = WebMode, BlockedSites = BlockedSites,
        Apps = Apps, BlockStorage = BlockStorage, ShareMode = ShareMode, Options = Options,
        AllowStorageUntil = BlockStorage && current.BlockStorage ? current.AllowStorageUntil : null
    };
}

public sealed record FamilySettings(int Schema, ComputerOptions Computer, Dictionary<string,ProfileSettings> Profiles)
{
    // Repository imports and dashboard changes replace a whole set of switches.
    // An incomplete edit must never silently turn disabled controls back on.
    // Existing device policies can still omit newly introduced settings.
    public static void RequireCompleteOptions(JsonSerializerOptions json)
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
            if (info.Type == typeof(ChildOptions) || info.Type == typeof(ComputerOptions))
                foreach (var field in info.Properties) field.IsRequired = true;
        });
        json.TypeInfoResolver = resolver;
    }

    public static FamilySettings Read(string path)
    {
        var format = new JsonSerializerOptions(Files.Json);
        RequireCompleteOptions(format);
        return Files.Read<FamilySettings>(path, format);
    }

    public static FamilySettings From(Policy policy) => new(1, policy.Checks,
        policy.Rules.ToDictionary(kv => kv.Key, kv => ProfileSettings.From(kv.Value)));

    public Policy Merge(Policy current, Device device)
    {
        Guard.That(Schema == 1 && Profiles.Count == current.Rules.Count &&
            current.Rules.Keys.All(k => Profiles.TryGetValue(k, out var profile) && profile != null),
            "Check the settings version and all enrolled profile IDs.");
        var updated = new Policy(checked(current.Revision + 1),
            current.Rules.ToDictionary(kv => kv.Key, kv => Profiles[kv.Key].Apply(kv.Value)), Computer);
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
            new("fiveMinuteWarning","Five-minute reminder","Warn the child before time runs out.","dailyLimit")
        ]),
        new("Apps and browsing", [
            new("websites","Filter websites","Apply saved site rules in Chrome and Edge."),
            new("blockIncognito","Block Chrome Incognito","Prevent private windows in managed Chrome profiles."),
            new("appLimits","App limits","Minimize blocked apps and apps that run out of time.","activity")
        ]),
        new("Requests", [
            new("requests","Allow requests","Children can ask for help. Existing replies stay available."),
            new("reminders","Remind a parent","Allow a reminder every 15 minutes.","requests"),
            new("chromeRequests","Chrome popup","Let this child ask for a site or time from Chrome.","requests")
        ]),
        new("What this child can ask for", [
            new("askTime","Extra time","15 more minutes when the daily allowance is on.","requests","dailyLimit"),
            new("askSite","Website access","Ask for a site when filtering is on.","requests","websites"),
            new("askApp","App access","Ask to lift an app limit when limits are on.","requests","appLimits"),
            new("askInstall","Install a program","An adult still chooses and runs the installer.","requests"),
            new("askUsb","Use a USB drive","Ask for 15 minutes of removable storage access.","requests")
        ])
    ];
    public static readonly OptionGroup[] Computer =
    [
        new("Updates", [
            new("automaticUpdates","Automatic updates","Use the signed feed and quiet window if configured. Recovery stays on.")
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
