using System.Security.Cryptography;
using System.Text;

namespace FamilyPC;

public record Pairing(string Hash, DateTimeOffset Expires);
public record Phone(string Id, string Hash, DateTimeOffset Paired, DateTimeOffset Expires);
public record PairRequest(string Code);
public record Change(int Revision, string Action, bool? Paused = null, int? Minutes = null,
    Plan? School = null, Plan? Weekend = null, string? Site = null, string? App = null, string? Mode = null, string? RequestId = null,
    ChildOptions? Options = null, ComputerOptions? Computer = null,
    string? Key = null, DayPlan? Day = null, string? Duration = null, string? Note = null);
public sealed class StalePolicyException : Exception;

public sealed class Pairings(Files files, TimeProvider clock)
{
    private readonly object gate = new();
    private string Ticket => files.PathOf("control/pair.json");
    private string Sessions => files.PathOf("control/phones.json");
    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public string Issue()
    {
        var code = string.Concat(Enumerable.Range(0, 3).Select(_ => RandomNumberGenerator.GetInt32(10000).ToString("D4")));
        Files.Write(Ticket, new Pairing(Hash(code), clock.GetUtcNow().AddMinutes(10)));
        return code;
    }

    private List<Phone> Devices() => File.Exists(Sessions) ?
        Files.Read<List<Phone>>(Sessions).Where(p => p.Expires > clock.GetUtcNow()).ToList() : [];

    public string? Redeem(string code)
    {
        lock (gate)
        {
            if (!File.Exists(Ticket) || code.Length != 12) return null;
            var ticket = Files.Read<Pairing>(Ticket);
            if (ticket.Expires <= clock.GetUtcNow() || Hash(code) != ticket.Hash) return null;
            File.Delete(Ticket);
            var phones = Devices();
            var now = clock.GetUtcNow();
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            phones.Add(new(Guid.NewGuid().ToString("N"), Hash(key), now, now.AddDays(90)));
            Files.Write(Sessions, phones.TakeLast(8).ToList());
            return key;
        }
    }

    public Phone? Find(string? key)
    {
        if (key?.Length != 64) return null;
        lock (gate) return Devices().FirstOrDefault(p => p.Hash == Hash(key));
    }
    public Phone[] Active(){lock(gate)return Devices().ToArray();}
    public object List(string current)
    {
        lock (gate) return Devices().Select(p => new { p.Id, p.Paired, p.Expires, current = p.Id == current }).ToArray();
    }
    public void Revoke(string id)
    {
        lock (gate) Files.Write(Sessions, Devices().Where(p => p.Id != id).ToArray());
    }
}

public sealed class Control(Device device, Files files, TimeProvider clock, bool demo)
{
    private readonly object gate = new();
    private readonly TimeZoneInfo zone = device.Zone();
    private readonly string? displayZone=device.BrowserZone();

