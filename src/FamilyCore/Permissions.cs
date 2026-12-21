using System.Text.Json.Serialization;

namespace FamilyPC;

public sealed record Grant(string Kind, string Target, DateTimeOffset Until)
{
    public static string Normalize(string kind,string target) => kind switch
    {
        "site" => Guard.Domain(target),
        "internet" or "app" => Guard.App(target),
        "hours" or "chromeRecovery" or "companionRecovery" when target.Length==0 => "",
        _ => throw new InvalidDataException("Choose a temporary permission.")
    };

    public static DateTimeOffset Expiration(DateTimeOffset now, TimeZoneInfo zone, string? duration, int? minutes)
    {
        if (duration=="today")
        {
            var midnight = TimeZoneInfo.ConvertTime(now,zone).Date.AddDays(1);
            // Some time zones advance at midnight.
            while (zone.IsInvalidTime(midnight)) midnight = midnight.AddMinutes(1);
            return TimeZoneInfo.ConvertTimeToUtc(midnight,zone);
        }
        Guard.That(duration is null or "minutes" && (minutes ?? 30) is > 0 and <= 1440,"Choose 1–1,440 minutes.");
        return now.AddMinutes(minutes ?? 30);
    }
}

public sealed partial record Rule
{
    [JsonIgnore] public string[] Network => InternetApps ?? [];
    [JsonIgnore] public Dictionary<string,int> DomainLimits => SiteLimits ?? [];
    public Grant[] Active(DateTimeOffset now) => (Grants ?? []).Where(p=>p.Until>now).ToArray();
    // Evaluate the saved rule, without applying any temporary grants.
    internal bool StandingAccess(string kind,string target)=>kind switch
    {
        "site"=>SavedWebsiteAccess(target),
        "app"=>Apps?.ContainsKey(target)!=true,
        "internet"=>Network.Contains(target),
        "usb"=>!BlockStorage,
        _=>false
    };

    // Use the most specific stored HTTPS rule, including inherited rules
    // for subdomains. A timed override can still lift a daily time limit.
    private bool SavedWebsiteAccess(string host)
    {
        for(int dot=host.IndexOf('.');dot>=0;dot=host.IndexOf('.'))
        {
            if(Sites.Contains(host))return true;
            if(BlockedSites?.Contains(host)==true)return false;
            host=host[(dot+1)..];
        }
        return WebMode=="blocked";
    }

    public bool Has(string kind,string target,DateTimeOffset now) =>
        Grants?.Any(g=>g.Kind==kind && g.Target==target && g.Until>now)==true;
    public Rule Without(string kind,string target) => this with
    {
        Grants=(Grants ?? []).Where(g=>g.Kind!=kind || g.Target!=target).ToArray()
    };

    public Rule Permit(string kind,string target,DateTimeOffset until,DateTimeOffset now)
    {
        target = Grant.Normalize(kind,target);
        var remaining = Active(now).Where(g=>g.Kind!=kind || g.Target!=target);
        var prior=Active(now).FirstOrDefault(g=>g.Kind==kind && g.Target==target);
        if (prior!=null && prior.Until>until) until=prior.Until;
        return this with {Grants=[..remaining,new(kind,target,until)]};
    }

    private void ValidateControls()
    {
        Schedule?.Validate();
        Guard.That(Network.Length<=200 && Network.Distinct().Count()==Network.Length &&
            Network.All(s=>s!=null && Guard.App(s)==s && !Guard.ProtectedApps.Contains(s)),
            "Check the approved internet programs.");
        Guard.That(DomainLimits.Count<=200 && DomainLimits.All(k=>Guard.Domain(k.Key)==k.Key && k.Value is >=1 and <=1440),
            "Choose a website and a daily limit from 1 to 1,440 minutes.");
        Guard.That(Grants==null || (Grants.Length<=200 &&
            Grants.All(g=>g!=null && Grant.Normalize(g.Kind,g.Target)==g.Target) &&
            Grants.DistinctBy(g=>(g.Kind,g.Target)).Count()==Grants.Length), "Invalid temporary permissions.");
    }

    public static bool MatchesDomain(string host,string parent) =>
        host==parent || host.EndsWith("."+parent,StringComparison.Ordinal);

    public string[] ExhaustedDomains(IReadOnlyDictionary<string,int>? websiteSeconds)
    {
        if(Controls is not {Websites:true,Activity:true,WebHistory:true,SiteLimits:true} ||
            websiteSeconds==null || DomainLimits.Count==0)return [];
        return DomainLimits.Where(limit=>websiteSeconds.Where(i=>MatchesDomain(i.Key,limit.Key))
            .Sum(i=>(long)i.Value)>=limit.Value*60L).Select(limit=>limit.Key).ToArray();
    }

    // Derive a view for one tick. Never overwrite the saved rules when a grant
    // starts or ends. More specific permanent blocks still take priority.
    public Rule Effective(DateTimeOffset now, IReadOnlyDictionary<string,int>? websiteSeconds=null)=>
        ApplyBudgets(now,ExhaustedDomains(websiteSeconds));

    public Rule ApplyBudgets(DateTimeOffset now,IEnumerable<string> exhausted)
    {
        var active=Active(now);
        var sites = Sites.ToHashSet();
        var blocked=(BlockedSites ?? []).ToHashSet();
        var apps=new Dictionary<string,int>(Apps ?? []);
        var network=Network.ToHashSet();
        foreach(var domain in exhausted)
        {
            blocked.Add(domain);
            sites.RemoveWhere(s=>MatchesDomain(s,domain));
        }
        foreach(var permission in active)
        {
            switch(permission.Kind)
            {
                case "site": sites.Add(permission.Target); blocked.Remove(permission.Target); break;
                case "app": apps.Remove(permission.Target); break;
                case "internet": network.Add(permission.Target); break;
            }
        }
        return this with {Sites=[..sites.Order(StringComparer.Ordinal)],BlockedSites=[..blocked.Order(StringComparer.Ordinal)],
            Apps=apps,InternetApps=[..network.Order(StringComparer.Ordinal)]};
    }

    public bool Chargeable(TimeSpan idle, bool playing) => Controls.Activity &&
        (Controls.Accounting=="unlocked" || idle < TimeSpan.FromMinutes(Controls.InactiveMinutes) ||
         Controls.Accounting=="playback" && playing);
}
