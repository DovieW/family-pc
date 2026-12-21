using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace FamilyPC;

public record AppState(int Remaining, HashSet<string> Restricted)
{
    public static AppState Calculate(Rule rule, Decision decision, Dictionary<string,int> seconds, bool enforce)
    {
        var blocked = new HashSet<string>();
        if (enforce && rule.Controls.Activity && rule.Controls.AppLimits && rule.Apps != null)
        {
            foreach (var (app, minutes) in rule.Apps)
                if (seconds.GetValueOrDefault(app) >= minutes * 60) blocked.Add(app);
        }
        return new(decision.Remaining, blocked);
    }
}

[SupportedOSPlatform("windows")]
public sealed class CompanionLink(Device device, Files files, ILogger<CompanionLink> log) : ServiceLoop(log)
{
    public BrowserActivity Browser { get; }=new();
    private readonly TimeZoneInfo zone=device.Zone();
    private readonly ConcurrentDictionary<string,bool> console=new();
    private readonly ConcurrentDictionary<string,bool> chromeOpen=new();
    public bool ChromeOpen(string id)=>chromeOpen.GetValueOrDefault(id);
    private readonly ConcurrentDictionary<string,(DateTimeOffset At, string? App, bool ShareReady, bool Playing)> reports = new();
    private readonly ConcurrentDictionary<string, (AppState Limits, Rule Rule, Decision Decision,BudgetSnapshot? Budget,Evaluation? Evaluation,Policy? Policy,Letter? Message)> rules = new();

    public (bool Online, string? App, bool ShareReady) Recent(string id, DateTimeOffset time) =>
        reports.TryGetValue(id, out var result) && (time - result.At).TotalSeconds is >= -1 and <= 8
        ? (true, result.App, result.ShareReady) : (false, null, false);

    public bool Playing(string id,DateTimeOffset now)=>reports.TryGetValue(id,out var sample) && sample.Playing &&
        (now-sample.At).TotalSeconds is >=0 and <=6;
    public void Set(string id, AppState state, Rule rule, Decision decision, bool unlocked=false,BudgetSnapshot? budget=null,Evaluation? evaluation=null,Policy? policy=null)
    {
        var message=unlocked && evaluation?.Current.Plan.Features.Messages==true?
            files.History.Letters(id).FirstOrDefault(m=>m.Read==null):null;
        rules[id]=(state,rule,decision,unlocked?budget:null,evaluation,policy,message);
        console[id]=unlocked;
        if(!unlocked)Browser.Clear(id);
    }

    private ChildReply Handle(Child child, ChildMessage message)
    {
        string? app = null;
        if (!string.IsNullOrWhiteSpace(message.Program))
        {
            try { app = Guard.App(message.Program); }
            catch (InvalidDataException) { }
        }
        var now = DateTimeOffset.UtcNow;
        if (!rules.TryGetValue(child.Id, out var status)) return new(0,false,"Starting up.", Activity:false, Limited:false);
        var (limits, rule, decision, _,evaluation,policy,letter) = status;
        bool CanAsk(string kind)=>(kind!="together" || policy?.Live?.Joint==null || policy.Live.Joint.Until<=now) &&
            (evaluation?.Current.CanAsk(kind)??rule.Controls.CanAsk(kind));
        MyFamily? Family()
        {
            if(evaluation==null || policy?.Family==null)return null;
            var plan=evaluation.Current.Plan;
            var features=plan.Features;
            var group=policy.Plan.Pool(child.Id,true);
            Choice[] siblings=features.Together && group!=null?device.Children.Where(c=>c.Id!=child.Id &&
                BudgetEngine.CanJoin(policy,child.Id,c.Id))
                .Select(c=>new Choice(c.Id,c.Name)).ToArray():[];
            return new(evaluation.View,features,features.Profiles?plan.Profiles.Select(p=>new Choice(p.Id,p.Name)).ToArray():[],
                siblings,features.Messages?files.History.Letters(child.Id):[],features.Wishlist?files.History.Wishes(child.Id):[],
                ChildPlan.Requests.Where(CanAsk).ToArray());
        }
        if (!rule.Controls.Activity) app = null;
        chromeOpen[child.Id]=message.ChromeOpen;
        reports[child.Id] = (now, app, message.ShareReady,app!=null && message.Playing);
        string? feedback = null;
        if (message.Kind != null)
        {
            try
            {
                if(files.Activating) feedback="Updating Family PC. Please try again in a moment.";
                else if(message.Kind is "read" or "unwish" or "wish-app" or "wish-game" or "wish-site")
                    feedback=files.History.ChildAction(child.Id,files.LoadPolicy(device).Plan.For(child.Id).Features,message.Kind,message.Value,now);
                else if (!CanAsk(message.Kind)) feedback = "Your family turned off this kind of request.";
                else if (message.Kind == "remind" && !files.History.Requests(child.Id,rule.Answers,now,zone)
                    .Any(w => w.Id == message.Value && w.Status == "pending" && CanAsk(w.Kind)))
                    feedback = "Select a pending request you can remind a parent about.";
                else feedback = files.History.Submit(child.Id, message.Kind, message.Value, now,zone:zone,latest:()=>files.LoadPolicy(device),explanation:message.Explanation);
            }
            catch (InvalidDataException e) { feedback = e.Message; }
        }
        var local=TimeZoneInfo.ConvertTime(now,zone).DateTime;
        var day=DateOnly.FromDateTime(local);
        var panel = message.Panel ? new ChildView(child.Name, device.Enforce, decision.Reason, limits.Remaining,
            decision.Plan.Start, decision.Plan.End, rule.WebMode, rule.Sites, rule.BlockedSites ?? [],
            rule.Apps ?? [], rule.StorageBlocked(now), limits.Restricted.ToArray(), files.History.Requests(child.Id,rule.Answers,now,zone)
                .Select(w=>w.ForDisplay(evaluation?.Current.Plan??ChildPlan.Empty,device)).ToArray(),decision.Budget,rule.Controls,
            rule.NextHours(local,decision.Remaining),rule.Active(now),rule.Network,rule.DomainLimits,
            message.Before!=null?files.History.Timeline(child.Id,zone,before:message.Before,requestsOnly:true,size:25):null,
            rule.Day(day).Describe(),rule.AllowStorageUntil>now?rule.AllowStorageUntil:null,
            rule.Apps?.Count>0?files.History.Day(child.Id,day).Apps.ToDictionary(x=>x.App,x=>x.Seconds):null,
            rule.DomainLimits.Count>0?files.History.WebsiteSeconds(child.Id,day):null,Family()) : null;
        return new(limits.Remaining, app != null && limits.Restricted.Contains(app), feedback, panel,
            rule.Paused || (device.Enforce && decision.Reason != "available") ? "off" : rule.ShareMode,
            rule.Controls.Activity, evaluation?.View.Limited(rule.Controls)??(rule.Controls.Activity && rule.Controls.DailyLimit), CanAsk("app"),
            rule.Controls.Activity && rule.Controls.Accounting=="playback",letter);
    }

