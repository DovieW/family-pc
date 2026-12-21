using System.Text.Json;

namespace FamilyPC;

// Browser requests have no caller-supplied user ID, program name or screen-sharing state.
public sealed record ChromeRequest(string Action, string? Value = null, BrowserSignal? Signal=null,string? Explanation=null);
public sealed record ChromeWish(string Id, string Kind, string Target, string Status,
    int Reminders, int WaitSeconds,string? Note=null,string? Label=null,string? Explanation=null);
public sealed record ChromeOptions(bool Enabled, bool Time, bool Site, bool Reminders, bool HasLimit);
public sealed record ChromeCategory(string Id,string Name,int? Remaining,string[] Sites,bool Fallback);
public sealed record ChromeFamily(string? Profile,Choice[] Profiles,ChromeCategory[] Categories,bool AskCategory,bool Explain);
public sealed record ChromeStatus(string Name, bool Enforce, string Reason, int Remaining,
    string WebMode, string[] Approved, string[] Blocked, ChromeWish[] Requests, string? Feedback, ChromeOptions Options,ReportingMode? Reporting=null,ChromeFamily? Family=null);

public static class ChromeRequests
{
    public const byte Prefix = (byte)'@';
    public const int MaxInput = 48 * 1024;
    public static readonly JsonSerializerOptions Json = new(Files.Json)
    {
        PropertyNameCaseInsensitive = false, WriteIndented = false, MaxDepth = 8
    };

    public static ChromeRequest Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length is < 1 or > MaxInput) throw new InvalidDataException();
        var request = JsonSerializer.Deserialize<ChromeRequest>(data, Json) ?? throw new InvalidDataException();
        if(request.Signal!=null)
        {
            Guard.That(request.Action=="report" && request.Value==null && request.Explanation==null,"Invalid reporting message.");
            request.Signal.Validate();
            return request;
        }
        Guard.That(data.Length<=(request.Explanation==null?1024:2048),"Oversized request.");
        if(request.Explanation is {} reason)
            Guard.That(request.Action is "time" or "site" or "profile" or "category" && reason.Length<=200 &&
                !reason.Any(char.IsControl),"Check your request reason.");
        if(request.Action is "profile" or "category")
        {
            ChildPlan.CheckId(request.Value??"");
            return request;
        }
        return request.Action switch
        {
            "status" or "time" when request.Value == null => request,
            "site" => request with { Value=Guard.Domain(request.Value ?? "") },
            "remind" when Guid.TryParseExact(request.Value, "N", out _) => request,
            _ => throw new InvalidDataException("Unknown browser request.")
        };
    }

    public static ChromeStatus Handle(ReadOnlySpan<byte> data, History history, Child child, bool enforce,
        Rule rule, Decision decision, DateTimeOffset now,
        BrowserActivity? activity=null,bool foreground=false,TimeZoneInfo? zone=null,Func<Policy>? latest=null,BudgetSnapshot? budget=null,Evaluation? evaluation=null)
    {
        var request = Parse(data);
        var controls = rule.Controls;
        bool CanAsk(string kind)=>evaluation?.Current.CanAsk(kind)??controls.CanAsk(kind);
        var options = new ChromeOptions(controls.ChromeRequests && controls.Requests,
            CanAsk("time"), CanAsk("site"), CanAsk("remind"),
            evaluation?.View.Limited(controls)??(controls.Activity && controls.DailyLimit));
        var mode=ReportingMode.From(controls);
        if(request.Signal!=null)
        {
            if(activity==null || zone==null)throw new InvalidDataException("Reporting unavailable.");
            activity.Accept(child.Id,controls,request.Signal,now,foreground,history,zone,evaluation);
            if(!request.Signal.Probe && enforce && request.Signal.Source!=null && mode.Level!="off" &&
                controls.Websites && (controls.SiteLimits || budget?.Categories==true))
                mode=mode with {Budget=budget?.Read(now,zone)};
        }
        if (!options.Enabled || request.Signal!=null)
            return new("", false, "off", 0, "off", [], [], [], "Chrome requests are off.", new(false,false,false,false,false),mode);
        rule=evaluation?.Effective??rule.Effective(now);
        Wish[] Inbox() => history.Requests(child.Id, rule.Answers,now,zone)
            .Where(w => w.Kind is "site" or "time" || evaluation!=null && w.Kind is "profile" or "category").ToArray();

        if (request.Action == "remind" && !Inbox().Any(w => w.Id == request.Value && w.Status == "pending" && CanAsk(w.Kind)))
            throw new InvalidDataException("Request is no longer pending.");

        var state=evaluation?.Current;
        var features=state?.Plan.Features;
        var family=state!=null && features!=null && (features.Profiles || features.Budgets || features.Explanations)
            ?new ChromeFamily(features.Profiles?state.Name:null,
                CanAsk("profile")?state.Plan.Profiles.Select(p=>new Choice(p.Id,p.Name)).ToArray():[],
                evaluation!.View.Categories.Where(c=>c.Remaining!=null || controls.WebHistory).Select(c=>
                    new ChromeCategory(c.Id,c.Name,c.Remaining,
                        controls.WebHistory && controls.Websites?state.Plan.Categories.First(d=>d.Id==c.Id).Sites:[],
                        controls.WebHistory && controls.Websites && state.Classify("chrome",null)?.Id==c.Id)).ToArray(),
                CanAsk("category"),features.Explanations):null;
        string? feedback = request.Action == "status" ? null :
            !CanAsk(request.Action) || request.Explanation!=null && family?.Explain!=true ?
                "Your family turned off this kind of request." :
            history.Submit(child.Id, request.Action, request.Value, now,zone:zone,latest:latest,explanation:request.Explanation);
        var wishes = Inbox().Select(w => new ChromeWish(w.Id, w.Kind, w.Target, w.Status, w.Reminders,
            Math.Clamp((int)Math.Ceiling((w.Updated.AddMinutes(15) - now).TotalSeconds), 0, 900),w.Note,
            w.Kind=="profile"?state?.Plan.Profiles.FirstOrDefault(p=>p.Id==w.Target)?.Name:
            w.Kind=="category"?state?.Plan.Categories.FirstOrDefault(c=>c.Id==w.Target)?.Name:null,w.Explanation)).ToArray();
        return new(child.Name, enforce, decision.Reason, options.HasLimit ? decision.Remaining : 0,
            options.Site ? rule.WebMode : "off",
            options.Site ? rule.Sites : [], options.Site ? rule.BlockedSites ?? [] : [], wishes, feedback, options,mode,family);
    }
}
