using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Text.Json;

namespace FamilyPC;

[SupportedOSPlatform("windows")]
internal sealed class LocalCare(Files files,Device device,LocalVault vault,ILogger<LocalCare> log):ServiceLoop(log)
{
    private DateTimeOffset renewAfter,backupAfter;
    internal static bool Due(Files files,TimeZoneInfo zone,DateTimeOffset now)
    {
        if(!File.Exists(files.PathOf("backup-status.json")))return true;
        var status=Files.Read<BackupStatus>(files.PathOf("backup-status.json"));
        if(status.Verified==null || status.State!="Verified")return true;
        var last=TimeZoneInfo.ConvertTime(status.Verified.At,zone);
        var local=TimeZoneInfo.ConvertTime(now,zone);
        return last>local.AddHours(1) || (local.Date>last.Date && local.Hour>=2) || local-last>TimeSpan.FromHours(26);
    }

    protected override async Task RunLoop(CancellationToken token)
    {
        var backups=new Backups(files,vault);
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            var now=DateTimeOffset.UtcNow;
            try
            {
                var options=files.LoadPolicy(device).Checks;
                using var exclusive=new FileStream(files.PathOf("activation.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                if(File.Exists(files.PathOf("activation.json")))continue;
                if(options.RenewCertificate && now>=renewAfter)
                {
                    try
                    {
                        LocalCertificate.Renew(files,vault,device.Host,now);
                        renewAfter=now.AddHours(12);
                    }
                    catch(Exception e)
                    {
                        renewAfter=now.AddHours(1);
                        log.LogWarning("Review dashboard trust and expiry ({Kind}).",e.GetType().Name);
                    }
                }
                if(options.Backups && now>=backupAfter && File.Exists(files.PathOf("reports/family.db")))
                {
                    try
                    {
                        if(Due(files,device.Zone(),now))backups.Create(now);
                        backupAfter=now.AddMinutes(30);
                    }
                    catch(Exception e)
                    {
                        backupAfter=now.AddMinutes(30);
                        backups.Failed(now);
                        log.LogWarning("Local snapshot failed ({Kind}).",e.GetType().Name);
                    }
                }
            }
            catch(Exception e){log.LogWarning("Deferring local maintenance ({Kind}).",e.GetType().Name);}
        }while(await timer.WaitForNextTickAsync(token));
    }

    public static int Command(string[] args)
    {
        if(args.Length<3 || !Path.IsPathFullyQualified(args[1]))return 2;
        var root=new Files(args[1]);
        var vault=LocalVault.Open(root);
        var backups=new Backups(root,vault);
        using var gate=new FileStream(vault.PathOf("snapshot.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        object result;
        switch(args)
        {
            case [_,_,"list"]: result=backups.List();break;
            case [_,_,"before-update"]:
                root.CheckReady();
                if(!root.LoadPolicy(root.LoadDevice()).Checks.Backups)
                    result=new{state="Disabled by parent"};
                else result=backups.Create(DateTimeOffset.UtcNow);
                break;
            case [_,_,"create"]: result=backups.Create(DateTimeOffset.UtcNow);break;
            case [_,_,"verify",var id]:result=backups.Verify(id);break;
            case [_,_,"restore",var name,var scope,"--replace-history"] when scope is "history" or "history-and-settings":
                foreach(var service in new[]{"FamilyPC","FamilyPCWorker"})
                {
                    using var svc=new ServiceController(service);
                    Guard.That(svc.Status==ServiceControllerStatus.Stopped,"Stop the worker and dashboard before restoring.");
                }
                result=new{restored=name,safety=backups.Restore(name,scope=="history-and-settings",DateTimeOffset.UtcNow)};
                break;
            default:return 2;
        }
        Console.WriteLine(JsonSerializer.Serialize(result,Files.Json));
        return 0;
    }
}
