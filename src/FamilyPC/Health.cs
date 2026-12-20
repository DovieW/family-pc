using System.Net.NetworkInformation;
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
        if (PowerGetActiveScheme(IntPtr.Zero,out var plan) != 0) return "Unable to read the active power plan";
        try
        {
            var group = new Guid("238c9fa8-0aad-41ed-83f4-97be242c8f20");
            var sleep = new Guid("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
            var hibernate = new Guid("9d7815a6-7ee4-497e-8888-515a05f02364");
            if (PowerReadACValueIndex(IntPtr.Zero,plan,ref group,ref sleep,out var standby) != 0 ||
                PowerReadACValueIndex(IntPtr.Zero,plan,ref group,ref hibernate,out var deep) != 0) return "Check AC power settings";
            return standby == 0 && deep == 0 ? "Sleep and hibernation disabled on AC" : "Automatic sleep or hibernation enabled";
        }
        finally { LocalFree(plan); }
    }

    private static string Service(string name)
    {
        using var svc = new ServiceController(name);
        return $"{svc.Status} · {svc.StartType}";
    }

    private static string ApplicationPolicy()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\SrpV2\Exe");
        using var installer = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\SrpV2\Msi");
        using var apps = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\SrpV2\Appx");
        if (key?.GetValue("EnforcementMode") is 1 && installer?.GetValue("EnforcementMode") is 1 &&
            apps?.GetValue("EnforcementMode") is 1)
            return "EXE, MSI and packaged app rules enabled. Check actual account coverage.";
        return "Installer restrictions unverified. Review AppLocker.";
    }

    public static Dictionary<string,string> Inspect()
    {
        var report = new Dictionary<string,string>();
        void Read(string name, Func<string> get)
        {
            try { report[name] = get(); }
            catch (Exception) { report[name] = "Unavailable or not configured"; }
        }
        Read("OpenSSH",()=>Service("sshd"));
        Read("SSH listener",()=>IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e=>e.Port==22)
            ? "Port 22 listening locally. Remote sign-in unverified." : "No TCP listener on port 22");
        Read("Tailscale service",()=>Service("Tailscale"));
        Read("AC power",Power);
        Read("Application Identity",()=>Service("AppIDSvc"));
        Read("AppLocker",ApplicationPolicy);
        Read("Free disk space",()=>new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace / 1073741824 + " GB");
        return report;
    }
}
