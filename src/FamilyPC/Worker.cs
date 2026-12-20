using System.Runtime.Versioning;

namespace FamilyPC;

[SupportedOSPlatform("windows")]
public sealed class Worker(Device device, Files files, CompanionLink link, ILogger<Worker> log) : ServiceLoop(log)
{
    protected override async Task RunLoop(CancellationToken cancellationToken)
    {
        var zone = device.Zone();
        var usage = files.LoadUsage();
        files.History.Save(usage, [], DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime));
        int answeredRevision = 0;
        List<Slice> pending = [];
        var meter = new Meter(usage, zone);
        var policy = files.LoadPolicy(device);
        var nextHealth = DateTimeOffset.MinValue;
        ComputerOptions? lastChecks = null;
        var prior = new Dictionary<string, Reading>();
        var notified = new HashSet<string>();
        var fiveMinuteWarning = new HashSet<string>();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            var now = DateTimeOffset.UtcNow;
            var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
            var readings = new Dictionary<string, Reading>();
            try
            {
                // Retain the last valid policy if the controller is temporarily unavailable.
                policy = files.LoadPolicy(device);
            }
            catch (Exception e) { log.LogError(e, "Invalid policy. Keeping last known rules."); }
            if (now >= nextHealth || lastChecks != policy.Checks)
            {
                usage = usage with { Health = Health.Inspect(files, policy.Checks) };
                nextHealth = now.AddMinutes(1);
                lastChecks = policy.Checks;
            }
            if (policy.Revision != answeredRevision)
            {
                files.History.RecordAnswers(policy);
                answeredRevision = policy.Revision;
            }
            ConsoleSession? session = null;
            bool failed = false;
            try { session = ConsoleSession.Read(); }
            catch (Exception e) { failed = true; log.LogError(e, "Cannot read console state"); }
            foreach (var child in device.Children)
            {
                var signedIn = session?.Sid == child.Sid;
                var state = failed ? "unknown" : signedIn ? session!.State : "away";
                var rule = policy.Rules[child.Id];
                var (connected, app, shareReady) = link.Recent(child.Id, now);
                var options = rule.Controls;
                bool measuring = options.Activity && state == "active";
                if (!measuring) app = null;
                int used = meter.Sample(child.Id, now, measuring ? session!.Id : null, app, pending);
                var decision = rule.At(local, used);
                var date = DateOnly.FromDateTime(local);
                var seconds = new Dictionary<string,int>();
                if (options.Activity && options.AppLimits && rule.Apps?.Count > 0)
                {
                    foreach (var item in files.History.Day(child.Id, date).Apps) seconds[item.App] = item.Seconds;
                    foreach (var slice in pending.Where(s => s.Child == child.Id && s.Day == date))
                        seconds[slice.App] = seconds.GetValueOrDefault(slice.App) + slice.Seconds;
                }
                link.Set(child.Id, AppState.Calculate(rule, decision, seconds, device.Enforce), rule, decision);
                string web;
                string? warning = failed ? "Cannot read the Windows session." : null;
                try { web = Browsers.Sync(child, rule, device.Enforce); }
                catch (Exception e) { web = "error"; log.LogError(e, "Browser policy failed"); }
                string storage;
                try { storage = Storage.Sync(child, rule.StorageBlocked(now), device.Enforce); }
                catch (Exception e) { storage = "error"; log.LogError(e, "Removable storage policy failed"); }
                if (state is "active" or "idle")
                {
                    try
                    {
                        if (device.Enforce && decision.Reason != "available") session!.Pause();
                        else if (device.Enforce && options.LocksAfter(session!.IdleTicks)) session.Pause(options);
                        else if (options.Activity && !notified.Contains(child.Id))
                        {
                            session!.Notify("Family PC measures active time on this account. Your family can see app names, time and whether the PC is in use. History is kept permanently. " +
                                (device.Enforce ? "Check My time for your current rules." : "Rules are in preview."));
                            notified.Add(child.Id);
                        }
                        else if (device.Enforce && options.Activity && options.DailyLimit && options.FiveMinuteWarning &&
                            decision.Remaining is > 0 and <= 300 && !fiveMinuteWarning.Contains(child.Id))
                        {
                            session!.Notify("Less than five minutes of computer time left today. Please save your work.");
                            fiveMinuteWarning.Add(child.Id);
                        }
                        if (!options.Activity) notified.Remove(child.Id);
                        if (!options.Activity || !options.DailyLimit || !options.FiveMinuteWarning || decision.Remaining > 300)
                            fiveMinuteWarning.Remove(child.Id);
                    }
                    catch (Exception e) { warning = "Windows could not apply a session action."; log.LogError(e, "Session action failed"); }
                }
                else notified.Remove(child.Id);
                readings[child.Id] = new(state, web, warning, app, connected, storage,
                    shareReady && state is "active" or "idle");
            }
            if (usage.Revision != policy.Revision || now - usage.Updated >= TimeSpan.FromSeconds(15) ||
                readings.Any(r => !Equals(prior.GetValueOrDefault(r.Key), r.Value)))
            {
                usage = usage with { Updated = now, Revision = policy.Revision, Now = readings };
                files.History.Save(usage, pending, DateOnly.FromDateTime(local));
                pending.Clear();
                prior = readings;
            }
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
