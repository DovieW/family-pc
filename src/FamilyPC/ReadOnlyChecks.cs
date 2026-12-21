using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace FamilyPC;

public sealed record CheckSettings(string AdminSid,string? CodexTask=null,string? AdminTask=null,int SshPort=22,int ConfirmationHours=168)
{
    public void Validate(Device device)
    {
        Guard.That(Regex.IsMatch(AdminSid,@"\AS-1-5-21-(?:[0-9]{1,10}-){3}[0-9]{1,10}\z") &&
            !device.Children.Any(c=>c.Sid==AdminSid),"Choose a separate local administrator for health checks.");
        Guard.That(SshPort is >=1 and <=65535 && ConfirmationHours is >=0 and <=24*30,
            "Set a valid SSH port and a confirmation age from 0 to 720 hours.");
        foreach(string? name in new[]{CodexTask,AdminTask})
            Guard.That(name==null || name.Length is >0 and <=150 && !name.Any(char.IsControl) &&
                !name.Contains("..") && !name.Contains('/') && !name.Contains(':') && !name.StartsWith(@"\\"),
                "Use a local Task Scheduler path.");
    }
}

// Only inspect process ownership and selected startup settings. Never query process
// arguments, the account's credentials, tokens on disk or Codex conversations.
[SupportedOSPlatform("windows")]
internal static class ReadOnlyChecks
{
    internal static string ChromeRequests(string sid)
    {
        var path = ChromeHost.ManifestPath(sid);
        var manifest = Files.Read<System.Text.Json.JsonElement>(path);
        string? origin = manifest.GetProperty("allowed_origins")[0].GetString();
        if (origin == null || Environment.ProcessPath is not { } exe || !ChromeHost.Matches([origin], manifest, exe))
            return "Check · Chrome request host needs repair";
        using var hive = Registry.Users.OpenSubKey(sid);
        if (hive == null) return "Waiting for Windows sign-in to check the request host";
        using var key = hive.OpenSubKey(@"Software\Google\Chrome\NativeMessagingHosts\" + ChromeHost.Name);
        return string.Equals(key?.GetValue("") as string, path, StringComparison.OrdinalIgnoreCase)
            ? "Host registered · Open the Chrome extension to verify"
            : "Check · Chrome request host registration is missing or has changed";
    }

    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(uint rights,bool inherit,int id);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(SafeProcessHandle process,uint access,out SafeAccessTokenHandle token);

    internal static LocalSupport Codex(CheckSettings? settings)
    {
        var matches=Process.GetProcessesByName("codex");
        try
        {
            if (matches.Length==0) return new("Check · Codex is not running");
            long started=long.MaxValue;
            if (settings==null) return new("Check · Set the expected administrator to verify ownership");
            foreach(var process in matches)
            {
                using var handle=OpenProcess(0x1000,false,process.Id); // PROCESS_QUERY_LIMITED_INFORMATION
                if (handle.IsInvalid || !OpenProcessToken(handle,8,out var token)) return new("Check · Cannot verify the Codex account");
                using (token)
                using (var owner=new WindowsIdentity(token.DangerousGetHandle()))
                    if (owner.User?.Value!=settings.AdminSid) return new("Check · Codex detected outside the designated account");
                started=Math.Min(started,process.StartTime.ToUniversalTime().Ticks);
            }
            return new("Running under designated account · Local check",started);
        }
        finally { foreach (var p in matches) p.Dispose(); }
    }

    internal static string WindowsLogon()
    {
        using var key=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon");
        return key?.GetValue("AutoAdminLogon")?.ToString()=="1" ? "Check · Automatic desktop sign-in enabled" : "Manual desktop sign-in";
    }

    internal static string CompanionStartup()
    {
        using var settings=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\FamilyPC");
        using var run=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run");
        if (settings?.GetValue("ActiveRelease") is not string id || !Guid.TryParseExact(id,"N",out _))
            return "Check · Unknown companion release";
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"FamilyPC",id,"FamilyCompanion.exe");
        return File.Exists(path) && string.Equals(run?.GetValue("FamilyPCCompanion") as string,"\""+path+"\"",StringComparison.OrdinalIgnoreCase)
            ? "Set to start on child sign-in" : "Check · Child startup registration or executable missing";
    }

    internal static string Startup(CheckSettings? settings,string? name)
    {
        if (settings==null || string.IsNullOrEmpty(name)) return "Check · Startup task not specified";
        var com=new Stack<object>();
        dynamic Track(object value) { com.Push(value); return value; }
        try
        {
            dynamic scheduler=Track(Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!);
            scheduler.Connect();
            dynamic folder=Track(scheduler.GetFolder(@"\"));
            dynamic task=Track(folder.GetTask(name));
            if (!task.Enabled) return "Check · Startup task disabled";
            dynamic definition=Track(task.Definition);
            dynamic principal=Track(definition.Principal);
            string expected=principal.UserId;
            if (string.IsNullOrWhiteSpace(expected)) return "Check · No administrator identity on task";
            string id=expected.StartsWith("S-1-",StringComparison.OrdinalIgnoreCase) ? expected :
                new NTAccount(expected).Translate(typeof(SecurityIdentifier)).Value;
            if (id!=settings.AdminSid) return "Check · Startup account differs";
            bool boot=false, login=false;
            dynamic triggers=Track(definition.Triggers);
            for (int i=1;i<=triggers.Count;i++)
            {
                dynamic trigger=Track(triggers[i]);
                if (!trigger.Enabled) continue;
                int kind=(int)trigger.Type;
                boot |= kind==8;
                login |= kind==9;
            }
            int last=(int)task.LastTaskResult;
            if (last is not (0 or 0x41301 or 0x41303)) return "Check · Last task result 0x"+unchecked((uint)last).ToString("X8");
            if (!boot) return login ? "Check · Sign-in only, unavailable before login" : "Check · No boot trigger";
            if ((int)principal.LogonType==3) return "Check · Requires an interactive sign-in";
            return last==0x41303 ? "Check · Boot trigger enabled but never run" : "Boot trigger enabled for designated account";
        }
        finally
        {
            while (com.TryPop(out var item)) if (Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
        }
    }
}
