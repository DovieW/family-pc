namespace FamilyPC;

public record Scenario(DateOnly Date,string Time,string? App=null,string? Site=null,int? Used=null,
    Dictionary<string,int>? Categories=null,FamilyPlan? Draft=null,int? AppMinutes=null,int? SiteMinutes=null,
    int? PoolUsed=null,ProfileSettings? Everyday=null,string? Profile=null,string? Access=null);
public record Simulation(Decision Decision,TimeView View,string[] BlockedApps,string[] StoppedSites,string[] Notes,bool Limited,bool CanAddTime);
public record FamilyDetail(ChildPlan Plan,TimeView Time,Letter[] Letters,Desired[] Wishes,Edit[] Edits);

public sealed partial class Control
{
    public Simulation Simulate(string id,Scenario input)
    {
        var policy=files.LoadPolicy(device);
        Guard.That(policy.Rules.ContainsKey(id),"Choose a child.");
        Guard.That(policy.Plan.For(id).Features.Simulator,
            "Enable the rule simulator first.");
        if(input.Draft!=null)policy=policy with {Family=input.Draft};
        if(input.Everyday!=null)policy.Rules[id]=input.Everyday.Apply(policy.Rules[id]);
        policy.Validate(device);
        var date=input.Date;
        Guard.That(date.Year is >=1900 and <9999,"Check the date.");
        var local=date.ToDateTime(TimeOnly.MinValue).AddMinutes(TimeWindow.Minute(input.Time));
        Guard.That(!zone.IsInvalidTime(local),"This hour does not exist in the PC time zone.");
        DateTimeOffset at=TimeZoneInfo.ConvertTimeToUtc(local,zone);
        var now=clock.GetUtcNow();
        var today=DateOnly.FromDateTime(device.LocalTime(now));
        var usage=files.LoadUsage();
        var ledger=files.History.Ledger(date,usage);
        Guard.That(input.Access is null or "activity" or "internet" or "usb","Choose an access type.");
        bool internet=input.Access=="internet",storage=input.Access=="usb";
        var site=storage || internet || string.IsNullOrWhiteSpace(input.Site)?null:Guard.Domain(input.Site);
        var app=storage?null:site!=null?"chrome":string.IsNullOrWhiteSpace(input.App)?null:Guard.App(input.App);
        Guard.That(!internet || app!=null,"Enter the name of a program to check its internet access.");
        static int Seconds(int minutes)
        {
            Guard.That(minutes is >=0 and <=1440,"Use between 0 and 1,440 minutes.");
            return minutes*60;
        }
        if(date!=today)
        {
            foreach(var child in device.Children)
            {
                ledger.Set(child.Id,"physical","",files.History.Day(child.Id,date).Hours.Sum());
                policy.Rules[child.Id]=policy.Rules[child.Id] with {Grants=null,AllowStorageUntil=null};
            }
            policy=policy with {Live=null};
        }
        if(input.Profile is {} forced)
        {
            Guard.That(policy.Plan.For(id).Features.Profiles && policy.Plan.For(id).Profiles.Any(p=>p.Id==forced),"Choose a saved or draft profile.");
            var runtime=policy.Runtime;
            runtime.Manual[id]=new(forced,at.AddHours(1));
            policy=policy with {Live=runtime};
        }
        if(input.Used.HasValue)
        {
            ledger.Set(id,"physical","",Seconds(input.Used.Value));
            ledger.Set(id,"offset","",0);
        }
        var plan=policy.Plan.For(id);
        foreach(var (key,value) in input.Categories??[])
        {
            Guard.That(plan.Categories.Any(c=>c.Id==key),"Choose an existing category.");
            ledger.Set(id,"category",key,Seconds(value));
        }
        if(input.PoolUsed.HasValue && policy.Plan.Pool(id) is {} group)
            ledger.Set(id,"pool",group.Id,Seconds(input.PoolUsed.Value));
        ActivityTotals Totals(string child)
        {
            var result=files.History.Totals(child,date,ledger);
            if(child==id)
            {
                if(input.AppMinutes.HasValue && app!=null)result.Apps[app]=Seconds(input.AppMinutes.Value);
                if(input.SiteMinutes.HasValue && site!=null)result.Sites[site]=Seconds(input.SiteMinutes.Value);
            }
            return result;
        }
        var result=BudgetEngine.Evaluate(policy,id,at,zone,ledger,Totals,app,site);
        List<string> notes=["Uses the selected day's totals unless you replace them. All times use the PC clock."];
        if(date!=today)notes.Add("Temporary permissions and active sessions are excluded outside today.");
        if(zone.IsAmbiguousTime(local))notes.Add("This hour occurs twice. Showing standard time.");
        if(!device.Enforce)notes.Add("Preview only. Enforcement is off.");
        var effective=result.Effective;
        var options=effective.Controls;
        var view=result.View;
        if(site!=null && !options.WebHistory)notes.Add("Site recording is off. Domain budgets cannot be measured.");
        if(site!=null && !options.Websites)notes.Add("Website controls are off.");
        if(app!=null && !options.AppLimits)notes.Add("Program time limits are off.");
        if(plan.Features.Budgets && !options.Activity)notes.Add("Activity recording is off. Time budgets are inactive.");
        if(!options.Activity && options.DailyLimit)notes.Add("Activity recording is needed for the daily limit.");
        if(result.Decision.Reason=="limit" && result.OfflineCandidates().Length!=0)
            notes.Add("Only the PC can verify an offline workspace at cutoff. This preview assumes the session locks.");
        if(internet || site!=null && options.InternetControl)
        {
            if(options.InternetControl)
            {
                notes.Add("Internet access also requires a locally reviewed executable and active Windows filtering.");
                if(view.Allowed && !effective.Network.Contains(app!))
                    view=view with {Allowed=false,Explanation=(view.Session!=null?"Together · ":"")+app+" is outside the internet allowlist"};
                else if(view.Allowed && internet)
                    view=view with {Explanation=effective.Has("internet",app!,at)?"Temporary internet access":app+" is on the internet allowlist"};
            }
            else if(view.Allowed)view=view with {Explanation="Program internet controls are off"};
        }
        if(storage && view.Allowed)
        {
            bool blocked=effective.StorageBlocked(at);
            view=view with {Allowed=!blocked,Explanation=(view.Session!=null?"Together · ":"")+
                (blocked?"USB storage is blocked":effective.AllowStorageUntil>at?"Temporary USB storage access":"USB storage is allowed")};
            notes.Add("This checks removable storage rules. Other USB devices are unaffected.");
        }
        if(view.Session!=null)notes.Add("Together uses the strictest rules of everyone present.");
        return new(result.Decision,view,result.BlockedApps,result.Exhausted,[..notes],
            view.Limited(options),result.PersonalTopUpUseful && options is {DailyLimit:true,Activity:true});
    }

