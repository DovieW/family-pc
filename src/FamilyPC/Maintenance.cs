using System.Diagnostics;
using System.Runtime.Versioning;

namespace FamilyPC;

// Independent recovery supervisor. It stays up while the two replaceable
// services stop. Its trusted recovery script lives with its own executable.
[SupportedOSPlatform("windows")]
internal sealed class Maintenance(Files files, ILogger<Maintenance> log) : ServiceLoop(log)
{
    private string Status => files.PathOf("update-status.json");
    private string Trust => files.PathOf("updates.json");
    private string Hold => files.PathOf("update-floor.json");
    private string Journal => files.PathOf("activation.json");
    private readonly QuietTime quiet = new(TimeProvider.System);
    private DateTimeOffset nextCheck;
    private ReleaseInfo? offered;
    private bool suspended;
    private void Report(string state) =>
        Files.Write(Status,new UpdateReport(state,DateTimeOffset.UtcNow,offered?.Version));

    private Version Current()
    {
        var path=File.ReadAllText(files.PathOf("current.txt")).Trim();
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"FamilyPC");
        Guard.That(string.Equals(Path.GetDirectoryName(path),root,StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParseExact(Path.GetFileName(path),"N",out _),"Unexpected active release location.");
        return ReleaseInfo.Installed(path);
    }

    internal static async Task<int> Run(string script, string? operation, CancellationToken token)
    {
        var system=Environment.GetFolderPath(Environment.SpecialFolder.System);
        var start=new ProcessStartInfo(Path.Combine(system,@"WindowsPowerShell\v1.0\powershell.exe")) {
            UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Path.GetDirectoryName(script)!
        };
        foreach (var arg in new[]{"-NoProfile","-NonInteractive","-File",script,"-Computer",Environment.MachineName})
            start.ArgumentList.Add(arg);
        if (operation!=null) start.ArgumentList.Add(operation);
        using var process=Process.Start(start) ?? throw new IOException("Could not start update.");
        // If this service shuts down, leave the transaction to finish. The
        // exclusive activation lock and startup journal serialize recovery.
        await process.WaitForExitAsync(token);
        return process.ExitCode;
    }

    private async Task Tick(HttpClient http,CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        if (File.Exists(Journal))
        {
            Report("Recovering the previous version");
            int recovered=await Run(Path.Combine(AppContext.BaseDirectory,"support","Update.ps1"),"-Recover",token);
            if (recovered!=0) throw new InvalidOperationException("Recovery remains pending.");
            offered=null;
            nextCheck=now.AddMinutes(30);
            Report("Recovered after an interrupted update");
            return;
        }
        var device = files.LoadDevice();
        if (!files.LoadPolicy(device).Checks.AutomaticUpdates)
        {
            if (!suspended) Report("Off by family preference");
            suspended = true;
            offered = null;
            quiet.Reset();
            return;
        }
        if (suspended) { suspended = false; nextCheck = now; }
        if (nextCheck > now && offered == null) return;
        if (!File.Exists(Trust))
        {
            Report("Waiting for a release verification key");
            nextCheck=now.AddHours(1);
            return;
        }
        var settings=Files.Read<UpdateSettings>(Trust);
        settings.Validate();
        var feed=new ReleaseFeed(http,settings);
        var zone=device.Zone();
        var current=Current();
        var floor=File.Exists(Hold) ? ReleaseInfo.Parse(Files.Read<VersionFloor>(Hold).Version) : current;
        if (floor < current) floor=current;
        if (now>=nextCheck)
        {
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMinutes(1));
            offered=await feed.Latest(deadline.Token);
            nextCheck=now.AddHours(4);
            if (offered==null) { Report("No published release found"); return; }
            if (ReleaseInfo.Parse(offered.Version)<=floor)
            {
                offered=null;
                Report(floor>current ? "Earlier version active. Waiting for a newer signed release" : "Up to date");
                return;
            }
            quiet.Reset();
            Report($"Waiting for {settings.QuietMinutes} quiet minutes between {settings.StartHour:00}:00 and {settings.EndHour:00}:00");
        }
        if (offered==null) return;
        if (ReleaseInfo.Parse(offered.Version)<=floor) { offered=null; return; }
        bool Safe() => quiet.Ready(settings,TimeZoneInfo.ConvertTime(DateTimeOffset.Now,zone).Hour,WindowsIdle.Busy(files,settings));
        if (!Safe()) return;

