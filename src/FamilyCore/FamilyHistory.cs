using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace FamilyPC;

public record Letter(long Id,string Author,string Body,long At,long? Read);
public record Desired(long Id,string Kind,string Name,long At);
public record Edit(long Id,int Revision,long At,string Actor,string Action,string Child,bool Restorable,string? RequestId);
public record Delta(string Path,string Before,string After);
public record Review(long Id,Delta[] Changes);
public record Recap(int Seconds,int Previous,AppTime[] Apps,AppTime[] Sites,string[] NewApps,string[] NewSites,
    int Requests,int Blocked,int[] Hours,string[] Highlights,DateOnly From,DateOnly To,int Hosted=0,int Joined=0);

public sealed partial class History
{
    private const string HouseholdSchema="""
        CREATE TABLE IF NOT EXISTS letters(id INTEGER PRIMARY KEY, child TEXT NOT NULL, author TEXT NOT NULL,
            body TEXT NOT NULL, at INTEGER NOT NULL, seen INTEGER);
        CREATE INDEX IF NOT EXISTS letters_child ON letters(child,id DESC);
        CREATE TABLE IF NOT EXISTS desired(id INTEGER PRIMARY KEY, child TEXT NOT NULL, kind TEXT NOT NULL,
            name TEXT NOT NULL COLLATE NOCASE, at INTEGER NOT NULL, removed INTEGER);
        CREATE UNIQUE INDEX IF NOT EXISTS wishlist ON desired(child,kind,name) WHERE removed IS NULL;
        CREATE TABLE IF NOT EXISTS edits(id INTEGER PRIMARY KEY, revision INTEGER NOT NULL, at INTEGER NOT NULL, actor TEXT NOT NULL,
            action TEXT NOT NULL, child TEXT NOT NULL, previous TEXT, request TEXT);
        CREATE TABLE IF NOT EXISTS explanations(request TEXT PRIMARY KEY, body TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS weekly(child TEXT NOT NULL, first TEXT NOT NULL, PRIMARY KEY(child,first));
        """;

    public static string Text(string? text,int max=200)
    {
        var value=text?.Trim()??"";
        Guard.That(value.Length>0 && value.Length<=max && !value.Any(char.IsControl),$"Enter 1–{max} characters.");
        return value;
    }

