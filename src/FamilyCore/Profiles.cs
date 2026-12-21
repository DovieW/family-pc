using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FamilyPC;

// The name is editable. Totals, requests and schedules always key on the stable ID.
public record Category(string Id,string Name,int Minutes,string[] Apps,string[] Sites,bool Exempt=false);
public record Profile(string Id,string Name,int? Minutes=null,TimeWindow[]? Windows=null,
    string? WebMode=null,string[]? Sites=null,string[]? BlockedSites=null,Dictionary<string,int>? Apps=null,
    string[]? InternetApps=null,bool? BlockStorage=null,bool? Requests=null,
    Dictionary<string,int>? Limits=null,Dictionary<string,int>? SiteLimits=null,string[]? RequestKinds=null);
public record Assignment(string Profile,string Start,string End,string? Weekday=null,DateOnly? From=null,DateOnly? To=null)
{
    [JsonIgnore] public bool Vacation => From!=null;
    public bool Matches(DateOnly day,int minute) =>
        (Vacation ? day>=From && day<=To : day.DayOfWeek.ToString()==Weekday) &&
        new TimeWindow(Start,End).Includes(minute);
}

public record Features(bool Profiles=false,bool Schedule=false,bool Vacation=false,bool Budgets=false,
    bool Exemptions=false,bool Shared=false,bool Together=false,bool Messages=false,bool Wishlist=false,
    bool SwitchUser=false,bool Timeline=false,bool Digest=false,bool AskProfile=false,bool AskCategory=false,
    bool AskTogether=false,bool Explanations=false,bool Simulator=false,bool Reasons=false);

public record ChildPlan(Features Features,Profile[] Profiles,Assignment[] Schedule,Category[] Categories)
{
    internal bool RestrictsStorage => Features.Profiles && Profiles.Any(p=>p.BlockStorage==true);
    public static ChildPlan Empty => new(new(),[],[],[]);
    public static readonly string[] Requests=["site","app","internet","time","install","usb","profile","category","together"];
    public static void CheckId(string value) =>
        Guard.That(value!=null && Regex.IsMatch(value,@"\A[a-z0-9][a-z0-9_-]{0,47}\z"),"Use a lowercase ID of 1–48 characters.");
    public static void CheckName(string name) =>
        Guard.That(!string.IsNullOrWhiteSpace(name) && name.Length<=40 && name.Trim()==name && !name.Any(char.IsControl),
            "Enter a name of up to 40 characters.");

