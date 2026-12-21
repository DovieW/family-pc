using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace FamilyPC;

// Only the worker handles product identities. The parent API returns display
// fields, never registry names, paths or Windows uninstall commands.
public sealed record ProductEntry(string Key,InstalledProduct Product);
public sealed record ProductSource(string Name,bool Shared,bool Complete,ProductEntry[] Entries);
public sealed record ProductScan(ProgramSnapshot Snapshot,ProductSource[] Sources);

public sealed partial class History
{
    private const string ProgramSchema="""
        CREATE TABLE IF NOT EXISTS program_scans (
            child TEXT NOT NULL, source TEXT NOT NULL, checked INTEGER NOT NULL,
            payload TEXT NOT NULL, paused INTEGER NOT NULL DEFAULT 0, PRIMARY KEY(child,source));
        CREATE INDEX IF NOT EXISTS program_events ON timeline(child,seq DESC) WHERE kind='product';
        """;

    private static bool HasProducts(SqliteCommand cmd)
    {
        cmd.CommandText="SELECT 1 FROM sqlite_master WHERE type='table' AND name='program_scans'";
        return cmd.ExecuteScalar()!=null;
    }

    // A push contains a sequence number, never a household identifier.
    // Resolve it only after the dashboard has verified the paired phone.
    public FamilyEvent? ProgramEvent(Device device,long id)
    {
        if(id<=0 || !File.Exists(path))return null;
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="PRAGMA user_version";
        if(Convert.ToInt64(cmd.ExecuteScalar())<2)return null;
        cmd.CommandText="""
            SELECT seq,child,event,kind,target,at,note,request_id FROM timeline
            WHERE seq=$id AND kind='product' AND event IN ('installed','updated','removed')
            """;
        cmd.Parameters.AddWithValue("$id",id);
        using var reader=cmd.ExecuteReader();
        if(!reader.Read())return null;
        var item=ReadEvent(reader);
        return item.Child.Length==0 || device.Children.Any(child=>child.Id==item.Child)?item:null;
    }

    public ProgramSnapshot? Inventory(string child)
    {
        if(!File.Exists(path))return null;
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        if(!HasProducts(cmd))return null;
        cmd.CommandText="SELECT payload FROM program_scans WHERE child=$child AND source='overview' AND paused=0";
        cmd.Parameters.AddWithValue("$child",child);
        return cmd.ExecuteScalar() is string data?JsonSerializer.Deserialize<ProgramSnapshot>(data,Files.Json):null;
    }

    // Turning collection back on always starts a fresh comparison. History
    // is permanent, including the events recorded before this pause.
    public void PauseInventory()
    {
        if(!File.Exists(path))return;
        using var db=Open(true);
        using var cmd=db.CreateCommand();
        if(!HasProducts(cmd))return;
        cmd.CommandText="UPDATE program_scans SET paused=1 WHERE paused=0";
        cmd.ExecuteNonQuery();
    }

    public void SaveInventory(string child,ProductScan scan)
    {
        using var db=Open(true);
        using var tx=db.BeginTransaction();
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText=ProgramSchema;
        cmd.ExecuteNonQuery();
        DateTimeOffset now=scan.Snapshot.Updated;
        void Store(string owner,string source,string json)
        {
            cmd.Parameters.Clear();
            cmd.CommandText="""
                INSERT INTO program_scans(child,source,checked,payload,paused)
                VALUES($child,$source,$at,$data,0) ON CONFLICT(child,source)
                DO UPDATE SET checked=$at,payload=$data,paused=0
                """;
            cmd.Parameters.AddWithValue("$child",owner);
            cmd.Parameters.AddWithValue("$source",source);
            cmd.Parameters.AddWithValue("$at",now.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$data",json);
            cmd.ExecuteNonQuery();
        }
        foreach(var source in scan.Sources)
        {
            // Missing permissions, unloaded profiles, truncation or duplicate
            // identities can never establish or replace an install baseline.
            if(!source.Complete || source.Entries.DistinctBy(p=>p.Key,StringComparer.OrdinalIgnoreCase).Count()!=source.Entries.Length)
                continue;
            string owner=source.Shared?"":child;
            cmd.Parameters.Clear();
            cmd.CommandText="SELECT payload FROM program_scans WHERE child=$c AND source=$s AND paused=0";
            cmd.Parameters.AddWithValue("$c",owner);
            cmd.Parameters.AddWithValue("$s",source.Name);
            var json=JsonSerializer.Serialize(source.Entries,Files.Json);
            if(cmd.ExecuteScalar() is string previous)
            {
                if(previous==json)continue;
                var prior=JsonSerializer.Deserialize<ProductEntry[]>(previous,Files.Json)??[];
                CompareProducts(cmd,owner,prior,source.Entries,now);
            }
            Store(owner,source.Name,json);
        }
        Store(child,"overview",JsonSerializer.Serialize(scan.Snapshot,Files.Json));
        tx.Commit();
    }

    private static void CompareProducts(SqliteCommand cmd,string child,ProductEntry[] before,ProductEntry[] after,DateTimeOffset now)
    {
        var previous=before.ToDictionary(p=>p.Key,p=>p.Product,StringComparer.OrdinalIgnoreCase);
        var current=after.ToDictionary(p=>p.Key,p=>p.Product,StringComparer.OrdinalIgnoreCase);
        static (string,string?,string?) Identity(InstalledProduct p)=>(p.Name,p.Publisher,p.Architecture);
        void Record(string action,InstalledProduct product,InstalledProduct? old=null)
        {
            string? version=old!=null && old.Version!=product.Version?
                $"{old.Version??"unknown"} → {product.Version??"unknown"}":product.Version;
            var detail=string.Join(" · ",new[]{product.Source,product.Architecture,product.Publisher,version,
                product.ReviewedApp==null?null:product.ReviewedApp+".exe",
                old!=null && old.Name!=product.Name?"Previously "+old.Name:null}.Where(x=>!string.IsNullOrEmpty(x)));
            Append(cmd,child,action,"product",product.Name,now,detail);
        }
        void Update(InstalledProduct old,InstalledProduct product)
        {
            // Editing the local review list by itself is not a software update.
            if(old with {ReviewedApp=product.ReviewedApp}!=product)Record("updated",product,old);
        }
        foreach(var key in current.Keys.Intersect(previous.Keys,StringComparer.OrdinalIgnoreCase).ToArray())
        {
            Update(previous[key],current[key]);
            previous.Remove(key);
            current.Remove(key);
        }
        // An installer can change its registry key during an upgrade. Pair
        // only unambiguous matches within the same Windows inventory source.
        var matches=previous.GroupBy(p=>Identity(p.Value)).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
        foreach(var entry in current.GroupBy(p=>Identity(p.Value)).Where(g=>g.Count()==1).Select(g=>g.Single()).ToArray())
        {
            if(!matches.TryGetValue(Identity(entry.Value),out var prior))continue;
            Update(prior.Value,entry.Value);
            previous.Remove(prior.Key);
            current.Remove(entry.Key);
        }
        foreach(var product in previous.Values)Record("removed",product);
        foreach(var product in current.Values)Record("installed",product);
    }
}
