using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;

namespace FamilyPC;

internal sealed record BackupInfo(string Id,DateTimeOffset At,long Bytes,int Revision);
internal sealed record BackupStatus(BackupInfo? Verified,DateTimeOffset Attempt,string State,int Count);
internal sealed record SnapshotHeader(BackupInfo Info,FamilySettings Settings,Dictionary<string,string> Accounts);
internal sealed class Backups(Files files,LocalVault vault,Func<long>? freeBytes=null)
{
    private const int Chunk=1024*1024;
    private const string Stamp="yyyyMMdd-HHmmss";
    private string Folder=>vault.PathOf("backups");
    private string Database=>files.PathOf("reports/family.db");
    private string Status=>files.PathOf("backup-status.json");
    private long Available=>freeBytes?.Invoke()??HistorySpace.Available(Database);

    private string PathFor(string id)
    {
        Guard.That(Regex.IsMatch(id,@"\A\d{8}-\d{6}-[0-9a-f]{32}\z"),"Choose a local snapshot ID.");
        return Path.Combine(Folder,id+".fpc");
    }
    private IDataProtector Seal(string id,long index)=>vault.Purpose($"snapshot.{id}.{index.ToString(CultureInfo.InvariantCulture)}");

    private SnapshotHeader Decode(string source,string id,string? destination)
    {
        using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var reader=new BinaryReader(input);
        byte[] Read(long index)
        {
            var size=reader.ReadInt32();
            Guard.That(size is >0 and <=(Chunk+65536) && size<=input.Length-input.Position,"Incomplete snapshot.");
            return Seal(id,index).Unprotect(reader.ReadBytes(size));
        }
        var header=JsonSerializer.Deserialize<SnapshotHeader>(Read(-1),Files.Json) ?? throw new InvalidDataException("Snapshot metadata unavailable.");
        var device=files.LoadDevice();
        Guard.That(header.Info.Id==id && header.Info.Bytes>0 && header.Accounts.Count==device.Children.Length &&
            device.Children.All(c=>header.Accounts.GetValueOrDefault(c.Id)==c.Sid),"Snapshot enrollment differs from this PC.");
        _=header.Settings.Merge(Blank(device),device);
        if(destination==null)return header;
        HistorySpace.Ensure(Available,header.Info.Bytes,1);
        using(var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            long left=header.Info.Bytes;
            for(long i=0;left>0;i++)
            {
                var frame=Read(i);
                Guard.That(frame.Length==Math.Min(left,Chunk),"Incomplete database.");
                output.Write(frame);
                left-=frame.Length;
            }
            Guard.That(input.Position==input.Length,"Unexpected snapshot data.");
            output.Flush(true);
        }
        new History(destination).CheckIntegrity();
        return header;
    }