    public void Validate(Rule rule)
    {
        Guard.That(Profiles.All(p=>p!=null) && Categories.All(c=>c!=null) && Schedule.All(w=>w!=null),
            "A profile, category or schedule entry is missing.");
        Guard.That(Profiles.DistinctBy(p=>p.Id).Count()==Profiles.Length &&
            Profiles.Select(p=>p.Name).Append("Everyday").Distinct(StringComparer.OrdinalIgnoreCase).Count()==Profiles.Length+1,
            "Give every profile a unique ID and name.");
        Guard.That(Categories.DistinctBy(c=>c.Id).Count()==Categories.Length &&
            Categories.DistinctBy(c=>c.Name,StringComparer.OrdinalIgnoreCase).Count()==Categories.Length,
            "Give each category its own name and ID.");
        var apps=new HashSet<string>();
        var sites=new HashSet<string>();
        foreach(var c in Categories)
        {
            CheckId(c.Id); CheckName(c.Name);
            Guard.That(c.Minutes is >=-1 and <=1440 && (c.Id!="other" || (!c.Exempt && c.Apps.Length+c.Sites.Length==0)),
                "Use −1 for unlimited or 0–1,440 minutes. Other is the non-exempt fallback.");
            foreach(var app in c.Apps)
                Guard.That(app!=null && Guard.App(app)==app && !Guard.ProtectedApps.Contains(app) && apps.Add(app),
                    "Use each program in only one category and leave system programs unassigned.");
            foreach(var site in c.Sites)
                Guard.That(site!=null && Guard.Domain(site)==site && sites.Add(site),"Assign each domain only once.");
        }
        Guard.That(apps.Count<=100 && sites.Count<=200,"Use up to 100 apps and 200 domains across categories.");
        foreach(var p in Profiles)
        {
            CheckId(p.Id); CheckName(p.Name);
            Guard.That(p.Id!="everyday" && p.Minutes is null or >=0 and <=1440,"Check profile ID and minutes.");
            if(p.Windows!=null)new DayPlan(p.Minutes??0,p.Windows).Validate();
            Guard.That(p.Limits==null || p.Limits.All(k=>Categories.Any(c=>c.Id==k.Key) && k.Value is >=-1 and <=1440),
                "Choose a known category and use −1 for unlimited or 0–1,440 minutes.");
            Guard.That(p.RequestKinds==null || p.RequestKinds.Distinct().Count()==p.RequestKinds.Length && p.RequestKinds.All(Requests.Contains),"Unknown request permission.");
            // An override is transient. It must not replace the rest of the calendar.
            Override(rule with {Schedule=null},p,new DateOnly(2026,1,1)).Validate();
        }
        var ids=Profiles.Select(p=>p.Id).ToHashSet();
        foreach(var w in Schedule)
        {
            Guard.That(ids.Contains(w.Profile) && (w.Vacation
                ? w.Weekday==null && w.From?.Year is >=1900 and <9999 && w.To>=w.From && w.To?.Year<9999
                : w.To==null && w.Weekday!=null && CalendarRules.IsWeekday(w.Weekday)),"Check the day or date range and profile.");
            new DayPlan(0,[new(w.Start,w.End)]).Validate();
        }
        // Split overnight windows in the editor. Only compare entries of equal priority.
        if(Schedule.Length<2)return;
        Span<int> ends=stackalloc int[1440];
        foreach(var group in Schedule.GroupBy(w=>w.Weekday))
        {
            ends.Fill(-1);
            foreach(var w in group.OrderBy(w=>w.From))
            {
                int start=TimeWindow.Minute(w.Start),end=TimeWindow.Minute(w.End,true);
                int from=w.From?.DayNumber??0;
                foreach(var seen in ends[start..end])
                    Guard.That(seen<from,"Two profiles overlap. Choose separate hours.");
                ends[start..end].Fill(w.To?.DayNumber??DateOnly.MaxValue.DayNumber);
            }
        }
    }

    private static Rule Override(Rule r,Profile p,DateOnly day)
    {
        var d=r.Day(day);
        var o=r.Controls;
        if(p.Minutes.HasValue || p.Windows!=null)
        {
            // Only the active date is changed, even when the weekday is customized.
            var key=day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            var dates=new Dictionary<string,DayPlan>(o.Exceptions?r.Calendar.Dates:[])
                {[key]=new(p.Minutes??d.Minutes,p.Windows??d.Windows)};
            r=r with {Schedule=new CalendarRules(r.Calendar.Week,dates)};
            o=o with {Exceptions=true};
        }
        return r with {Sites=p.Sites??r.Sites,BlockedSites=p.BlockedSites??r.BlockedSites,WebMode=p.WebMode??r.WebMode,
            Apps=p.Apps??r.Apps,InternetApps=p.InternetApps??r.InternetApps,SiteLimits=p.SiteLimits??r.SiteLimits,
            BlockStorage=p.BlockStorage??r.BlockStorage,Options=o with {Requests=p.Requests??o.Requests}};
    }

    internal Profile? Pick(DateTime local,Activation? manual,DateTimeOffset now,out string source)
    {
        source="Everyday";
        if(!Features.Profiles)return null;
        string? id=null;
        if(manual!=null && manual.Until>now && Profiles.Any(p=>p.Id==manual.Profile))
        {
            source="Temporary"; id=manual.Profile;
        }
        else
        {
            var day=DateOnly.FromDateTime(local);
            int minute=local.Hour*60+local.Minute;
            var match=Schedule.Where(w=>(w.Vacation?Features.Vacation:Features.Schedule) && w.Matches(day,minute))
                .OrderByDescending(w=>w.Vacation).FirstOrDefault();
            if(match!=null){ source=match.Vacation?"Vacation":"Schedule"; id=match.Profile; }
        }
        return id==null?null:Profiles.First(p=>p.Id==id);
    }