    public Letter[] Letters(string child,long? before=null)
    {
        if(!File.Exists(path))return [];
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        if(!Exists(cmd,"letters"))return [];
        cmd.Parameters.Clear();
        cmd.CommandText="SELECT id,author,body,at,seen FROM letters WHERE child=$c AND id<$before ORDER BY id DESC LIMIT 30";
        cmd.Parameters.AddWithValue("$c",child);
        cmd.Parameters.AddWithValue("$before",before??long.MaxValue);
        using var r=cmd.ExecuteReader();
        List<Letter> rows=[];
        while(r.Read())rows.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetInt64(3),r.IsDBNull(4)?null:r.GetInt64(4)));
        return [..rows];
    }

    public Desired[] Wishes(string child)
    {
        if(!File.Exists(path))return [];
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        if(!Exists(cmd,"desired"))return [];
        cmd.Parameters.Clear();
        cmd.CommandText="SELECT id,kind,name,at FROM desired WHERE child=$c AND removed IS NULL ORDER BY id DESC LIMIT 50";
        cmd.Parameters.AddWithValue("$c",child);
        using var r=cmd.ExecuteReader();
        List<Desired> rows=[];
        while(r.Read())rows.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetInt64(3)));
        return [..rows];
    }

    public string ChildAction(string child,Features f,string action,string? value,DateTimeOffset now)
    {
        using var db=Open(true);
        using var cmd=db.CreateCommand();
        cmd.Parameters.AddWithValue("$c",child);
        cmd.Parameters.AddWithValue("$at",now.ToUnixTimeSeconds());
        if(action is "read" or "unwish")
        {
            Guard.That(action=="read"?f.Messages:f.Wishlist,"This feature is off.");
            Guard.That(long.TryParse(value,out var key),"Choose an item.");
            cmd.Parameters.AddWithValue("$id",key);
            cmd.CommandText=action=="read"?"UPDATE letters SET seen=$at WHERE child=$c AND id=$id AND seen IS NULL":
                "UPDATE desired SET removed=$at WHERE child=$c AND id=$id AND removed IS NULL";
            cmd.ExecuteNonQuery();
            return action=="read"?"Marked as read.":"Removed from wish list.";
        }
        Guard.That(f.Wishlist && action is "wish-site" or "wish-app" or "wish-game","Wish list is off.");
        var name=action=="wish-site"?Guard.Domain(value??""):Text(value,60);
        cmd.Parameters.AddWithValue("$name",name);
        cmd.Parameters.AddWithValue("$kind",action[5..]);
        cmd.CommandText="""
            INSERT OR IGNORE INTO desired(child,kind,name,at) SELECT $c,$kind,$name,$at
            WHERE (SELECT COUNT(*) FROM desired WHERE child=$c AND removed IS NULL)<50
              AND (SELECT COUNT(*) FROM desired WHERE child=$c AND at>$at-3600)<20
            """;
        return cmd.ExecuteNonQuery()==1?"Added to your wish list.":"Already saved or the wish list is full.";
    }

    public void Send(string child,string actor,string? body,DateTimeOffset now)
    {
        using var db=Open(true);
        using var cmd=db.CreateCommand();
        cmd.CommandText="INSERT INTO letters(child,author,body,at) VALUES($c,$actor,$body,$at)";
        cmd.Parameters.AddWithValue("$c",child);
        cmd.Parameters.AddWithValue("$actor",actor);
        cmd.Parameters.AddWithValue("$body",Text(body,400));
        cmd.Parameters.AddWithValue("$at",now.ToUnixTimeSeconds());
        cmd.ExecuteNonQuery();
    }

    // The policy writer holds the cross-process revision lock until the audit entry commits.
    internal void SaveEdit(Policy before,Policy after,string actor,string action,string child,string? request,
        DateTimeOffset now,Action write)
    {
        if(!File.Exists(path)){write();return;}
        using var db=Open(true);
        using var tx=db.BeginTransaction();
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText=HouseholdSchema;
        cmd.ExecuteNonQuery();
        string? previous=null;
        if((before.Plan.Undo || after.Plan.Undo) && SettingsDiff.Between(before,after).Count>0)
            previous=JsonSerializer.Serialize(FamilySettings.From(before),Files.Json);
        cmd.CommandText="INSERT INTO edits(revision,at,actor,action,child,previous,request) VALUES($revision,$at,$actor,$action,$child,$before,$request)";
        cmd.Parameters.AddWithValue("$revision",after.Revision);
        cmd.Parameters.AddWithValue("$at",now.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$actor",actor);
        cmd.Parameters.AddWithValue("$action",action);
        cmd.Parameters.AddWithValue("$child",child);
        cmd.Parameters.AddWithValue("$before",(object?)previous??DBNull.Value);
        cmd.Parameters.AddWithValue("$request",(object?)request??DBNull.Value);
        cmd.ExecuteNonQuery();
        write();
        tx.Commit();
    }

    public Edit[] Edits(long? before=null)
    {
        if(!File.Exists(path))return [];
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        if(!Exists(cmd,"edits"))return [];
        cmd.Parameters.Clear();
        cmd.CommandText="SELECT id,revision,at,actor,action,child,previous IS NOT NULL,request FROM edits WHERE id<$before ORDER BY id DESC LIMIT 50";
        cmd.Parameters.AddWithValue("$before",before??long.MaxValue);
        using var r=cmd.ExecuteReader();
        List<Edit> rows=[];
        while(r.Read())rows.Add(new(r.GetInt64(0),r.GetInt32(1),r.GetInt64(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetBoolean(6),
            r.IsDBNull(7)?null:r.GetString(7)));
        return [..rows];
    }

    // Compare against the current state. Arrays (including schedules) are one atomic choice.
    public (Review Preview,FamilySettings Settings) ReviewEdit(long key,Policy policy,string[]? selected=null)
    {
        Guard.That(policy.Plan.Undo,"Configuration restore is off.");
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT previous FROM edits WHERE id=$key";
        cmd.Parameters.AddWithValue("$key",key);
        if(cmd.ExecuteScalar() is not string text)throw new InvalidDataException("No saved settings for this change.");
        var old=JsonNode.Parse(text)!.AsObject();
        var next=JsonSerializer.SerializeToNode(FamilySettings.From(policy),Files.Json)!.AsObject();
        List<Delta> changes=[];
        void Diff(JsonObject target,JsonObject source,string prefix)
        {
            foreach(var name in target.Select(p=>p.Key).Union(source.Select(p=>p.Key)).ToArray())
            {
                string path=prefix.Length==0?name:prefix+" / "+name;
                var current=target[name];
                var restore=source[name];
                if(current is JsonObject a && restore is JsonObject b){Diff(a,b,path);continue;}
                if(JsonNode.DeepEquals(current,restore))continue;
                changes.Add(new(path,current?.ToJsonString()??"—",restore?.ToJsonString()??"—"));
                if(selected!=null && !selected.Contains(path))continue;
                if(source.ContainsKey(name))target[name]=restore?.DeepClone();else target.Remove(name);
            }
        }
        Diff(next,old,"");
        Guard.That(selected==null || selected.Length>0 && selected.All(k=>changes.Any(c=>c.Path==k)),"Check the selected changes.");
        return (new(key,[..changes]),next.Deserialize<FamilySettings>(Files.Json)!);
    }

    static DateOnly WeekStart(DateOnly date)=>date.AddDays(-((int)date.DayOfWeek+6)%7);

    public void Weekly(string id,DateOnly today,DateTimeOffset now)
    {
        var first=WeekStart(today);
        using var db=Open(true);
        using var tx=db.BeginTransaction();
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="INSERT OR IGNORE INTO weekly VALUES ($id,$day)";
        cmd.Parameters.AddWithValue("$id",id);
        cmd.Parameters.AddWithValue("$day",DayKey(first));
        if(cmd.ExecuteNonQuery()==1)Append(cmd,id,"digest","week","",now);
        tx.Commit();
    }
}
public sealed partial class History
{
    public Recap Digest(string child,DateOnly end,TimeZoneInfo zone)
    {
        Guard.That(end.DayNumber>=14 && end<DateOnly.MaxValue,"Check the date.");
        var start=end.AddDays(-6);
        var report=Report(child,start,end,size:1);
        var current=report.Current;
        var previous=report.Previous;
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        bool hasGroupTime=Exists(cmd,"family_seconds");
        cmd.Parameters.Clear();
        cmd.Parameters.AddWithValue("$c",child);
        cmd.Parameters.AddWithValue("$first",DayKey(start));
        cmd.Parameters.AddWithValue("$last",DayKey(end));
        string[] New(string table,string key)
        {
            cmd.CommandText=$"""
                SELECT {key} FROM {table} WHERE child=$c AND day BETWEEN $first AND $last AND {key}!=''
                EXCEPT SELECT {key} FROM {table} WHERE child=$c AND day<$first ORDER BY 1 LIMIT 50
                """;
            List<string> rows=[];
            using var r=cmd.ExecuteReader();
            while(r.Read())rows.Add(r.GetString(0));
            return [..rows];
        }
        int Count(string events)
        {
            cmd.CommandText=$"SELECT COUNT(*) FROM timeline WHERE child=$c AND at>=$from AND at<$to AND event IN ({events})";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
        cmd.Parameters.AddWithValue("$from",StartOf(start,zone));
        cmd.Parameters.AddWithValue("$to",StartOf(end.AddDays(1),zone));
        int hosted=0,joined=0;
        if(hasGroupTime)
        {
            cmd.CommandText="""
                SELECT kind,SUM(seconds) FROM family_seconds
                WHERE child=$c AND day BETWEEN $first AND $last AND kind IN ('hosted','together')
                GROUP BY kind
                """;
            using var rows=cmd.ExecuteReader();
            while(rows.Read())
                if(rows.GetString(0)=="hosted")hosted=rows.GetInt32(1);else joined=rows.GetInt32(1);
        }
        List<string> highlights=[];
        int delta=current.Total-previous.Total;
        if(previous.Total>0 && Math.Abs(delta)>=Math.Max(1800,previous.Total/4))
            highlights.Add($"{Math.Abs(delta)/60} minutes {(delta>0?"more":"less")} than the preceding week (at least 25% change).");
        for(int i=0;i<24;i++)
            if(current.Hours[i]>=1800 && previous.Hours[i]==0)highlights.Add($"New activity around {i:00}:00 · {current.Hours[i]/60} minutes");
        return new(current.Total,previous.Total,current.Apps,current.Websites,New("activity","app"),New("sites","host"),
            Count("'requested','cutoff'"),Count("'blocked'"),current.Hours,[..highlights],start,end,hosted,joined);
    }
}
