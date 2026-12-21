using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FamilyPC;

public sealed record Child(string Id, string Name, string Sid);
public sealed record Device(string Name, string Host, string Address, string TimeZone, bool Enforce, Child[] Children)
{
    public TimeZoneInfo Zone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
    public DateTime LocalTime(DateTimeOffset instant)=>TimeZoneInfo.ConvertTime(instant,Zone()).DateTime;
    // The web dashboard uses IANA zone IDs. A fixed UTC offset would put
    // older events on the wrong day across daylight-saving transitions.
    internal string? BrowserZone()=>TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZone,out var iana)?
        iana:Zone().HasIanaId?TimeZone:null;

    public void Validate()
    {
        _ = Zone();
        Guard.That(Name.Length is > 0 and <= 50 && !Name.Any(char.IsControl), "Choose a computer name.");
        Guard.That(Host == Address || Host == Guard.Domain(Host), "Use a lowercase DNS name.");
        var parsed = IPAddress.Parse(Address);
        Guard.That(parsed.ToString() == Address, "Use a canonical IPv4 address.");
        var ip = parsed.GetAddressBytes();
        Guard.That(ip.Length == 4 && (ip[0] == 10 || ip[0] == 192 && ip[1] == 168 ||
            ip[0] == 172 && ip[1] is >= 16 and <= 31), "Use a private LAN IPv4 address.");
        Guard.That(Children.Length is > 0 and <= 12 &&
            Children.DistinctBy(c => c.Id).Count() == Children.Length &&
            Children.DistinctBy(c => c.Sid).Count() == Children.Length, "Use one entry per child account.");
        foreach (var c in Children)
        {
            Guard.That(Regex.IsMatch(c.Id, @"\A[a-z][a-z0-9-]{0,23}\z") &&
                Regex.IsMatch(c.Sid, @"\AS-1-5-21-(?:[0-9]{1,10}-){3}[0-9]{1,10}\z") &&
                !string.IsNullOrWhiteSpace(c.Name) && c.Name.Length <= 28 && !c.Name.Any(char.IsControl),
                "Check each account ID, display name and Windows SID.");
        }
    }
}

public sealed record Plan(int Minutes, string Start, string End)
{
    private static TimeOnly ToTime(string time) => TimeOnly.ParseExact(time, "HH:mm", CultureInfo.InvariantCulture);

    public void Validate()
    {
        Guard.That(Minutes is >= 0 and <= 1440 && ToTime(Start) < ToTime(End),
            "Choose 0–1,440 minutes and an end time later than the start.");
    }
}

public sealed partial record Rule(Plan School, Plan Weekend, string[] Sites, bool Paused = false,
    DateOnly? BonusDate = null, int BonusMinutes = 0, string WebMode = "approved",
    string[]? BlockedSites = null, Dictionary<string,int>? Apps = null,
    bool BlockStorage = true, DateTimeOffset? AllowStorageUntil = null, Dictionary<string,Outcome>? Answers = null,
    string ShareMode = "signin", ChildOptions? Options = null,
    CalendarRules? Schedule = null, string[]? InternetApps = null, Dictionary<string,int>? SiteLimits = null,
    Grant[]? Grants = null)
{
    [JsonIgnore] public ChildOptions Controls => Options ?? ChildOptions.Defaults;
    public void Validate()
    {
        Controls.Validate();
        ValidateControls();
        Guard.That(Answers == null || Answers.Count <= 32 && Answers.All(kv =>
            Guid.TryParseExact(kv.Key,"N",out _) && kv.Value.Status is "approved" or "declined" or "adult needed"),
            "Invalid request status.");
        Guard.That(WebMode is "approved" or "blocked", "Unknown browser mode.");
        Guard.That(ShareMode is "signin" or "ask" or "off","Unknown screen sharing option.");
        var blocked = BlockedSites ?? [];
        Guard.That(blocked.Length <= 200 && blocked.All(v => v != null && v == Guard.Domain(v)) &&
            blocked.Distinct().Count() == blocked.Length && !blocked.Intersect(Sites).Any(), "Check blocked domains.");
        Guard.That(Apps is null || Apps.Count <= 100 && Apps.All(k => Guard.App(k.Key) == k.Key &&
            k.Value is >= 0 and <= 1440 && !Guard.ProtectedApps.Contains(k.Key)), "Check application limits.");
        School.Validate();
        Weekend.Validate();
        Guard.That(BonusMinutes is >= 0 and <= 1440 && Sites.Length <= 200 &&
            Sites.Distinct().Count() == Sites.Length && Sites.All(site => site != null && Guard.Domain(site) == site),
            "Use up to 200 distinct domain names.");
    }

    public bool StorageBlocked(DateTimeOffset now) => BlockStorage && !(AllowStorageUntil > now);

}

