using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;

namespace FamilyPC;

[SupportedOSPlatform("windows")]
internal static class Health
{
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr key, out IntPtr scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr key, IntPtr scheme, ref Guid group, ref Guid setting, out uint seconds);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);

    private static string Power()
    {
        if (PowerGetActiveScheme(IntPtr.Zero,out var plan) != 0) return "Check · Unable to read power plan";
        try
        {
            var group = new Guid("238c9fa8-0aad-41ed-83f4-97be242c8f20");
            var sleep = new Guid("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
            var hibernate = new Guid("9d7815a6-7ee4-497e-8888-515a05f02364");
            if (PowerReadACValueIndex(IntPtr.Zero,plan,ref group,ref sleep,out var standby) != 0 ||
                PowerReadACValueIndex(IntPtr.Zero,plan,ref group,ref hibernate,out var deep) != 0) return "Check · AC power settings unreadable";
            return standby == 0 && deep == 0 ? "Sleep and hibernation disabled on AC" : "Check · Automatic sleep or hibernation enabled";
        }
        finally { LocalFree(plan); }
    }

    private static string Service(string name)
    {
        using var svc = new ServiceController(name);
        var message = $"{svc.Status} · {svc.StartType}";
        return svc.Status == ServiceControllerStatus.Running && svc.StartType==ServiceStartMode.Automatic ? message : "Check · "+message;
    }

    private static string ApplicationPolicy()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\SrpV2\Exe");
        using var installer = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\SrpV2\Msi");
        using var apps = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\SrpV2\Appx");
        using var scripts = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\SrpV2\Script");
        if (key?.GetValue("EnforcementMode") is 1 && installer?.GetValue("EnforcementMode") is 1 &&
            apps?.GetValue("EnforcementMode") is 1 && scripts?.GetValue("EnforcementMode") is 1)
            return "EXE, MSI, script and package rules enabled. Check actual account coverage.";
        return "Check · Installer restrictions unverified. Review AppLocker.";
    }

    private static string UpdateSummary(Files files)
    {
        if (File.Exists(files.PathOf("activation.json"))) return "Check · Activation or recovery in progress";
        var value=Files.Read<UpdateReport>(files.PathOf("update-status.json"));
        var age=DateTimeOffset.UtcNow-value.At;
        var warning=age.TotalHours is < -1 or > 6 || value.State.Contains("failed") ||
            value.State.Contains("required") || value.State.Contains("verification key") || value.State.Contains("Earlier version");
        return (warning ? "Check · " : "") + value.State +
            (value.Offered==null ? "" : " · v"+value.Offered) + " · " + value.At.LocalDateTime.ToString("g");
    }

    public static Dictionary<string,string> Inspect(Files files, ComputerOptions? options = null,bool starting=false,CancellationToken stop=default)
    {
        options ??= files.LoadPolicy(files.LoadDevice()).Checks;
        var report = new Dictionary<string,string>();
        void Read(string name, Func<string> get)
        {
            try { report[name] = get(); }
            catch (Exception) { report[name] = "Check · Unavailable or not configured"; }
        }
        CheckSettings? settings=null;
        if ((options.AdminStartup || options.Codex || options.OpenSsh) && File.Exists(files.PathOf("checks.json"))) Read("Account checks",()=>{
            var input=Files.Read<CheckSettings>(files.PathOf("checks.json"));
            input.Validate(files.LoadDevice());
            if(AdminAccount.Check(input.AdminSid) is {} issue)return issue;
            settings=input;
            return "Enabled local administrator verified";
        });
        Read("Family PC",()=> "v"+typeof(Health).Assembly.GetName().Version!.ToString(3));
        if(options.Backups)Read("Local backup",()=>Backups.Summary(files,DateTimeOffset.UtcNow));
        Read("Local HTTPS",()=>LocalCertificate.Health(files,DateTimeOffset.UtcNow));
        Read("Family PC dashboard",()=>Service("FamilyPC"));
        Read("Family PC worker",()=>Service("FamilyPCWorker"));
        Read("Child dashboard",ReadOnlyChecks.CompanionStartup);
        foreach (var child in files.LoadDevice().Children)
        {
            if(options.Inventory)Read("Program inventory · "+child.Name,()=>
                ProgramSnapshot.Health(files.History.Inventory(child.Id),DateTimeOffset.UtcNow,starting));
            if (File.Exists(ChromeHost.ManifestPath(child.Sid)))
                Read("Chrome requests · " + child.Name, () => ReadOnlyChecks.ChromeRequests(child.Sid));
        }
        Read("Update service",()=>Service("FamilyPCMaintenance"));
        Read("Update version",()=>RefreshSupervisor.Current(files) ? "Matches the running release" : "Check · Waiting for updater refresh");
        Read("Automatic updates",()=>options.AutomaticUpdates ? UpdateSummary(files) : "Off · Recovery remains available");
        void Support(string name,string kind,Func<LocalSupport> inspect)
        {
            LocalSupport? local=null;
            Read(name,()=>(local=inspect()).Message);
            if(settings is {ConfirmationHours:>0})
                Read(kind=="ssh"?"SSH remote check":"Codex remote check",()=>SupportConfirmation.Read(files,kind,settings,local));
        }
        if (options.Codex) Support("Codex CLI","codex",()=>ReadOnlyChecks.Codex(settings));
        if (options.Codex) Read("Codex startup",()=>ReadOnlyChecks.Startup(settings,settings?.CodexTask));
        if (options.AdminStartup && settings?.AdminTask!=null) Read("Administrator startup",()=>ReadOnlyChecks.Startup(settings,settings.AdminTask));
        if (options.AdminStartup) Read("Windows sign-in",ReadOnlyChecks.WindowsLogon);
        if (options.OpenSsh) Read("OpenSSH",()=>Service("sshd"));
        if (options.OpenSsh) Support("SSH listener","ssh",()=>SshCheck.Inspect(settings?.SshPort??22));
        if (options.Tailscale) Read("Tailscale service",()=>Service("Tailscale"));
        if (options.Tailscale) Read("Tailscale connection",()=>TailnetCheck.Read(stop).GetAwaiter().GetResult());
        if (options.Power) Read("AC power",Power);
        if (options.ApplicationControl) Read("Application Identity",()=>Service("AppIDSvc"));
        if (options.HardwareStatus) Read("Sign-in hardware",SignInHardware.Summary);
        if (options.ApplicationControl) Read("AppLocker",ApplicationPolicy);
        Read("Free disk space",()=>{
            var db=files.PathOf("reports/family.db");
            return HistorySpace.Status(HistorySpace.Available(db),HistorySpace.Size(db),options.Backups);
        });
        return report;
    }
}