    protected override async Task RunLoop(CancellationToken token)
    {
        // Do not leave one child disconnected forever behind healthy siblings.
        using var group=CancellationTokenSource.CreateLinkedTokenSource(token);
        var listeners=device.Children.Select(c=>Listen(c,group.Token)).ToArray();
        await Task.WhenAny(listeners);
        await group.CancelAsync();
        await Task.WhenAll(listeners);
    }

    private async Task Listen(Child child, CancellationToken token)
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(child.Sid),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = NamedPipeServerStreamAcl.Create("FamilyPC-" + child.Sid, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 512, 512, security);
                await server.WaitForConnectionAsync(token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var buffer = new byte[ChromeRequests.MaxInput + 2];
                int count = 0;
                while (count < buffer.Length)
                {
                    int n = await server.ReadAsync(buffer.AsMemory(count), timeout.Token);
                    if (n == 0) break;
                    count += n;
                    if (buffer[count-1] == 10) break;
                }
                if (count <= 1 || buffer[count-1] != 10) continue;
                string output;
                if (buffer[0] == ChromeRequests.Prefix)
                {
                    // A popup must never refresh the PC companion heartbeat or
                    // replace its foreground app or screen-sharing permission.
                    if (!rules.TryGetValue(child.Id, out var status)) continue;
                    // Reporting must reconnect before a candidate can pass its
                    // health gate. Keep popup decisions blocked during activation.
                    if (files.Activating && ChromeRequests.Parse(buffer.AsSpan(1,count-2)).Signal==null) continue;
                    var now=DateTimeOffset.UtcNow;
                    bool foreground=console.GetValueOrDefault(child.Id) && Recent(child.Id,now).App=="chrome";
                    var answer = ChromeRequests.Handle(buffer.AsSpan(1,count-2), files.History, child,
                        device.Enforce, status.Rule, status.Decision,now,Browser,foreground,zone,latest:()=>files.LoadPolicy(device),budget:status.Budget,evaluation:status.Evaluation);
                    output = JsonSerializer.Serialize(answer, ChromeRequests.Json);
                }
                else if (buffer[0] == (byte)'{')
                {
                    var message = JsonSerializer.Deserialize<ChildMessage>(buffer.AsSpan(0,count-1), Files.Json);
                    if (message == null) continue;
                    output = JsonSerializer.Serialize(Handle(child,message));
                }
                else
                {
                    var result = Handle(child,new ChildMessage(Encoding.UTF8.GetString(buffer,0,count-1)));
                    output = (result.Minimize ? "limit|" : "ok|") + Math.Ceiling(result.Remaining/60.0);
                }
                await server.WriteAsync(Encoding.UTF8.GetBytes(output + "\n"), timeout.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (JsonException) { }
            catch (InvalidDataException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                log.LogWarning("Companion connection unavailable");
                await Task.Delay(1000,token);
            }
        }
    }
}
