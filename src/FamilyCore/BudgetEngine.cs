namespace FamilyPC;

public sealed record CategoryTime(string Id,string Name,int Used,int Minutes,bool Exempt)
{
    public int? Remaining=>Minutes<0?null:Math.Max(0,Minutes*60-Used);
}
public sealed record PoolTime(string Id,string Name,string Mode,int Used,int Remaining,int Reserved,int Flexible,
    int Hosted=0,int Joined=0);
public sealed record TogetherTime(bool Personal,int Remaining,string[] Members);
public sealed record TimeView(string Profile,string Source,Transition? Next,int Regular,int Personal,
    CategoryTime[] Categories,PoolTime? Pool,PoolTime? Together,string? Session,DateTimeOffset? Until,
    string Explanation,string? Category=null,bool Allowed=true,bool ExemptOnly=false,int? GroupActivityRemaining=null,TogetherTime? Group=null)
{
    public bool Limited(ChildOptions options)=>options.Activity &&
        (options.DailyLimit || Pool?.Mode=="cap" || Session!=null);
}
public sealed record ActivityTotals(Dictionary<string,int> Apps,Dictionary<string,int> Sites);
public sealed record Evaluation(Resolved Current,Rule Effective,Decision Decision,TimeView View,
    string[] BlockedApps,string[] Exhausted,bool EndJoint=false)
{
    public bool PersonalTopUpUseful=>!EndJoint && View.Session==null && View.Pool is not {Mode:"cap",Remaining:0};

    // Ordinary website rules or a list of disallowed applications never establish
    // a restricted desktop. Only the Windows worker can supply the current proof.
    public string[] OfflineCandidates()
    {
        if(View.Session!=null || EndJoint || Effective.Controls is not
            {Activity:true,AppLimits:true,ProgramControl:true,InternetControl:true,RequireCompanion:true} ||
            Effective.Network.Length!=0 || Decision.Reason is "schedule" or "paused" ||
            !View.Limited(Effective.Controls) || Decision.Remaining>120)return [];
        return Current.Plan.Categories.Where(c=>View.Categories.Any(t=>t.Id==c.Id && t.Exempt && t.Remaining!=0))
            .SelectMany(c=>c.Apps).Where(Resolved.DesktopApp).Except(BlockedApps).Order().ToArray();
    }

    public Evaluation Offline(string? app,bool verified)
    {
        if(!verified || Decision.Reason!="limit" || app==null || !OfflineCandidates().Contains(app))return this;
        return this with {Decision=Decision with {Reason="available"},
            View=View with {ExemptOnly=true,Allowed=true,Explanation="Regular time is up. Only verified offline activities are available."}};
    }

    public string SiteReason(string host)
    {
        if(View.Session!=null && !Effective.StandingAccess("site",host))return "Together · site restricted by a participant’s rules";
        var category=Current.Classify("chrome",host);
        var cause=BudgetEngine.WebsiteReason(Effective,host,Exhausted,
            View.Categories.FirstOrDefault(c=>c.Id==category?.Id && c.Remaining==0));
        return cause==null?"Browser reported a restriction outside the current site rules":cause+" · "+View.Profile;
    }
}

// Compute the concrete policy for one instant. No clock reads or writes are allowed here.
// The worker, preview, native dashboard and web app supply their own snapshots.
public static class BudgetEngine
{
    public static bool CanJoin(Policy policy,string host,string member)
    {
        if(policy.Plan.Pool(host,true) is not {} pool || !pool.Members.ContainsKey(member) ||
            !policy.Plan.For(host).Features.Together || !policy.Rules[host].Controls.Activity ||
            !policy.Plan.For(member).Features.Together || !policy.Rules[member].Controls.Activity)return false;
        // Participants cannot opt a different Windows account into site history.
        return policy.Rules[host].Controls.WebHistory || !NeedsWebsiteTimes(policy,member);
    }

    public static Joint? Session(Policy policy,string host,DateTimeOffset now)
    {
        if(policy.Live?.Joint is not {} joint || joint.Host!=host || joint.Start>now || joint.Until<=now ||
            joint.Members.Length<2 || joint.Members.Distinct().Count()!=joint.Members.Length || !joint.Members.Contains(host) || policy.Plan.Pool(host,true) is not {} group ||
            group.Id!=joint.Pool || !joint.Members.All(id=>CanJoin(policy,host,id)))return null;
        return joint;
    }