    public Resolved Resolve(Rule rule,DateTimeOffset now,TimeZoneInfo zone,Activation? manual=null)
    {
        var local=TimeZoneInfo.ConvertTime(now,zone).DateTime;
        var profile=Pick(local,manual,now,out var source);
        return new(this,profile,source,profile==null?rule:Override(rule,profile,DateOnly.FromDateTime(local)));
    }

    public Transition? Next(DateTimeOffset now,TimeZoneInfo zone,Activation? manual=null)
    {
        if(!Features.Profiles)return null;
        var local=TimeZoneInfo.ConvertTime(now,zone).DateTime;
        var current=Pick(local,manual,now,out _);
        if(manual?.Until>now && manual.Profile==current?.Id)
        {
            now=manual.Until;
            local=TimeZoneInfo.ConvertTime(now,zone).DateTime;
            var resumed=Pick(local,null,now,out _);
            if(resumed?.Id!=current.Id)return new(now,resumed?.Name??"Everyday");
        }
        if(Schedule.Length==0 || !Features.Schedule && !Features.Vacation)return null;

        // Between changes to the active vacation dates the same week repeats.
        // Scan the rest of today and a full cycle after each change, including
        // the day *after* an inclusive end. A skipped hour can hide an entire
        // weekly window, so allow another cycle in zones with clock changes.
        var first=DateOnly.FromDateTime(local);
        var starts=new SortedSet<DateOnly>{first};
        if(Features.Vacation)
            foreach(var w in Schedule)
                if(w.From is {} from && w.To is {} to && to>=first)
                {
                    if(from>first)starts.Add(from);
                    starts.Add(to.AddDays(1));
                }
        var candidates=new SortedSet<DateTimeOffset>();
        var scanned=first.DayNumber-1;
        int cycle=zone.SupportsDaylightSavingTime?14:7;
        foreach(var start in starts)
        {
            var last=Math.Min(start.DayNumber+cycle,DateOnly.MaxValue.DayNumber);
            for(int n=Math.Max(scanned+1,start.DayNumber);n<=last;n++)
            {
                var day=DateOnly.FromDayNumber(n);
                var weekday=day.DayOfWeek.ToString();
                candidates.Clear();
                if(day==start && day>first)TimeWindow.Boundaries(candidates,day,0,zone);
                foreach(var w in Schedule)
                {
                    if(w.Vacation ? !Features.Vacation || day<w.From || day>w.To :
                        !Features.Schedule || w.Weekday!=weekday)continue;
                    TimeWindow.Boundaries(candidates,day,TimeWindow.Minute(w.Start),zone);
                    TimeWindow.Boundaries(candidates,day,TimeWindow.Minute(w.End,true),zone);
                }
                foreach(var instant in candidates)
                {
                    if(instant<=now)continue;
                    var next=Pick(TimeZoneInfo.ConvertTime(instant,zone).DateTime,null,instant,out _);
                    if(current?.Id!=next?.Id)return new(instant,next?.Name??"Everyday");
                }
            }
            scanned=last;
        }
        return null;
    }
}