public sealed record Decision(string Reason, int Remaining, int Budget, int Bonus, Plan Plan, TimeWindow[]? Windows = null);
public sealed record Policy(int Revision, Dictionary<string, Rule> Rules, ComputerOptions? Computer = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] FamilyPlan? Family=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] FamilyLive? Live=null)
{
    [JsonIgnore] public FamilyPlan Plan=>Family??FamilyPlan.Empty;
    [JsonIgnore] public FamilyLive Runtime=>Live??FamilyLive.Empty;
    public Resolved Resolve(string id,DateTimeOffset now,TimeZoneInfo zone)=>
        Plan.For(id).Resolve(Rules[id],now,zone,Live?.Manual.GetValueOrDefault(id));
    [JsonIgnore] public ComputerOptions Checks => Computer ?? ComputerOptions.Defaults;
    public void Validate(Device device)
    {
        Guard.That(Revision >= 1 && Rules.Count == device.Children.Length &&
            device.Children.All(c => Rules.ContainsKey(c.Id)), "Policy must match the enrolled accounts.");
        foreach (var rule in Rules.Values) rule.Validate();
        Family?.Validate(this);
        Live?.Validate(this);
    }
}

public sealed record Reading(string State, string Web, string? Warning = null, string? App = null, bool Companion = false,
    string Storage = "pending", bool ShareReady = false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] Coverage? Coverage=null);
public sealed record Usage(DateTimeOffset Updated, int Revision, Dictionary<string, Reading> Now,
    Dictionary<string, Dictionary<DateOnly, int>> Days, Dictionary<string,string>? Health = null)
{
    public static Usage Empty() => new(DateTimeOffset.MinValue, 0, new(), new());
    public int Seconds(string id, DateOnly date) => Days.GetValueOrDefault(id)?.GetValueOrDefault(date) ?? 0;
}

public static class Guard
{
    public static void That(bool ok, string error)
    {
        if (!ok) throw new InvalidDataException(error);
    }

    public static readonly string[] ProtectedApps =
        ["explorer", "familycompanion", "familypc", "shellexperiencehost", "searchhost", "startmenuexperiencehost", "taskmgr", "lockapp", "logonui"];
    public static string App(string input)
    {
        var value = input.Trim().ToLowerInvariant();
        if (value.EndsWith(".exe",StringComparison.Ordinal)) value = value[..^4];
        That(Regex.IsMatch(value, @"\A[a-z0-9_-][a-z0-9_. -]{0,70}\z") &&
            !value.EndsWith(".exe",StringComparison.Ordinal) &&
            !value.EndsWith('.') && !value.EndsWith(' '), "Use a Windows application name like msedge.");
        return value;
    }

    public static string Domain(string input)
    {
        string value = input.Trim().TrimEnd('.').ToLowerInvariant();
        That(value.Length is >= 4 and <= 253 && value.Contains('.') &&
            value.Split('.').All(label => Regex.IsMatch(label, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z")) &&
            value.Split('.')[^1].Any(char.IsAsciiLetter) && !IPAddress.TryParse(value, out _),
            "Enter a domain like typing.com, without a path, port or wildcard.");
        return value;
    }
}

public sealed class Files(string root)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };
    public string PathOf(string file) => Path.Combine(root, file);
    public bool Activating => File.Exists(PathOf("activation.json"));
    public void CheckReady() => Guard.That(!Activating,"Family PC is updating. Check the latest settings and try again.");
    public string PolicyFile => PathOf("control/policy.json");
    public History History { get; } = new(Path.Combine(root, "reports", "family.db"));
    public Device LoadDevice()
    {
        var device = Read<Device>(PathOf("device.json"));
        device.Validate();
        return device;
    }
    public Policy LoadPolicy(Device device)
    {
        var policy = Read<Policy>(PolicyFile);
        policy.Validate(device);
        return policy;
    }
    public Usage LoadUsage() => History.Snapshot();

    // A muted period can span worker restarts or both switches can happen
    // inside one polling interval. Record the exact event boundary before
    // re-enabling delivery. This is live state and never part of an export.
    private string NotificationStart=>PathOf("control/notification-start.json");
    public long NotificationFloor()=>File.Exists(NotificationStart)?Read<long>(NotificationStart):0;
    public void ResetNotifications()=>Write(NotificationStart,History.NewestEvent());
    public void SavePolicy(Policy previous,Policy next)
    {
        if(!previous.Checks.Notifications && next.Checks.Notifications)ResetNotifications();
        Write(PolicyFile,next);
    }

    private const int MaxStoreBytes = 1024 * 1024;
    public static T Read<T>(string path, JsonSerializerOptions? format = null)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        Guard.That(input.Length <= MaxStoreBytes, "Store too large.");
        return JsonSerializer.Deserialize<T>(input, format ?? Json) ?? throw new InvalidDataException("Empty store.");
    }

    public static void Write<T>(string path, T value, bool overwrite = true)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(writer, value, Json);
                Guard.That(writer.Length <= MaxStoreBytes, "Store too large.");
                writer.Flush(true);
            }
            File.Move(tmp, path, overwrite);
        }
        finally { File.Delete(tmp); }
    }
}