    public FamilyDetail Detail(string id)
    {
        var policy=files.LoadPolicy(device);
        Guard.That(policy.Rules.ContainsKey(id),"Choose a child.");
        var plan=policy.Plan.For(id);
        var history=files.History;
        var now=clock.GetUtcNow();
        var usage=files.LoadUsage();
        var day=DateOnly.FromDateTime(device.LocalTime(now));
        var ledger=history.Ledger(day,usage);
        var reading=usage.Now.GetValueOrDefault(id);
        var result=BudgetEngine.Evaluate(policy,id,now,zone,ledger,k=>history.Totals(k,day,ledger),
            reading?.App,reading?.Coverage?.Domain);
        result=result.Offline(reading?.App,!demo && usage.Revision==policy.Revision &&
            (now-usage.Updated).TotalSeconds is >=0 and <=35 && reading?.Coverage?.Launch==Protection.OfflineOnly);
        return new(plan,result.View,plan.Features.Messages?history.Letters(id):[],
            plan.Features.Wishlist?history.Wishes(id):[],history.Edits());
    }

    public void Message(string id,string? body,string actor="Windows administrator")
    {
        files.CheckReady();
        var policy=files.LoadPolicy(device);
        Guard.That(policy.Plan.For(id).Features.Messages,"Messages are off.");
        files.History.Send(id,actor,body,clock.GetUtcNow());
    }