public record Transition(DateTimeOffset At,string Name);
public record Activation(string Profile,DateTimeOffset Until);
public record Credit(DateOnly Date,Dictionary<string,int> Minutes);
public record Joint(string Id,string Pool,string Host,string[] Members,bool Personal,DateTimeOffset Start,DateTimeOffset Until);
public record FamilyLive(Dictionary<string,Activation> Manual,Dictionary<string,Credit> Extra,Joint? Joint=null)
{
    public void Validate(Policy policy)
    {
        foreach(var (id,value) in Manual)
        {
            Guard.That(policy.Rules.ContainsKey(id) && value!=null,"Unknown temporary profile.");
            ChildPlan.CheckId(value!.Profile);
        }
        foreach(var (id,credit) in Extra)
        {
            Guard.That(policy.Rules.ContainsKey(id) && credit!=null &&
                credit.Minutes.Values.All(n=>n is >=1 and <=1440),"Invalid extra category minutes.");
            foreach(var key in credit!.Minutes.Keys)ChildPlan.CheckId(key);
        }
        if(Joint is {} j)
        {
            ChildPlan.CheckId(j.Id);
            ChildPlan.CheckId(j.Pool);
            Guard.That(j.Start<j.Until && j.Until-j.Start<=TimeSpan.FromHours(26) &&
                j.Members.Length>=2 && j.Members.Contains(j.Host) &&
                j.Members.Distinct().Count()==j.Members.Length &&
                j.Members.All(k=>k!=null && policy.Rules.ContainsKey(k)),"Invalid participants or session times.");
        }
    }
    public static FamilyLive Empty=>new([],[]);
}
public record SharedPool(string Id,string Name,string Mode,int Minutes,Dictionary<string,int> Members,bool Enabled=true);
public record FamilyPlan(Dictionary<string,ChildPlan> Children,SharedPool[] Pools,bool Undo=false)
{
    public static FamilyPlan Empty=>new([],[]);
    public ChildPlan For(string id)=>Children.GetValueOrDefault(id)??ChildPlan.Empty;
    public SharedPool? Pool(string id,bool together=false)=>Pools.FirstOrDefault(p=>p.Enabled &&
        (p.Mode=="together")==together && p.Members.ContainsKey(id));
    public void Validate(Policy policy)
    {
        foreach(var (id,item) in Children)
        {
            Guard.That(item!=null && policy.Rules.ContainsKey(id),"Choose an enrolled child.");
            item!.Validate(policy.Rules[id]);
        }
        var membership=new HashSet<(bool,string)>();
        var ids=new HashSet<string>();
        foreach(var p in Pools)
        {
            if(p==null)throw new InvalidDataException("Missing pool.");
            ChildPlan.CheckId(p.Id); ChildPlan.CheckName(p.Name);
            Guard.That(ids.Add(p.Id) && p.Mode is "cap" or "extra" or "together" && p.Minutes is >=0 and <=1440 &&
                p.Members.Count>=2 && p.Members.All(k=>policy.Rules.ContainsKey(k.Key) && k.Value is >=0 and <=1440) &&
                p.Members.Values.Sum() <= (p.Mode=="cap"?p.Minutes:0),
                "Check the group, minutes and reserved shares. Only caps have reservations.");
            Guard.That(!p.Enabled || p.Members.Keys.All(k=>membership.Add((p.Mode=="together",k))),
                "A child can join one active cap or extra pool and one together group.");
        }
    }
}

public record Resolved(ChildPlan Plan,Profile? Profile,string Source,Rule Rule)
{
    public string Name=>Profile?.Name??"Everyday";
    public string Id=>Profile?.Id??"everyday";
    public bool CanAsk(string kind)
    {
        if(!Rule.Controls.Requests || kind!="remind" && Profile?.RequestKinds!=null && !Profile.RequestKinds.Contains(kind))return false;
        var f=Plan.Features;
        return kind switch
        {
            "profile"=>f.Profiles && f.AskProfile,
            "category"=>f.Budgets && f.AskCategory && Rule.Controls.Activity,
            "together"=>f.Together && f.AskTogether && Rule.Controls.Activity,
            _=>Rule.Controls.CanAsk(kind)
        };
    }
    public int CategoryMinutes(Category category)=>Profile?.Limits?.GetValueOrDefault(category.Id,category.Minutes)??category.Minutes;

    public Category? Classify(string app,string? host)
    {
        if(!Plan.Features.Budgets || !Rule.Controls.Activity)return null;
        if(app=="chrome" && host!=null && Rule.Controls.WebHistory)
        {
            Category? match=null;
            int length=0;
            foreach(var c in Plan.Categories)
                foreach(var site in c.Sites)
                    if(site.Length>length && Rule.MatchesDomain(host,site)){match=c;length=site.Length;}
            if(match!=null)return match;
        }
        return Plan.Categories.FirstOrDefault(c=>c.Apps.Contains(app))??Plan.Categories.FirstOrDefault(c=>c.Id=="other");
    }
    public static bool DesktopApp(string app)=>app is not ("" or "chrome" or "msedge" or "firefox" or "brave" or "opera" or
        "vivaldi" or "chromium" or "msedgewebview2" or "iexplore") && !Guard.ProtectedApps.Contains(app);
    public bool Exempt(Category? c,string app,string? host)=>c?.Exempt==true && Plan.Features.Exemptions &&
        (app=="chrome" ? host!=null && Rule.Controls.WebHistory && c.Sites.Any(s=>Rule.MatchesDomain(host,s)) :
            DesktopApp(app) && c.Apps.Contains(app));
}
