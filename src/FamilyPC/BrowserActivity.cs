using System.Collections.Concurrent;

namespace FamilyPC;

public sealed record BrowserSignal(string Version,bool Focused=false,bool Audible=false,string? Url=null,
    string? Title=null,bool Blocked=false,bool Probe=false,string? Source=null,bool CutoffFailed=false)
{
    public void Validate()
    {
        Guard.That(Version.Length<=20 && System.Version.TryParse(Version,out var version) &&
            (Source==null || Guid.TryParseExact(Source,"N",out _) && Source.Length==32) &&
            version.Major>=1 && (Url?.Length??0)<=8192 && (Title?.Length??0)<=320 &&
            (!CutoffFailed || !Probe && Source!=null) &&
            (!Probe || !Focused && Url==null && Title==null && !Audible && !Blocked) &&
            (Focused || !Audible && Url==null && Title==null && !Blocked),
            "Invalid browser report.");
    }
}

// Send only domain names needed for the open-tab cutoff. The snapshot is
// scoped to this child and the active console. No navigation data goes back.
public sealed record TabBudget(string[] Stopped,string[] Allowed,bool OnlyAllowed=false)
{
    public static TabBudget? For(Rule effective,string[] exhausted,bool enforce,bool unlocked,bool categories=false)
    {
        if(!enforce || !unlocked || effective.Controls is not {Websites:true, Activity:true, WebHistory:true} ||
            !categories && (!effective.Controls.SiteLimits || effective.DomainLimits.Count==0))return null;
        var blocked=effective.BlockedSites??[];
        // A switch to an approved-only profile can make an already open
        // page unavailable without exhausting an individual domain timer.
        if(categories)return new(blocked,effective.Sites,effective.WebMode=="approved");
        var parents=exhausted.Where(blocked.Contains).ToArray();
        if(parents.Length==0)return new([],[]);
        bool Relevant(string host)=>parents.Any(d=>Rule.MatchesDomain(host,d));
        return new(blocked.Where(Relevant).ToArray(),effective.Sites.Where(Relevant).ToArray());
    }
}

public sealed record BudgetSnapshot(TabBudget Rules,DateTimeOffset At,DateOnly Day,bool Categories=false)
{
    public TabBudget? Read(DateTimeOffset now,TimeZoneInfo zone)=>
        (now-At).TotalSeconds is >=0 and <=12 && Day==DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,zone).Date)
        ? Rules : null;
}

public sealed record ReportingMode(string Level,bool Media,bool Required,bool Profiles=true,TabBudget? Budget=null)
{
    public static bool NeedsFocus(ChildOptions o)=>
        o.Activity && (o.WebHistory || o.Accounting=="playback") || o.InternetControl && o.Websites && o.RequireChrome;
    public static ReportingMode From(ChildOptions o)=>new(
        o.Activity && o.WebHistory ? o.FullHistory?"full":"domains":"off",
        o.Activity && o.Accounting=="playback",o.InternetControl && o.Websites && o.RequireChrome);
}

public sealed record BrowserReading(DateTimeOffset At,string Version,PageSample? Page,bool Playing,string? Source,bool Focused)
{
    public bool Alive(DateTimeOffset now) => (now-At).TotalSeconds is >=0 and <=75;
    public bool Current=>Source!=null && System.Version.TryParse(Version,out var v) && v>=new Version(2,1,0);
    public bool SupportsProfiles=>Current && System.Version.TryParse(Version,out var v) && v>=new Version(2,2,0);
    public bool Reporting(DateTimeOffset now,bool chromeForeground)=>Current && Alive(now) && (!chromeForeground || Focused);
}

// Reporting is limited to the foreground physical console. The SID comes from
// the pipe and is never selected by the extension.
public sealed class BrowserActivity
{
    private sealed class Slot
    {
        public volatile BrowserReading? Last;
        public long FailureTicks;
    }
    private readonly ConcurrentDictionary<string,Slot> latest=new();
    public BrowserReading? Read(string child)=>latest.GetValueOrDefault(child)?.Last;
    public bool CutoffFailed(string child,DateTimeOffset now)=>latest.TryGetValue(child,out var slot) &&
        now.UtcTicks-Interlocked.Read(ref slot.FailureTicks) is >=0 and <=15*TimeSpan.TicksPerSecond;
    public void Clear(string child)
    {
        if(latest.TryGetValue(child,out var slot))lock(slot)
        {
            slot.Last=null;
            Interlocked.Exchange(ref slot.FailureTicks,0);
        }
    }

    public ReportingMode Accept(string child, ChildOptions settings, BrowserSignal signal,
        DateTimeOffset now,bool active, History db,TimeZoneInfo zone,Evaluation? evaluation=null)
    {
        signal.Validate();
        var mode=ReportingMode.From(settings);
        if(signal.Probe)return mode;
        var slot=latest.GetOrAdd(child,static _=>new Slot());
        lock(slot)
        {
            // Don't let a successful report from another window mask a
            // failed cutoff. Expire the warning after three healthy polls.
            if(signal.CutoffFailed)Interlocked.Exchange(ref slot.FailureTicks,now.UtcTicks);
            var previous=slot.Last;
            bool focused=active && signal.Focused;
            // Multiple profiles have independent workers. An inactive worker
            // cannot erase another profile's page or extend its heartbeat.
            // A blur from the owner or a new focused window takes effect now.
            if(previous!=null && (previous.At>now && previous.At-now<TimeSpan.FromSeconds(5) ||
                active && !focused && previous.Focused && previous.Source!=signal.Source && previous.Alive(now)))return mode;
            PageSample? sample=null;
            if(focused && mode.Level!="off" && PageInfo.Parse(signal.Url,signal.Title,mode.Level=="full") is {} page)
            {
                var old=previous?.Page;
                bool same=old!=null && previous!.Source==signal.Source && previous.Alive(now) && old.Page.Host==page.Host && old.Page.Url==page.Url &&
                    old.Blocked==signal.Blocked;
                sample=same ? old! with {Page=page} : new(Guid.NewGuid().ToString("N"),now,page,signal.Blocked);
                if (!same || old!.Page!=page)
                {
                    db.Seen(child,sample,zone);
                    if(signal.Blocked)db.Event(child,"blocked","site",page.Host,now,
                        evaluation?.Current.Plan.Features.Reasons==true?evaluation.SiteReason(page.Host):null);
                }
            }
            slot.Last=new(now,signal.Version,signal.Blocked?null:sample,focused && mode.Media && signal.Audible,signal.Source,focused);
        }
        return mode;
    }
}