    public void Apply(string id, Change change)
    {
        lock (gate)
        {
            using var writer = new FileStream(files.PathOf("control/revision.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            files.CheckReady();
            var policy = files.LoadPolicy(device);
            if (policy.Revision != change.Revision) throw new StalePolicyException();
            if (!policy.Rules.TryGetValue(id, out var rule)) throw new InvalidDataException("Unknown profile.");
            var now=clock.GetUtcNow();
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            if (rule.Grants!=null) rule=rule with { Grants=rule.Active(now) };
            var invalid = new InvalidDataException("Check this change and try again.");
            bool answering = change.Action is "approve" or "decline";
            if (answering)
            {
                var request = files.History.Requests(id, rule.Answers)
                    .FirstOrDefault(r => r.Id == change.RequestId && r.Status == "pending") ?? throw invalid;
                Guard.That(!request.IsPastDay(now,zone),"That time request expired at midnight. Check the latest requests.");
                var accept = change.Action == "approve";
                var note=change.Note?.Trim();
                Guard.That(note==null || note.Length<=200 && !note.Any(char.IsControl),"Use a short reply up to 200 characters.");
                var answers = (rule.Answers ?? []).OrderByDescending(kv => kv.Value.At).Take(31).ToDictionary();
                answers[request.Id] = new(accept ? request.Kind == "install" ? "adult needed" : "approved" : "declined", now, note);
                rule = rule with { Answers = answers };
                change = accept ? request.Approval(change.Revision,change.Duration,change.Minutes) : new(change.Revision,"manual");
            }
            var blocked = rule.BlockedSites ?? [];
            var apps = new Dictionary<string,int>(rule.Apps ?? []);
            if (change.Action == "app")
            {
                string key = Guard.App(change.App ?? "");
                rule=rule.Without("app",key);
                if (change.Minutes is int minutes) apps[key] = minutes;
                else apps.Remove(key);
            }
            if(change.Action is "addSite" or "blockSite" or "removeSite" or "unblockSite" or "siteLimit")
                rule=rule.Without("site",Guard.Domain(change.Site ?? ""));
            Rule Permission()
            {
                string kind=change.Mode ?? "";
                string target=Grant.Normalize(kind,change.Key ?? "");
                if(change.Action=="revoke")return rule.Without(kind,target);
                if (kind is "chromeRecovery" or "companionRecovery")
                    Guard.That(change.Duration is null or "minutes" && (change.Minutes??30)<=60,"Use a recovery override of up to one hour.");
                return rule.Permit(kind,target,Grant.Expiration(now,zone,change.Duration,change.Minutes),now);
            }
            Rule TemporaryStorage()
            {
                var until=Grant.Expiration(now,zone,change.Duration,change.Minutes);
                // A shorter approval cannot retract an existing grant. The parent
                // can explicitly block storage to clear it immediately.
                if(rule.AllowStorageUntil>=until)return rule;
                return !rule.BlockStorage ? rule : rule with { AllowStorageUntil=until };
            }
            Rule Internet()
            {
                string name=Guard.App(change.App??"");
                var allowed=rule.Network.ToHashSet();
                if(change.Paused??throw invalid) allowed.Remove(name);else allowed.Add(name);
                return rule.Without("internet",name) with {InternetApps=[..allowed.Order(StringComparer.Ordinal)]};
            }
            Rule Limit()
            {
                var limits=new Dictionary<string,int>(rule.DomainLimits);
                string domain=Guard.Domain(change.Site??"");
                if(change.Minutes is int n) limits[domain]=n;else limits.Remove(domain);
                return rule with {SiteLimits=limits};
            }
            Rule Options()
            {
                var options=change.Options??throw invalid;
                if(rule.Controls.IdleLockMinutes>0 && options.IdleLockMinutes==0)
                    options=options with {SavedIdleMinutes=rule.Controls.IdleLockMinutes};
                return rule with {Options=options};
            }
            policy.Rules[id] = change.Action switch
            {
                "options" => Options(),
                "calendar" => rule with {Schedule=rule.Calendar.Edit(change.Key??"",change.Day)},
                "grant" or "revoke" => Permission(),
                "internet" => Internet(),
                "siteLimit" => Limit(),
                "computer" when change.Computer != null => rule,
                "pause" => rule with { Paused = change.Paused ?? throw invalid },
                "bonus" when change.Minutes is 15 or 30 or 60 => rule with
                {
                    BonusDate = date,
                    BonusMinutes = Math.Min(1440, (rule.BonusDate == date ? rule.BonusMinutes : 0) + change.Minutes.Value)
                },
                "resetBonus" => rule with { BonusDate = null, BonusMinutes = 0 },
                "schedule" => rule with { School = change.School ?? throw invalid, Weekend = change.Weekend ?? throw invalid },
                "app" => rule with { Apps = apps },
                "manual" when answering => rule,
                "usb" when change.Minutes.HasValue || change.Duration=="today" => TemporaryStorage(),
                "usb" when change.Paused.HasValue => rule with { BlockStorage=change.Paused.Value, AllowStorageUntil=null },
                "webMode" => rule with { WebMode = change.Mode ?? throw invalid },
                "shareMode" => rule with { ShareMode = change.Mode ?? throw invalid },
                "addSite" => rule with
                {
                    Sites = [.. rule.Sites.Append(Guard.Domain(change.Site ?? "")).Distinct().Order()],
                    BlockedSites = blocked.Where(s => s != Guard.Domain(change.Site ?? "")).ToArray()
                },
                "blockSite" => rule with
                {
                    BlockedSites = [.. blocked.Append(Guard.Domain(change.Site ?? "")).Distinct().Order()],
                    Sites = rule.Sites.Where(s => s != Guard.Domain(change.Site ?? "")).ToArray()
                },
                "unblockSite" => rule with { BlockedSites = blocked.Where(s => s != Guard.Domain(change.Site ?? "")).ToArray() },
                "removeSite" => rule with { Sites = rule.Sites.Where(s => s != Guard.Domain(change.Site ?? "")).ToArray() },
                _ => throw invalid
            };
            var next = policy with { Revision = checked(policy.Revision + 1),
                Computer = change.Action == "computer" ? change.Computer : policy.Computer };
            next.Validate(device);
            files.SavePolicy(policy,next);
        }
    }

    public void Import(FamilySettings settings, int expectedRevision)
    {
        lock (gate)
        {
            using var writer = new FileStream(files.PathOf("control/revision.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            files.CheckReady();
            var policy = files.LoadPolicy(device);
            if (policy.Revision != expectedRevision) throw new StalePolicyException();
            files.SavePolicy(policy,settings.Merge(policy,device));
        }
    }

    public HistoryDay HistoryFor(string id, DateOnly date)
    {
        Guard.That(device.Children.Any(c => c.Id == id), "Unknown child.");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).Date);
        Guard.That(date <= today, "Choose today or an earlier date.");
        return files.History.Day(id, date);
    }

    public object Dashboard()
    {
        lock (gate)
        {
            var policy = files.LoadPolicy(device);
            var usage = files.LoadUsage();
            var now = clock.GetUtcNow();
            var local = TimeZoneInfo.ConvertTime(now, zone);
            var today = DateOnly.FromDateTime(local.DateTime);
            var fresh = demo || (now - usage.Updated).TotalSeconds is >= -5 and <= 35;
            var applied = demo || (fresh && policy.Revision == usage.Revision);
            return new
            {
                device.Name, device.TimeZone, displayZone, device.Enforce, demo, local, health = fresh ? usage.Health : null,
                policy.Revision, computer = policy.Checks, fresh, applied,
                updated = demo ? now : usage.Updated == DateTimeOffset.MinValue ? (DateTimeOffset?)null : usage.Updated,
                children = device.Children.Select(c =>
                {
                    var rule = policy.Rules[c.Id];
                    var used = usage.Seconds(c.Id, today);
                    var decision = rule.At(local.DateTime, used, now);
                    var reading = fresh ? usage.Now.GetValueOrDefault(c.Id) : null;
                    if (demo && decision.Reason != "available") reading = new Reading("locked", "preview");
                    if(reading!=null)reading=reading with
                    {
                        App=rule.Controls.Activity?reading.App:null,
                        Coverage=applied?reading.Coverage?.Visible(rule.Controls):null,
                        Warning=applied?reading.Warning:null
                    };
                    return new
                    {
                        issues=reading?.Issues(), session=reading?.SessionStatus(),
                        c.Id, c.Name, rule.School, rule.Weekend, rule.Sites, rule.Paused,
                        schedule=rule.Calendar, nextHours=rule.NextHours(local.DateTime,decision.Remaining), grants=rule.Active(now),
                        internetApps=rule.Network, siteLimits=rule.DomainLimits, rule.ShareMode, options = rule.Controls,
                        requests = files.History.Requests(c.Id, rule.Answers,now,zone),
                        storageBlocked = rule.StorageBlocked(now), rule.AllowStorageUntil,
                        used, decision, reading, rule.WebMode, blockedSites = rule.BlockedSites ?? [],
                        firstDay = files.History.FirstDay(c.Id, today), apps = rule.Apps ?? [], activity = files.History.Day(c.Id, today).Apps,
                        days = Enumerable.Range(-6, 7).Select(i => new
                        {
                            date = today.AddDays(i), seconds = usage.Seconds(c.Id, today.AddDays(i))
                        })
                    };
                }).ToArray()
            };
        }
    }
}