        var workspace=files.PathOf("staged-update");
        var archive=Path.Combine(workspace,ReleaseInfo.Archive);
        var prepared=Path.Combine(workspace,"release");
        if (Directory.Exists(workspace)) Directory.Delete(workspace,true);
        Directory.CreateDirectory(workspace);
        try
        {
            Report("Checking the signed download");
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMinutes(5));
            // Check the current trust anchor and the latest offer again at activation.
            var approved=await feed.Latest(deadline.Token);
            if (approved!=offered) { nextCheck=now; offered=null; return; }
            await feed.Download(approved,archive,deadline.Token);
            approved.Extract(archive,prepared);
            if (!files.LoadPolicy(device).Checks.AutomaticUpdates || settings!=Files.Read<UpdateSettings>(Trust) || !settings.InWindow(TimeZoneInfo.ConvertTime(DateTimeOffset.Now,zone).Hour)
                || WindowsIdle.Busy(files,settings) || Current()!=current)
            {
                quiet.Reset();
                Report("Update deferred until the PC is quiet");
                return;
            }
            Report("Restarting Family PC");
            var result=await Run(Path.Combine(prepared,"Update.ps1"),"-Automatic",token);
            if (result==75)
            {
                quiet.Reset();
                Report("Update deferred until the PC is quiet");
                return;
            }
            if (result!=0 || Current()!=ReleaseInfo.Parse(approved.Version))
            {
                Report("Update failed. Check the running version and recovery status");
                offered=null;
                nextCheck=DateTimeOffset.UtcNow.AddHours(4);
                return;
            }
            offered=null;
            Report("Updated and restarted");
        }
        finally
        {
            if (!token.IsCancellationRequested && !File.Exists(Journal)) Directory.Delete(workspace,true);
        }
    }

    protected override async Task RunLoop(CancellationToken token)
    {
        using var http=ReleaseFeed.CreateClient();
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(20));
        do
        {
            try { await Tick(http,token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                // No addresses, tokens, application names or downloaded data in the health summary.
                log.LogWarning("Family PC maintenance failed ({Type})", e.GetType().Name);
                offered=null;
                quiet.Reset();
                nextCheck=DateTimeOffset.UtcNow.AddMinutes(30);
                Report(File.Exists(Journal) ? "Recovery required. Retrying" :
                    "Update check failed. Retrying in 30 minutes");
            }
        } while (await timer.WaitForNextTickAsync(token));
    }
}

// Keep the supervisor independent during activation. Only the replacement
// worker can refresh it, under the same system-only transaction lock.
[SupportedOSPlatform("windows")]
internal sealed class RefreshSupervisor(Files files,ILogger<RefreshSupervisor> log) : BackgroundService
{
    internal static bool Current(Files files) => string.Equals(
        File.ReadAllText(files.PathOf("supervisor.txt")).Trim(),
        File.ReadAllText(files.PathOf("current.txt")).Trim(),StringComparison.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        foreach (int delay in new[]{60,120,300})
        {
            await Task.Delay(TimeSpan.FromSeconds(delay),token);
            try
            {
                if (File.Exists(files.PathOf("activation.json"))) continue;
                if (Current(files)) return;
                if (await Maintenance.Run(Path.Combine(AppContext.BaseDirectory,"support","Refresh-Maintenance.ps1"),null,token)==0 &&
                    Current(files)) return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception) { log.LogWarning("The release supervisor could not be refreshed."); }
        }
    }
}
