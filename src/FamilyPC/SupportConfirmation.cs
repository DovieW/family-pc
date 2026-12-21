using System.Net;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;

namespace FamilyPC;

// A dated administrator confirmation supplements live local checks. It is
// never a credential, an authorization decision or a continuous remote probe.
internal sealed record SupportConfirmation(string Kind,string Account,long StartedUtcTicks,DateTimeOffset At,int? Port=null)
{
    private static string FileName(Files files,string kind)=>files.PathOf("private/confirmed-"+kind+".json");

    internal static bool SshSession(string? text,int port)
    {
        var fields=text?.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        return fields is [var source,var clientPort,var target,var serverPort] &&
            IPAddress.TryParse(source,out var from) && !IPAddress.IsLoopback(from) &&
            IPAddress.TryParse(target,out var to) && !IPAddress.IsLoopback(to) && !from.Equals(to) &&
            int.TryParse(clientPort,out int client) && client is >0 and <=65535 &&
            int.TryParse(serverPort,out int server) && server==port;
    }

    internal static string Describe(string kind,CheckSettings settings,LocalSupport? local,SupportConfirmation? evidence,DateTimeOffset now)
    {
        if(local?.StartedUtcTicks==null)return "Check · Local service or process unavailable";
        if(evidence==null)return "Check · No administrator confirmation recorded";
        if(evidence.Kind!=kind || evidence.Account!=settings.AdminSid || evidence.StartedUtcTicks!=local.StartedUtcTicks ||
            kind=="ssh" && evidence.Port!=settings.SshPort || evidence.At.UtcTicks<evidence.StartedUtcTicks || evidence.At>now)
            return "Check · Confirm remote access again after a process or settings change";
        string time=evidence.At.LocalDateTime.ToString("g");
        if(now-evidence.At>=TimeSpan.FromHours(settings.ConfirmationHours))
            return "Check · Last administrator confirmation "+time;
        return (kind=="ssh"?"SSH session checked ":"Administrator confirmed Codex Remote ")+time;
    }

    internal static string Read(Files files,string kind,CheckSettings settings,LocalSupport? local)
    {
        string path=FileName(files,kind);
        return Describe(kind,settings,local,File.Exists(path)?Files.Read<SupportConfirmation>(path):null,DateTimeOffset.UtcNow);
    }

    [SupportedOSPlatform("windows")]
    public static int Run(string kind,string computer)
    {
        try
        {
            Guard.That(kind is "ssh" or "codex" && computer.Equals(Environment.MachineName,StringComparison.OrdinalIgnoreCase),
                "Choose this computer and a supported check.");
            var files=new Files(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"FamilyPC"));
            var device=files.LoadDevice();
            var options=files.LoadPolicy(device).Checks;
            var settings=Files.Read<CheckSettings>(files.PathOf("checks.json"));
            settings.Validate(device);
            Guard.That(settings.ConfirmationHours>0 && (kind=="ssh"?options.OpenSsh:options.Codex),"Check disabled.");
            using var account=WindowsIdentity.GetCurrent();
            Guard.That(account.User?.Value==settings.AdminSid && new WindowsPrincipal(account).IsInRole(WindowsBuiltInRole.Administrator) &&
                AdminAccount.Check(settings.AdminSid)==null,"Only the configured administrator can record a remote test.");
            if(kind=="ssh")Guard.That(SshSession(Environment.GetEnvironmentVariable("SSH_CONNECTION"),settings.SshPort),
                "Run the SSH confirmation in the remote Windows SSH session.");
            var local=kind=="ssh"?SshCheck.Inspect(settings.SshPort):ReadOnlyChecks.Codex(settings);
            Guard.That(local.StartedUtcTicks!=null,"Verify the local service first.");
            var result=new SupportConfirmation(kind,settings.AdminSid,local.StartedUtcTicks!.Value,
                DateTimeOffset.UtcNow,kind=="ssh"?settings.SshPort:null);
            Files.Write(FileName(files,kind),result);
            Console.WriteLine(JsonSerializer.Serialize(new{confirmed=true,kind,computer=Environment.MachineName,at=result.At}));
            return 0;
        }
        catch(Exception)
        {
            Console.Error.WriteLine("Remote confirmation unavailable. Check this PC, the administrator, the remote session and the enabled health checks.");
            return 2;
        }
    }
}
