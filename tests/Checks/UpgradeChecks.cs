using FamilyPC;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using System.Text.Json;

internal static class UpgradeChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        string folder=Directory.CreateDirectory(Path.Combine(root,"upgrade")).FullName;
        var files=new Files(folder);
        Demo.Create(files);
        var device=files.LoadDevice();
        var policy=files.LoadPolicy(device);
        var now=new DateTimeOffset(2026,12,21,13,30,0,TimeSpan.Zero);
        var day=DateOnly.FromDateTime(now.Date);
        var history=files.History;
        var status=Protection.Verified("available");
        var state=new Coverage(status,status,status,status,status,status,"reading.example",true);
        var usage=Usage.Empty() with {Updated=now,Revision=policy.Revision};
        usage.Now["mia"]=new("active","written",App:"chrome",Coverage:state);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{
            DataSource=files.PathOf("reports/family.db"),Pooling=false}.ToString());
        db.Open();
        using var command=db.CreateCommand();
        string Run(string sql)
        {
            command.CommandText=sql;
            return command.ExecuteScalar()?.ToString()??"";
        }

        history.Save(usage,[new("mia",day,9,"math",92)],day);
        var plain=Run("SELECT snapshot FROM live");
        check(!plain.Contains("coverage") && !plain.Contains("reading.example") &&
            history.Snapshot().Now["mia"].Coverage==state,"old worker sees original fields while the new reader sees coverage");
        Run("INSERT OR REPLACE INTO live SELECT * FROM live");
        check(history.Snapshot().Now["mia"].Coverage is null,"an old worker write cannot leave stale protection status");
        history.Submit("mia","time",null,now);
        Run("ALTER TABLE edits RENAME TO future_edits");
        check(history.Requests("mia").Any(w=>w.Kind=="time" && w.Explanation==null),
            "the inbox tolerates a database with explanations but no parent attribution table");
        Run("ALTER TABLE future_edits RENAME TO edits");
        var prior=history.Day("mia",day).Hours.Sum();
        Run("""
            DROP TRIGGER clear_coverage; DROP TRIGGER clear_updated_coverage; DROP TABLE live_coverage;
            DROP TABLE timeline; DROP TABLE permission_watch; DROP TABLE cutoff; DROP TABLE visits;
            PRAGMA user_version=0;
            """);
        check(history.Snapshot().Revision==policy.Revision,"read a pre-upgrade snapshot without writing to it");
        var vault=new LocalVault(Directory.CreateDirectory(files.PathOf("private")).FullName,new EphemeralDataProtectionProvider());
        var backups=new Backups(files,vault);
        var copy=backups.Create(now);
        check(backups.Verify(copy.Id).Revision==policy.Revision && Run("PRAGMA user_version")=="0" &&
            Run("SELECT COUNT(*) FROM sqlite_master WHERE name='timeline'")=="0","verify legacy backup by migrating the copy only");

        const long MiB=1024*1024;
        var low=new Backups(files,vault,()=>200*MiB);
        check(Reject(()=>low.Create(now)) && Reject(()=>low.Restore(copy.Id,true,now)) &&
            backups.Verify(copy.Id)==copy && backups.List().SequenceEqual([copy.Id]) &&
            !File.Exists(vault.PathOf("restore.json")) && Run("PRAGMA user_version")=="0",
            "low disk space preserves the original database and last good copy without starting recovery");
        var limited=new Backups(files,vault,()=>576*MiB+copy.Bytes);
        check(Reject(()=>limited.Create(now.AddDays(1))) && backups.List().SequenceEqual([copy.Id]),
            "verification space alone cannot accommodate the extra encrypted snapshot");
        check(limited.Verify(copy.Id)==copy && Reject(()=>limited.Restore(copy.Id,false,now)) &&
            !File.Exists(vault.PathOf("restore.json")),"a restore requires space for both staging and replacement");
        check(HistorySpace.Status(2048*MiB,MiB,true).StartsWith("2") &&
            HistorySpace.Status(2048*MiB-1,MiB,true).StartsWith("Check · Low space") &&
            HistorySpace.Status(4096*MiB,2048*MiB,true).StartsWith("Check · Free space") &&
            !HistorySpace.Status(4096*MiB,2048*MiB,false).StartsWith("Check ·"),
            "warn before disk exhaustion and when automated snapshots no longer fit");

        var path=files.PathOf("activation.json");
        Files.Write(path,new{previous="older",next="candidate"});
        var control=new Control(device,files,new TestTime(now),false);
        bool Blocked(Action change)
        {
            try {change();return false;}
            catch(InvalidDataException e) {return e.Message.Contains("updating");}
        }
        check(Blocked(()=>control.Apply("mia",new(policy.Revision,"pause",Paused:true))) &&
            Blocked(()=>control.Import(FamilySettings.From(policy),policy.Revision)) &&
            files.LoadPolicy(device).Revision==policy.Revision,"manual and dashboard policy edits wait for activation");
        history.Save(usage,[],day);
        history.Save(usage,[],day);
        check(history.Day("mia",day).Hours.Sum()==prior &&
            history.Timeline("mia",device.Zone(),requestsOnly:true).Items.Length==1 &&
            history.Requests("mia").Single().Kind=="time","migration preserves the ledger and backfills each old request once");
        File.Delete(path);
        control.Apply("mia",new(policy.Revision,"pause",Paused:true));
        check(files.LoadPolicy(device).Revision==policy.Revision+1,"edits resume when activation completes");

        Run("PRAGMA user_version=90");
        check(Reject(()=>history.Save(usage with {Revision=85},[],day)) && history.Snapshot().Revision==policy.Revision,
            "a newer schema rolls back the entire worker write");
        check(Reject(()=>backups.Create(now)) && backups.List().SequenceEqual([copy.Id]),
            "unrecognized data cannot replace a known good backup");
        static bool Reject(Action action)
        {
            try{action();return false;}catch(InvalidDataException){return true;}
        }
    }
}
