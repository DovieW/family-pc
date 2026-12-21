using FamilyPC;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

internal static class RecoveryStorageChecks
{
    public static void Run(string root,Action<bool,string> check)
    {
        string folder=Directory.CreateDirectory(Path.Combine(root,"recovery")).FullName;
        var files=new Files(folder);
        Demo.Create(files);
        var vault=new LocalVault(Directory.CreateDirectory(files.PathOf("private")).FullName,new EphemeralDataProtectionProvider());
        var device=files.LoadDevice();
        var now=DateTimeOffset.UtcNow;
        var backups=new Backups(files,vault);
        var info=backups.Create(now);
        check(backups.Verify(info.Id)==info && backups.List().SequenceEqual([info.Id]) &&
            Backups.Summary(files,now).StartsWith("Verified"),"encrypted online backup and independent integrity check");
        string path=vault.PathOf("backups/"+info.Id+".fpc");
        byte[] original=File.ReadAllBytes(path);
        check(original.AsSpan().IndexOf("SQLite format 3"u8)<0 && original.AsSpan().IndexOf("typing.com"u8)<0,
            "no database or family settings in plaintext snapshot");
        bool Refused()
        {
            try{backups.Verify(info.Id);return false;}
            catch(Exception e) when(e is InvalidDataException or CryptographicException or EndOfStreamException){return true;}
        }
        var damaged=original.ToArray();
        damaged[^5]^=1;
        File.WriteAllBytes(path,damaged);
        check(Refused(),"damaged snapshot is never restorable");
        File.WriteAllBytes(path,original[..^16]);
        check(Refused(),"partial snapshot rejected");
        File.WriteAllBytes(path,original);
        var old=files.LoadPolicy(device);
        var control=new Control(device,files,TimeProvider.System,true);
        control.Apply("mia",new(old.Revision,"addSite",Site:"new.example"));
        var phones=new Pairings(files,TimeProvider.System);
        string key=phones.Redeem(phones.Issue())!;
        files.History.Event("mia","alert","backup","newer event",now);
        var safety=backups.Restore(info.Id,true,now.AddSeconds(5));
        check(safety!=null && backups.Verify(safety).Revision==old.Revision+1 &&
            !files.LoadPolicy(device).Rules["mia"].Sites.Contains("new.example") && phones.Find(key)!=null,
            "restore stable settings with a verified safety copy and unchanged pairings");
        check(!files.History.Timeline("mia",device.Zone(),null,null,null,null,false).Items.Any(e=>e.Target=="newer event"),
            "offline history restore replaces the intended snapshot");
        backups.Restore(safety!,false,now.AddSeconds(10));
        check(files.History.Timeline("mia",device.Zone(),null,null,null,null,false).Items.Any(e=>e.Target=="newer event") &&
            !files.LoadPolicy(device).Rules["mia"].Sites.Contains("new.example"),"history-only recovery keeps current rules");
        string[] dates=Enumerable.Range(0,500).Select(i=>now.AddDays(-i).UtcDateTime.ToString("yyyyMMdd-HHmmss")+"-"+new string('a',32)).ToArray();
        var keep=Backups.Rotation(dates);
        check(dates.Take(14).All(keep.Contains) && keep.Count is >20 and <=34 && !keep.Contains(dates.Last()),
            "daily, weekly and monthly retention applies only to encrypted copies");
        LocalCertificate.Create(files,device.Host,vault,now.AddDays(-335));
        string fingerprint;
        using(var first=X509CertificateLoader.LoadCertificateFromFile(files.PathOf("FamilyPC.cer")))fingerprint=first.Thumbprint;
        using var listener=new DashboardCertificate(files,device.Host);
        var prior=listener.Select(now).Thumbprint;
        check(LocalCertificate.Renew(files,vault,device.Host,now) && !LocalCertificate.Renew(files,vault,device.Host,now),
            "renew near expiry only, without a new authority");
        using var second=X509CertificateLoader.LoadCertificateFromFile(files.PathOf("FamilyPC.cer"));
        var renewed=listener.Select(now.AddMinutes(1));
        check(fingerprint==second.Thumbprint && renewed.Thumbprint!=prior && renewed.MatchesHostname(device.Host),
            "dashboard reloads the renewed leaf and paired parents keep trust");
    }
}