    private Policy ChangeFamily(Policy policy,string id,Change input,DateTimeOffset now,DateOnly date)
    {
        var live=policy.Runtime;
        var plan=policy.Plan;
        var child=plan.For(id);
        var key=input.Key??"";
        DateTimeOffset Until()=>Grant.Expiration(now,zone,input.Duration,input.Minutes);
        switch(input.Action)
        {
            case "family":
                if(input.Family==null)throw new InvalidDataException("Missing family settings.");
                return ReplaceFamily(policy,input.Family);
            case "activate":
                if(key.Length==0)live.Manual.Remove(id);
                else
                {
                    Guard.That(child.Features.Profiles && child.Profiles.Any(p=>p.Id==key),"Choose an enabled profile.");
                    live.Manual[id]=new(key,Until());
                }
                break;
            case "credit":
                Guard.That(child.Features.Budgets && policy.Rules[id].Controls.Activity && child.Categories.Any(c=>c.Id==key) &&
                    input.Minutes is >=1 and <=1440,"Choose an active category and 1–1,440 extra minutes.");
                var credited=child.Categories.Single(c=>c.Id==key);
                Guard.That(credited.Minutes>=0 || child.Features.Profiles && child.Profiles.Any(p=>p.Limits?.TryGetValue(key,out int cap)==true && cap>=0),
                    "This activity is already unlimited in every enabled profile.");
                if(!live.Extra.TryGetValue(id,out var credit) || credit.Date!=date)live.Extra[id]=credit=new(date,[]);
                credit.Minutes[key]=Math.Min(1440,credit.Minutes.GetValueOrDefault(key)+input.Minutes!.Value);
                break;
            case "joint":
                Guard.That(live.Joint==null || live.Joint.Until<=now,"End the current session first.");
                var pool=plan.Pool(id,true)??throw new InvalidDataException("Choose a together group first.");
                var members=(input.Members??[]).Prepend(id).Distinct().Order().ToArray();
                Guard.That(members.Length>=2 && members.All(k=>BudgetEngine.CanJoin(policy,id,k)),
                    "Choose members of the same group with activity enabled. Website budgets require history on the host.");
                var end=Until();
                var midnight=Grant.Expiration(now,zone,"today",null);
                var joint=new Joint(Guid.NewGuid().ToString("N"),pool.Id,id,members,input.Personal??false,now,end>midnight?midnight:end);
                var usage=files.LoadUsage();
                var ledger=files.History.Ledger(date,usage);
                var candidate=policy with {Live=live with {Joint=joint}};
                var evaluation=BudgetEngine.Evaluate(candidate,id,now,zone,ledger,k=>files.History.Totals(k,date,ledger));
                Guard.That(evaluation.View.Session!=null && !evaluation.EndJoint,
                    "Check everyone’s pause, hours and allowances. A website budget also needs website history on the host.");
                Guard.That(demo || usage.Now.GetValueOrDefault(id)?.State is "active" or "idle","Sign into the host account first.");
                live=candidate.Runtime;
                break;
            case "endJoint":
                Guard.That(live.Joint?.Id==key && live.Joint.Host==id,"The session has already changed.");
                live=live with {Joint=null};
                break;
            case "restore":
                var selected=files.History.ReviewEdit(input.Edit??0,policy,input.Paths).Settings;
                var restored=selected.Merge(policy,device);
                return ReplaceFamily(restored,restored.Plan);
            default:throw new InvalidDataException("Unknown family action.");
        }
        return policy with {Live=live};
    }

    private static Policy ReplaceFamily(Policy policy,FamilyPlan plan)
    {
        var live=policy.Live;
        var next=policy with {Family=plan};
        plan.Validate(next);
        foreach(var (child,rule) in next.Rules)
            if(rule.AllowStorageUntil!=null && !rule.BlockStorage && !plan.For(child).RestrictsStorage)
                next.Rules[child]=rule with {AllowStorageUntil=null};
        if(live==null)return next;
        foreach(var (id,active) in live.Manual.ToArray())
            if(!plan.For(id).Features.Profiles || !plan.For(id).Profiles.Any(p=>p.Id==active.Profile))live.Manual.Remove(id);
        if(live.Joint is {} joint && BudgetEngine.Session(next,joint.Host,joint.Start)==null)
            live=live with {Joint=null};
        return next with {Live=live};
    }
}
