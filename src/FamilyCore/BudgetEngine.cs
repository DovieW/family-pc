namespace FamilyPC;

public sealed record CategoryTime(string Id,string Name,int Used,int Minutes,bool Exempt)
{
    public int? Remaining=>Minutes<0?null:Math.Max(0,Minutes*60-Used);
}
public sealed record PoolTime(string Id,string Name,string Mode,int Used,int Remaining,int Reserved,int Flexible);
public sealed record TimeView(string Profile,string Source,Transition? Next,int Regular,int Personal,
    CategoryTime[] Categories,PoolTime? Pool,PoolTime? Together,string? Session,DateTimeOffset? Until,
    string Explanation,string? Category=null,bool Allowed=true,bool ExemptOnly=false)
{
    public bool Limited(ChildOptions options)=>options.Activity &&
        (options.DailyLimit || Pool?.Mode=="cap" || Session!=null);
}
public sealed record ActivityTotals(Dictionary<string,int> Apps,Dictionary<string,int> Sites);
public sealed record Evaluation(Resolved Current,Rule Effective,Decision Decision,TimeView View,
    string[] BlockedApps,string[] Exhausted,bool EndJoint=false)
{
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
        return new(pool.Id,pool.Name,pool.Mode,used,Math.Max(0,Math.Min(pool.Minutes*60-used,reserved+flexible)),reserved,flexible);
    }

    public static Evaluation Evaluate(Policy policy,string id,DateTimeOffset now,TimeZoneInfo zone,DayLedger ledger,
        Func<string,ActivityTotals> totals,string? app=null,string? host=null,bool transitions=true)
    {
        var joint=Session(policy,id,now);
        var me=Single(policy,id,now,zone,ledger,totals(id),app,host,joint,transitions);
        if(joint==null)return me;
        var all=joint.Members.Where(member=>member!=id).Select(member=>
            Single(policy,member,now,zone,ledger,totals(member),app,host,joint,transitions)).Prepend(me).ToArray();
        var denied=all.FirstOrDefault(s=>s.Decision.Reason!="available");
        if(denied!=null)
        {
            var solo=Single(policy,id,now,zone,ledger,totals(id),app,host,null,transitions);
            return solo with {EndJoint=true,View=solo.View with {Explanation="Together ended. "+denied.View.Explanation}};
        }
        int left=Math.Min((int)Math.Ceiling((joint.Until-now).TotalSeconds),all.Min(x=>x.Decision.Remaining));
        var restricted=all.SelectMany(x=>x.BlockedApps).Distinct().ToArray();
        var effective=Intersect(all.Select(x=>x.Effective).ToArray(),restricted,now);
        bool allowed=all.All(x=>x.View.Allowed);
        var why=allowed?"Together · "+(joint.Personal?"personal allowances":"joint allowance"):
            "Together · "+all.First(x=>!x.View.Allowed).View.Explanation;
        return me with {Effective=effective,Decision=me.Decision with {Remaining=left},BlockedApps=restricted,
            Exhausted=all.SelectMany(x=>x.Exhausted).Distinct().ToArray(),
            View=me.View with {Allowed=allowed,Explanation=why,Next=all.Select(a=>a.View.Next).Where(n=>n!=null).MinBy(n=>n!.At)}};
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
            int minutes=state.Profile?.Limits?.GetValueOrDefault(c.Id,c.Minutes)??c.Minutes;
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
            Options=root.Controls with {Websites=web.Length>0,InternetControl=network.Length>0,
                AppLimits=rules.Any(r=>r.Controls.AppLimits),BlockIncognito=rules.Any(r=>r.Controls.BlockIncognito),
                BlockGuest=rules.Any(r=>r.Controls.BlockGuest),ProgramControl=rules.Any(r=>r.Controls.ProgramControl)}};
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
