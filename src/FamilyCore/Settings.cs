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
public sealed record ProfileSettings(Plan School, Plan Weekend, string[] Sites, string WebMode = "approved",
    string[]? BlockedSites = null, Dictionary<string,int>? Apps = null, bool BlockStorage = true,
    string ShareMode = "signin", ChildOptions? Options = null)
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