    // Count a shared interval if any participant's timer would run. Keep the
    // signed-in account's recording settings, even if a guest logs full URLs.
    public static ChildOptions Monitoring(Policy policy,string host,Joint? joint)
    {
        var root=policy.Rules[host].Controls;
        if(joint==null)return root;
        var members=joint.Members.Select(id=>policy.Rules[id].Controls).ToArray();
        return StrictOptions(root,members);
    }

    static ChildOptions StrictOptions(ChildOptions root,ChildOptions[] options)=>root with {
        Accounting=options.Any(o=>o.Accounting=="unlocked")?"unlocked":options.Any(o=>o.Accounting=="playback")?"playback":"input",
        InactiveMinutes=options.Max(o=>o.InactiveMinutes),
        IdleLockMinutes=options.Select(o=>o.IdleLockMinutes).Where(n=>n>0).DefaultIfEmpty().Min(),
        Websites=options.Any(o=>o.Websites),InternetControl=options.Any(o=>o.InternetControl),
        AppLimits=options.Any(o=>o.AppLimits),BlockIncognito=options.Any(o=>o.BlockIncognito),
        BlockGuest=options.Any(o=>o.BlockGuest),ProgramControl=options.Any(o=>o.ProgramControl),
        RequireChrome=options.Any(o=>o.RequireChrome && o.Websites && o.InternetControl),
        RequireCompanion=options.Any(o=>o.RequireCompanion && o.AppLimits)
    };

    static bool NeedsWebsiteTimes(Policy policy,string id)
    {
        var rule=policy.Rules[id];
        var plan=policy.Plan.For(id);
        return rule.Controls is {Activity:true,WebHistory:true,Websites:true} &&
            (rule.Controls.SiteLimits && (rule.DomainLimits.Count!=0 || plan.Features.Profiles &&
                plan.Profiles.Any(p=>p.SiteLimits?.Count>0)) ||
                plan.Features.Budgets && plan.Categories.Any(c=>c.Sites.Length>0));
    }

    public static PoolTime? Pool(Policy policy,string id,DayLedger ledger,bool together=false)
    {
        var f=policy.Plan.For(id).Features;
        if(!(together?f.Together:f.Shared) || !policy.Rules[id].Controls.Activity ||
            policy.Plan.Pool(id,together) is not {} pool)return null;
        int used=0,flexible=pool.Minutes*60,reserved=0;
        // A membership edit releases unused reservations. It must never refund
        // seconds already spent by a child removed from the group today.
        foreach(var member in policy.Rules.Keys)
        {
            int minutes=pool.Members.GetValueOrDefault(member);
            int spent=ledger.Get(member,"pool",pool.Id);
            used+=spent;
            int reserve=!together && policy.Plan.For(member).Features.Shared && policy.Rules[member].Controls.Activity?minutes*60:0;
            flexible-=Math.Max(spent,reserve);
            if(member==id)reserved=Math.Max(0,reserve-spent);
        }
        flexible=Math.Max(0,flexible);
        return new(pool.Id,pool.Name,pool.Mode,used,Math.Max(0,Math.Min(pool.Minutes*60-used,reserved+flexible)),reserved,flexible,
            ledger.Get(id,"hosted",pool.Id),ledger.Get(id,"together",pool.Id));
    }

    // During personal charging several siblings can drain the same pool at once.
    // For a cap, each spends their own reservation before flexible time. For an
    // extra pool, each first spends their own daily allowance. Match Allocate.
    static int SharedDuration(Policy policy,Evaluation[] participants,string? app,string? host,int seconds)
    {
        bool Spends(Evaluation e)
        {
            if(e.View.Pool==null || e.View.Pool.Mode=="extra" && !e.Current.Rule.Controls.DailyLimit)return false;
            var category=e.Current.Plan.Categories.FirstOrDefault(c=>c.Id==e.View.Category);
            return !e.Current.Exempt(category,app??"",host);
        }
        foreach(var payers in participants.Where(Spends).GroupBy(e=>e.View.Pool!.Id))
        {
            if(payers.Count()<2)continue;
            var pool=payers.First().View.Pool!;
            var delays=payers.Select(e=>pool.Mode=="cap"?e.View.Pool!.Reserved:e.View.Personal).ToArray();
            // Reallocating reservations during a day cannot refund earlier usage.
            if(pool.Mode=="cap")
            {
                int unspent=policy.Plan.Pools.Single(p=>p.Id==pool.Id).Minutes*60-pool.Used;
                seconds=Math.Min(seconds,Math.Max(0,unspent)/delays.Length);
            }
            int lower=0,upper=seconds;
            while(lower<upper)
            {
                int trial=lower+(upper-lower+1)/2;
                int needed=0;
                foreach(int delay in delays)needed+=Math.Max(0,trial-delay);
                if(needed<=pool.Flexible)lower=trial;
                else upper=trial-1;
            }
            seconds=lower;
        }
        return seconds;
    }