    private static Policy Blank(Device device)=>new(1,device.Children.ToDictionary(c=>c.Id,
        c=>new Rule(new(0,"08:00","20:00"),new(0,"08:00","20:00"),[])));
    private string Temp()=>vault.PathOf("check-"+Guid.NewGuid().ToString("N")+".tmp");
    internal BackupInfo Verify(string id)
    {
        var tmp=Temp();
        try{return Decode(PathFor(id),id,tmp).Info;}
        finally{File.Delete(tmp);}
    }
    private static string IdAt(DateTimeOffset now)=>now.UtcDateTime.ToString(Stamp,CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N");
    private string[] Ids()=>!Directory.Exists(Folder)?[]:[..Directory.EnumerateFiles(Folder,"*.fpc")
        .Select(p=>Path.GetFileNameWithoutExtension(p)).Where(id=>Regex.IsMatch(id,@"\A\d{8}-\d{6}-[0-9a-f]{32}\z"))
        .OrderDescending(StringComparer.Ordinal)];

    public string[] List()=>Ids();
    internal static HashSet<string> Rotation(IEnumerable<string> ids)
    {
        var valid=ids.Where(id=>id.Length>=15 && DateTime.TryParseExact(id[..15],Stamp,CultureInfo.InvariantCulture,
            DateTimeStyles.None,out _)).OrderDescending(StringComparer.Ordinal)
            .Select(id=>(id,day:DateOnly.ParseExact(id[..8],"yyyyMMdd",CultureInfo.InvariantCulture))).ToArray();
        return valid.DistinctBy(p=>p.day).Take(14)
            .Concat(valid.DistinctBy(p=>p.day.DayNumber/7).Take(8))
            .Concat(valid.DistinctBy(p=>(p.day.Year,p.day.Month)).Take(12))
            .Select(i=>i.id).ToHashSet();
    }

    public BackupInfo Create(DateTimeOffset now,bool rotate=true)
    {
        // The source copy and encrypted output coexist. Verification reuses the copy's space.
        HistorySpace.Ensure(Available,HistorySpace.Size(Database),2);
        Directory.CreateDirectory(Folder);
        var id=IdAt(now);
        var path=PathFor(id);
        string tmp=Temp(),staged=Temp();
        try
        {
            var device=files.LoadDevice();
            var policy=files.LoadPolicy(device);
            files.History.CopyTo(tmp);
            new History(tmp).PrepareCopy(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,device.Zone()).Date));
            Guard.That(files.LoadPolicy(device).Revision==policy.Revision,"Rules changed while backing up. Try again.");
            var info=new BackupInfo(id,now,new FileInfo(tmp).Length,policy.Revision);
            var header=new SnapshotHeader(info,FamilySettings.From(policy),device.Children.ToDictionary(c=>c.Id,c=>c.Sid));
            using(var input=File.OpenRead(tmp))
            using(var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new BinaryWriter(output))
            {
                void Write(byte[] bytes,long index)
                {
                    var frame=Seal(id,index).Protect(bytes);
                    writer.Write(frame.Length);
                    writer.Write(frame);
                }
                Write(JsonSerializer.SerializeToUtf8Bytes(header,Files.Json),-1);
                var buffer=new byte[Chunk];
                for(long i=0;input.Position<input.Length;i++)
                {
                    int size=(int)Math.Min(input.Length-input.Position,Chunk);
                    input.ReadExactly(buffer.AsSpan(0,size));
                    Write(size==Chunk?buffer:buffer[..size],i);
                }
                writer.Flush();output.Flush(true);
            }
            File.Delete(tmp);
            _=Decode(staged,id,tmp);
            File.Move(staged,path);
            if(rotate)
            {
                string[] ids=Ids();
                var keep=Rotation(ids);
                foreach(var old in ids.Where(x=>x!=id && !keep.Contains(x)))
                    if(!File.Exists(PathFor(old)+".keep"))File.Delete(PathFor(old));
            }
            else File.WriteAllText(path+".keep","Pre-restore copy");
            Files.Write(Status,new BackupStatus(info,now,"Verified",Ids().Length));
            return info;
        }
        finally{File.Delete(tmp);File.Delete(staged);}
    }

    private sealed record RestorePlan(string Id,bool RestoreSettings,bool HadSafetyCopy);
    private string Journal=>vault.PathOf("restore.json");
    internal string? Restore(string id,bool settings,DateTimeOffset now)
    {
        Guard.That(!File.Exists(Journal),"Finish the pending restore first.");
        var restore=Verify(id);
        // A safety copy (or damaged original), decoded database and replacement
        // must fit before creating the restartable restore journal.
        HistorySpace.Ensure(Available-HistorySpace.Size(Database),restore.Bytes,2);
        Guard.That(!File.Exists(Database+"-wal") && !File.Exists(Database+"-journal"),"Finish SQLite recovery before restoring.");
        BackupInfo? safety=null;
        var healthy=false;
        try{files.History.CheckIntegrity();_=files.LoadPolicy(files.LoadDevice());healthy=true;}
        catch(Exception e) when(e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or FileNotFoundException or JsonException){}
        if(healthy)safety=Create(now,false);
        if(!settings)_=files.LoadPolicy(files.LoadDevice());
        if(safety!=null)HistorySpace.Ensure(Available,restore.Bytes,2);
        Files.Write(Journal,new RestorePlan(id,settings,safety!=null),false);
        Resume();
        return safety?.Id;
    }

    // The offline restore journal survives a power loss. Each replacement is
    // atomic and restartable. Session credentials are never copied from a backup.
    internal void Resume()
    {
        if(!File.Exists(Journal))return;
        var job=Files.Read<RestorePlan>(Journal);
        string tmp=Temp();
        try
        {
            var header=Decode(PathFor(job.Id),job.Id,tmp);
            HistorySpace.Ensure(Available,header.Info.Bytes,1);
            var device=files.LoadDevice();
            Policy? updated=null;
            if(job.RestoreSettings)
            {
                Policy current;
                try{current=files.LoadPolicy(device);}
                catch(Exception e) when(e is FileNotFoundException or JsonException or InvalidDataException)
                {current=Blank(device);}
                updated=header.Settings.Merge(current,device);
            }
            if(File.Exists(Database) && !job.HadSafetyCopy)
            {
                // Preserve damaged originals for manual repair, outside the web service ACL.
                var damaged=vault.PathOf("quarantine-"+job.Id+".db");
                if(!File.Exists(damaged))File.Copy(Database,damaged);
            }
            string target=Database+".recovering";
            File.Copy(tmp,target,true);
            File.Move(target,Database,true);
            if(updated!=null)Files.Write(files.PolicyFile,updated);
            files.History.CheckIntegrity();
            _=files.LoadPolicy(device);
            files.ResetNotifications();
            File.Delete(Journal);
        }
        finally{File.Delete(tmp);}
    }

    internal void Failed(DateTimeOffset now)
    {
        BackupInfo? prior=null;
        try{prior=Files.Read<BackupStatus>(Status).Verified;}catch(Exception){}
        Files.Write(Status,new BackupStatus(prior,now,"Check · Verification failed",Ids().Length));
    }

    internal static string Summary(Files files,DateTimeOffset now)
    {
        if(!File.Exists(files.PathOf("backup-status.json")))return "Waiting for the first verified backup";
        var status=Files.Read<BackupStatus>(files.PathOf("backup-status.json"));
        if(status.Verified==null || status.State!="Verified")return "Check · Last local backup failed";
        var age=now-status.Verified.At;
        return (age.TotalHours is < -1 or >36?"Check · ":"")+$"Verified {status.Verified.At.LocalDateTime:g} · {status.Count} on this PC";
    }
}
