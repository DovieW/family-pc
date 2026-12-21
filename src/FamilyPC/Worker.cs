using System.Runtime.Versioning;

namespace FamilyPC;

[SupportedOSPlatform("windows")]
public sealed class Worker(Device device, Files files, CompanionLink link, AccessEngine access, ILogger<Worker> log) : ServiceLoop(log)
{
    protected override async Task RunLoop(CancellationToken cancellationToken)
    {
        var zone = device.Zone();
        var usage = files.LoadUsage();
        files.History.Save(usage, [], DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime));
        int answeredRevision = 0;
        List<Slice> pending = [];
        var meter = new Meter(usage, zone,files.History);
        var controller=new Control(device,files,TimeProvider.System,false);
        var policy = files.LoadPolicy(device);
        var healthSampler=new HealthSampler((settings,first)=>
            Task.Run(()=>Health.Inspect(files,settings,first,cancellationToken),cancellationToken));
        var priorHealth=usage.Health;
        ComputerOptions? lastChecks=null;
        var prior = new Dictionary<string, Reading>();
        var notified = new Dictionary<string,(int Session,bool Websites,bool Details)>();
        var lastDenied=new Dictionary<string,string?>();
        var warnings=device.Children.ToDictionary(c=>c.Id,_=>new Warnings());
        var profileNames=new Dictionary<string,string>();
        var digestDay=new Dictionary<string,DateOnly>();
        var recoveries=device.Children.ToDictionary(c=>c.Id,_=>new Recovery());
        var locks=device.Children.ToDictionary(c=>c.Id,_=>new SessionWatch());
        var cutoffs=device.Children.ToDictionary(c=>c.Id,_=>new DayCutoff());
        DateTimeOffset? nextExpiration=null;
        var lastDay=DateOnly.MinValue;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            var now = DateTimeOffset.UtcNow;
            var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
            var readings = new Dictionary<string, Reading>();
            var date = DateOnly.FromDateTime(local);
            bool newDay=lastDay!=date;
            if(newDay)lastDay=date;
            try
            {
                // Retain the last valid policy if the controller is temporarily unavailable.
                policy = files.LoadPolicy(device);
            }
            catch (Exception e) { log.LogError(e, "Invalid policy. Keeping last known rules."); }
            if(lastChecks!=policy.Checks)
            {
                usage=usage with {Health=new(){{"PC diagnostics","Checking this PC…"}}};
                lastChecks=policy.Checks;
            }
            if(healthSampler.Poll(now,policy.Checks) is {} health)
            {
                foreach(var (key,status) in health)
                {
                    bool issue=status.StartsWith("Check ·",StringComparison.Ordinal);
                    bool previous=priorHealth?.GetValueOrDefault(key)?.StartsWith("Check ·",StringComparison.Ordinal)==true;
                    if(issue!=previous)
                        files.History.Event("",issue?"alert":"recovered","computer",key,now);
                }
                usage = usage with { Health = health };
                priorHealth=health;
            }
            if (policy.Revision!=answeredRevision || nextExpiration<=now)
            {
                files.History.ObservePermissions(policy,now,zone);
                nextExpiration=policy.Rules.Values.SelectMany(r=>r.Active(now).Select(g=>(DateTimeOffset?)g.Until)
                    .Append(r.AllowStorageUntil)).Where(t=>t>now).Min();
            }
            if (policy.Revision != answeredRevision)
            {
                files.History.RecordAnswers(policy);
                answeredRevision = policy.Revision;
            }
            if(newDay)files.History.ExpireTimeRequests(now,zone);
            ConsoleSession? session = null;
            bool failed = false;
            try { session = ConsoleSession.Read(); }
            catch (Exception e) { failed = true; log.LogError(e, "Cannot read console state"); }
            var intents=new List<AccessIntent>();
            var ledger=meter.Ledger(date);
            foreach (var child in device.Children)
            {
                var signedIn = session?.Sid == child.Sid;
                var state = failed ? "unknown" : signedIn ? session!.State : "away";
                var resolved=policy.Resolve(child.Id,now,zone);
                var rule=resolved.Rule;
                var features=resolved.Plan.Features;
                if(features.Digest && digestDay.GetValueOrDefault(child.Id)!=date)
                {
                    files.History.Weekly(child.Id,date,now);
                    digestDay[child.Id]=date;
                }
                if(features.Profiles && profileNames.GetValueOrDefault(child.Id)!=resolved.Id)
                {
                    if(features.Timeline && profileNames.ContainsKey(child.Id))files.History.Event(child.Id,"profile","profile",resolved.Name,now);
                    profileNames[child.Id]=resolved.Id;
                }
                var (connected, app, shareReady) = link.Recent(child.Id, now);
                var together=BudgetEngine.Session(policy,child.Id,now);
                var options=BudgetEngine.Monitoring(policy,child.Id,together);
                bool unlocked=state is "active" or "idle";
                var report=link.Browser.Read(child.Id);
                bool profileTabs=features.Budgets || features.Profiles || together!=null;
                bool cutoffFailed=device.Enforce && unlocked && options is {Websites:true,Activity:true,WebHistory:true} &&
                    (profileTabs || options.SiteLimits && rule.DomainLimits.Count!=0) && link.Browser.CutoffFailed(child.Id,now);
                bool reporting=report?.Reporting(now,app=="chrome" && ReportingMode.NeedsFocus(options))==true;
                bool compatible=!profileTabs || !options.WebHistory || report?.SupportsProfiles==true;
                bool chromeOpen=link.ChromeOpen(child.Id) || app=="chrome";
                bool playing=unlocked && connected && (app=="chrome" ? reporting && report!.Playing : link.Playing(child.Id,now));
                bool measuring=unlocked && (rule with {Options=options}).Chargeable(TimeSpan.FromTicks(session!.IdleTicks),playing);
                if (unlocked && options.Activity) state=measuring?"active":"idle";
                var page=options.WebHistory && measuring && reporting && app=="chrome" ? report!.Page:null;
                if(!options.FullHistory && page!=null) page=page with {Page=new(page.Page.Host,null,null)};
                if (!measuring) app = null;
                int used = meter.Sample(child.Id,now,measuring ? session!.Id : null,app,pending,page,policy);
                ledger.Set(child.Id,"physical","",used);
                ActivityTotals Totals(string id)
                {
                    var selected=id==child.Id?rule:policy.Resolve(id,now,zone).Rule;
                    return selected.Apps?.Count>0 || selected.DomainLimits.Count>0?
                        files.History.Totals(id,date,ledger,pending):new([],[]);
                }
                var eval=BudgetEngine.Evaluate(policy,child.Id,now,zone,ledger,Totals,app,page?.Page.Host);
                if(policy.Live?.Joint is {} joint && joint.Host==child.Id &&
                    (!unlocked || !device.Enforce && eval.EndJoint) && !failed && !files.Activating)
                {
                    try { controller.Apply(child.Id,new(policy.Revision,"endJoint",Key:joint.Id),"Family PC"); }
                    catch(Exception e)when(e is StalePolicyException or IOException or InvalidDataException)
                    { log.LogInformation("Joint session changed. Rechecking next sample."); }
                }
                var decision=eval.Decision;
                if(cutoffs[child.Id].Reached(device.Enforce,unlocked,rule,decision,date) &&
                    eval.PersonalTopUpUseful && resolved.CanAsk("time"))
                    files.History.Submit(child.Id,"time",null,now,date,zone);
                rule=eval.Effective;
                options=rule.Controls;
                var recovery=recoveries[child.Id].Check(rule,now,device.Enforce,unlocked,connected,chromeOpen,
                    reporting && compatible,report?.Version,report?.At,cutoffFailed);
                BudgetSnapshot? budget=TabBudget.For(rule,eval.Exhausted,device.Enforce,unlocked,profileTabs) is {} limitsForTabs?
                    new(limitsForTabs,now,date,profileTabs):null;
                var limits=new AppState(decision.Remaining,device.Enforce?eval.BlockedApps.ToHashSet():[]);
                var intent=AccessIntent.For(child,rule,limits,recovery.PauseChrome) with
                {
                    Offline=device.Enforce && unlocked && connected && !chromeOpen && !recovery.Lock?
                        eval.OfflineCandidates():[]
                };
                intents.Add(intent);
                var applied=access.Read(intent);
                if(decision.Reason=="limit" && app!=null && intent.Offline.Contains(app) &&
                    applied.Internet.State=="applied" && applied.Workspace is {} proof &&
                    proof.Active(session!,app,now))
                {
                    eval=eval.Offline(app,true);
                    decision=eval.Decision;
                    if(eval.View.ExemptOnly)applied=applied with {Launch=Protection.OfflineOnly};
                }
                link.Set(child.Id,limits,rule,decision,unlocked,budget,eval,policy);
                var denied=app!=null && limits.Restricted.Contains(app)?app:null;
                if(denied!=null && denied!=lastDenied.GetValueOrDefault(child.Id))
                    files.History.Event(child.Id,"blocked","app",denied,now,features.Reasons?eval.View.Explanation:null);
                lastDenied[child.Id]=denied;
                string web;
                string? warning = failed ? "Cannot read the Windows session." : null;
                try { web = Browsers.Sync(child, rule, device.Enforce); }
                catch (Exception e) { web = "error"; log.LogError(e, "Browser policy failed"); }
                string storage;
                try { storage = Storage.Sync(child, rule.StorageBlocked(now), device.Enforce); }
                catch (Exception e) { storage = "error"; log.LogError(e, "Removable storage policy failed"); }
                if(recovery.Restart)
                {
                    try { await CompanionStartup.Request(child,cancellationToken); }
                    catch(Exception e) when(!cancellationToken.IsCancellationRequested)
                    { warning="Check the child dashboard startup task.";log.LogWarning("Companion startup request failed ({Type})",e.GetType().Name); }
                }
                bool requested=false;
                if (unlocked)
                {
                    try
                    {
                        if (device.Enforce && (decision.Reason != "available" || recovery.Lock)) requested=session!.Pause();
                        else if (device.Enforce && options.LocksAfter(session!.IdleTicks)) requested=session.Pause(options);
                        else if (options.Activity && notified.GetValueOrDefault(child.Id)!=(session!.Id,options.WebHistory,options.FullHistory))
                        {
                            session!.Notify((options.WebHistory ? options.FullHistory?
                                "Your family records active websites, URLs, page titles and time on this PC. ":
                                "Your family records active website domains and time. " : "")+
                                "Family PC measures active time on this account. Your family can see app names, time and whether the PC is in use. History is kept permanently. " +
                                (device.Enforce ? "Check My time for your current rules." : "Rules are in preview."));
                            notified[child.Id]=(session.Id,options.WebHistory,options.FullHistory);
                        }
                        else if(device.Enforce && warnings[child.Id].Check(eval,now,zone) is {} warningText)
                            session!.Notify(warningText);
                        if (!options.Activity) notified.Remove(child.Id);
                    }
                    catch (Exception e) { warning = "Windows could not apply a session action."; log.LogError(e, "Session action failed"); }
                }
                else notified.Remove(child.Id);
                var unconfirmed=locks[child.Id].Observe(requested?session!.Id:null,now);
                warning=unconfirmed??warning;
                readings[child.Id] = new(state, web, warning, app, connected, storage,
                    shareReady && unlocked,new Coverage(recovery.ChildApp,recovery.Extension,
                    applied.Launch,applied.Internet,
                    Recovery.BrowserStatus(web,options,device.Enforce),Recovery.Status(storage,rule.StorageBlocked(now)),page?.Page.Host,playing));
                var old=prior.GetValueOrDefault(child.Id)??usage.Now.GetValueOrDefault(child.Id);
                var previous=old?.Coverage;
                void Problem(string kind,Protection? priorState,Protection current) =>
                    files.History.ProtectionChange(child.Id,kind,priorState,current,now);
                Problem("session",old?.SessionStatus(),readings[child.Id].SessionStatus());
                Problem("companion",previous?.Companion,recovery.ChildApp);
                Problem("chrome",previous?.Chrome,recovery.Extension);
                Problem("programs",previous?.Launch,applied.Launch);
                Problem("internet",previous?.Internet,applied.Internet);
                Problem("browser",previous?.Websites,readings[child.Id].Coverage!.Websites);
                Problem("storage",previous?.Storage,readings[child.Id].Coverage!.Storage);
            }
            access.Submit([..intents],policy.Checks.Inventory);
            if (usage.Revision != policy.Revision || now - usage.Updated >= TimeSpan.FromSeconds(15) ||
                readings.Any(r => !Equals(prior.GetValueOrDefault(r.Key), r.Value)))
            {
                usage = usage with { Updated = now, Revision = policy.Revision, Now = readings };
                files.History.Save(usage, pending, DateOnly.FromDateTime(local));
                pending.Clear();
                prior = readings;
            }
            if(files.Activating)
                Files.Write(files.PathOf("reports/candidate-health.json"),
                    ActivationHealth.Check(device,policy,usage,DateTimeOffset.UtcNow,link.ChromeOpen));
        } while (await WaitForSample(timer,cancellationToken));
        // Commit the last measured slices on an orderly service stop or upgrade.
        if (pending.Count>0)
            files.History.Save(usage,pending,DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,zone).Date));
    }

    private static async Task<bool> WaitForSample(PeriodicTimer timer,CancellationToken token)
    {
        try { return await timer.WaitForNextTickAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
    }
}