    public static Evaluation Evaluate(Policy policy,string id,DateTimeOffset now,TimeZoneInfo zone,DayLedger ledger,
        Func<string,ActivityTotals> totals,string? app=null,string? host=null,bool transitions=true)
    {
        var joint=Session(policy,id,now);
        var me=Single(policy,id,now,zone,ledger,totals(id),app,host,joint,transitions);
        if(joint==null)
        {
            if(policy.Live?.Joint is not {} stale || stale.Host!=id || now<stale.Start)return me;
            // The worker retains the marker until Windows confirms the lock.
            // A failed sign-out attempt must not silently release host access.
            return me with {EndJoint=true,Effective=me.Effective with {ShareMode="off"},
                Decision=me.Decision with {Reason="paused",Remaining=0},
                View=me.View with {Allowed=false,Explanation="Together ended. Sign in again to continue alone."}};
        }
        var all=joint.Members.Where(member=>member!=id).Select(member=>
            Single(policy,member,now,zone,ledger,totals(member),app,host,joint,transitions)).Prepend(me).ToArray();
        var denied=all.FirstOrDefault(s=>s.Decision.Reason!="available");
        var local=TimeZoneInfo.ConvertTime(now,zone).DateTime;
        int Available(Evaluation e)
        {
            int seconds=e.Decision.Remaining;
            var r=e.Current.Rule;
            if(r.Controls.Hours && !r.Has("hours","",now) &&
                r.Day(ledger.Day).Windows.FirstOrDefault(w=>w.Includes(local.Hour*60+local.Minute)) is {} window)
                seconds=Math.Min(seconds,window.SecondsToClose(now,zone));
            return seconds;
        }
        int left=Math.Min((int)Math.Ceiling((joint.Until-now).TotalSeconds),all.Min(Available));
        if(joint.Personal && denied==null)left=SharedDuration(policy,all,app,host,left);
        var restricted=all.SelectMany(x=>x.BlockedApps).Distinct().ToArray();
        var effective=Intersect(all.Select(x=>x.Effective).ToArray(),restricted,now);
        if(denied!=null || left==0)
            return me with {Effective=effective,BlockedApps=restricted,EndJoint=true,
                Decision=me.Decision with {Reason=denied?.Decision.Reason??"limit",Remaining=0},
                View=me.View with {Allowed=false,Explanation="Together ended. "+(denied?.View.Explanation??"Shared time used up.")}};
        int? guestRemaining=all.Skip(1).Select(e=>e.View.Categories.FirstOrDefault(c=>c.Id==e.View.Category)?.Remaining).Min();
        bool allowed=all.All(x=>x.View.Allowed);
        var why=allowed?"Together · "+(joint.Personal?"personal allowances":"joint allowance"):
            "Together · "+all.First(x=>!x.View.Allowed).View.Explanation;
        return me with {Effective=effective,Decision=me.Decision with {Remaining=left},BlockedApps=restricted,
            Exhausted=all.SelectMany(x=>x.Exhausted).Distinct().ToArray(),
            View=me.View with {Allowed=allowed,Explanation=why,GroupActivityRemaining=guestRemaining,
                Group=new(joint.Personal,left,joint.Members),Next=all.Select(a=>a.View.Next).Where(n=>n!=null).MinBy(n=>n!.At)}};
    }

    static Evaluation Single(Policy policy,string id,DateTimeOffset now,TimeZoneInfo zone,DayLedger ledger,
        ActivityTotals totals,string? app,string? host,Joint? joint,bool transitions)
    {
        var state=policy.Resolve(id,now,zone);
        var rule=state.Rule;
        var options=rule.Controls;
        var f=state.Plan.Features;
        var local=TimeZoneInfo.ConvertTime(now,zone).DateTime;
        int regular=ledger.Regular(id,ledger.Get(id,"physical"));
        var decision=rule.At(local,regular,now);
        int personal=decision.Remaining;
        var pool=Pool(policy,id,ledger);
        var together=Pool(policy,id,ledger,true);
        int left=options.Activity && options.DailyLimit?personal:int.MaxValue;
        string cause="Daily allowance used up";
        if(joint is {Personal:false})
        {
            left=together?.Remaining??0;
            cause="Joint allowance used up";
        }
        else if(pool!=null)
        {
            if(pool.Mode=="cap" && pool.Remaining<=left){left=pool.Remaining;cause=pool.Name+" has no time left";}
            if(pool.Mode=="extra" && left!=int.MaxValue){left+=pool.Remaining;cause="Personal and shared extra time used up";}
        }
        if(decision.Reason is "available" or "limit")
            decision=decision with {Reason=left==0?"limit":"available",
                Remaining=left==int.MaxValue?(joint==null?personal:86400):left};
        var active=f.Budgets && options.Activity;
        var credit=policy.Live?.Extra.GetValueOrDefault(id);
        var categories=active?state.Plan.Categories.Select(c=>
        {
            int minutes=state.CategoryMinutes(c);
            if(minutes>=0 && credit?.Date==ledger.Day)minutes=Math.Min(1440,minutes+credit.Minutes.GetValueOrDefault(c.Id));
            return new CategoryTime(c.Id,c.Name,ledger.Get(id,"category",c.Id),minutes,f.Exemptions && c.Exempt);
        }).ToArray():[];
        var depleted=categories.Where(c=>c.Remaining==0).Select(c=>c.Id).ToHashSet();
        var category=state.Classify(app??"",host);
        var exhausted=rule.ExhaustedDomains(totals.Sites);
        var effective=rule.ApplyBudgets(now,exhausted);
        var blocked=new HashSet<string>();
        if(options.Activity && options.AppLimits)
            foreach(var (name,n) in effective.Apps??[])
                if(totals.Apps.GetValueOrDefault(name)>=n*60)blocked.Add(name);
        bool categoryDenied=category!=null && depleted.Contains(category.Id);
        if(depleted.Count>0)
        {
            var stopped=state.Plan.Categories.Where(c=>depleted.Contains(c.Id)).ToArray();
            bool bySite=options.WebHistory && options.Websites && state.Plan.Categories.Any(c=>c.Sites.Length!=0);
            if(options.AppLimits)
            {
                blocked.UnionWith(stopped.SelectMany(c=>c.Apps).Where(name=>name!="chrome" || !bySite));
                if(categoryDenied && app is {Length:>0} && !Guard.ProtectedApps.Contains(app) &&
                    (app!="chrome" || !bySite))blocked.Add(app);
            }
            if(options.WebHistory && options.Websites)
            {
                // Intersect both domain trees at every boundary. This preserves
                // a permitted subdomain without overriding a more specific block.
                var assigned=state.Plan.Categories.SelectMany(c=>c.Sites).ToArray();
                bool Denied(string? domain)=>state.Classify("chrome",domain) is {} c && depleted.Contains(c.Id);
                bool closed=Denied(null);
                var boundaries=assigned.Concat(effective.Sites).Concat(effective.BlockedSites??[]).Distinct().ToArray();
                var approved=boundaries.Where(d=>!Denied(d) && effective.StandingAccess("site",d)).ToHashSet();
                var denied=boundaries.Where(d=>!approved.Contains(d)).ToArray();
                effective=effective with {Sites=[..approved],BlockedSites=denied,WebMode=closed?"approved":effective.WebMode};
                exhausted=exhausted.Union(denied.Where(Denied)).ToArray();
            }
        }
        var verdict=host==null?null:WebsiteReason(effective,host,exhausted,categoryDenied?
            categories.FirstOrDefault(c=>c.Id==category!.Id):null);
        bool siteBlocked=verdict!=null;
        bool appBlocked=app!=null && blocked.Contains(app);
        bool allowedNow=decision.Reason=="available" && !siteBlocked && !appBlocked;
        string explanation=decision.Reason switch
        {
            "paused"=>"Paused by a parent",
            "schedule"=>"Outside scheduled hours · "+rule.Day(ledger.Day).Describe(),
            "limit"=>cause+(categories.Any(c=>c.Exempt && c.Remaining!=0)?" · Exempt-only access requires verified restrictions.":""),
            _ when categoryDenied && (siteBlocked || appBlocked)=>category!.Name+" budget used up",
            _ when appBlocked=>$"{app} · {effective.Apps?.GetValueOrDefault(app!)??0} minute program limit",
            _ when siteBlocked=>verdict!,
            _ when host!=null && rule.Active(now).Any(g=>g.Kind=="site" && Rule.MatchesDomain(host,g.Target))=>"Temporary website access",
            _ when app!=null && rule.Has("app",app,now)=>"Temporary program access",
            _=>"Allowed by "+state.Name
        };
        var next=transitions?state.Plan.Next(now,zone,policy.Live?.Manual.GetValueOrDefault(id)):null;
        return new(state,effective,decision,new(state.Name,state.Source,next,regular,personal,categories,pool,together,joint?.Id,
            joint?.Until??(state.Source=="Temporary"?policy.Live?.Manual.GetValueOrDefault(id)?.Until:null),
            explanation,category?.Id,allowedNow),[..blocked],exhausted);
    }

    internal static string? WebsiteReason(Rule effective,string host,string[] exhausted,CategoryTime? stopped)
    {
        if(!effective.Controls.Websites || effective.StandingAccess("site",host))return null;
        if(stopped!=null)return stopped.Name+" budget used up";
        var matched=(effective.BlockedSites??[]).Where(d=>Rule.MatchesDomain(host,d)).MaxBy(d=>d.Length);
        if(matched==null)return "Only approved websites are available";
        return (exhausted.Contains(matched)?"Website time limit · ":"Blocked website · ")+matched;
    }

    // Test every boundary in both domain trees. Simply intersecting literal strings
    // would lose inherited subdomains or re-enable a more-specific denial.
    private static Rule Intersect(Rule[] rules,string[] restricted,DateTimeOffset now)
    {
        var root=rules[0];
        var web=rules.Where(r=>r.Controls.Websites).ToArray();
        var keys=web.SelectMany(r=>r.Sites.Concat(r.BlockedSites??[])).Distinct().ToArray();
        var sites=keys.Where(k=>web.All(r=>r.StandingAccess("site",k))).ToArray();
        var network=rules.Where(r=>r.Controls.InternetControl).ToArray();
        string[] available=network.Length==0?root.Network:network.Select(r=>r.Network).Aggregate((a,b)=>a.Intersect(b).ToArray());
        var apps=new Dictionary<string,int>(root.Apps??[]);
        foreach(var name in restricted)apps[name]=0;
        var blockStorage=rules.Any(r=>r.StorageBlocked(now));
        return root with {Sites=sites,BlockedSites=keys.Except(sites).ToArray(),WebMode=web.Any(r=>r.WebMode=="approved")?"approved":"blocked",
            Apps=apps,InternetApps=available,BlockStorage=blockStorage,AllowStorageUntil=null,ShareMode="off",
            Grants=root.Active(now).Where(g=>g.Kind switch {
                "chromeRecovery"=>rules.All(r=>!r.Controls.RequireChrome || r.Has(g.Kind,"",now)),
                "companionRecovery"=>rules.All(r=>!r.Controls.RequireCompanion || r.Has(g.Kind,"",now)),
                "app"=>!restricted.Contains(g.Target),
                "internet"=>available.Contains(g.Target),
                "site"=>web.All(r=>r.StandingAccess("site",g.Target)),
                _=>true
            }).ToArray(),
            Options=StrictOptions(root.Controls,rules.Select(r=>r.Controls).ToArray())};
    }
}

public sealed partial class History
{
    public ActivityTotals Totals(string id,DateOnly day,DayLedger ledger,IEnumerable<Slice>? pending=null)
    {
        var apps=Day(id,day).Apps.ToDictionary(x=>x.App,x=>x.Seconds);
        var sites=WebsiteSeconds(id,day);
        foreach(var slice in pending??[])
        {
            if(slice.Child!=id || slice.Day!=day)continue;
            apps[slice.App]=apps.GetValueOrDefault(slice.App)+slice.Seconds;
            if(slice.Page is {} p)sites[p.Page.Host]=sites.GetValueOrDefault(p.Page.Host)+slice.Seconds;
        }
        ledger.IncludeGuests(id,"guestApp",apps);
        ledger.IncludeGuests(id,"guestSite",sites);
        return new(apps,sites);
    }
}
