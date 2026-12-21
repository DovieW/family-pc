using Microsoft.Data.Sqlite;

namespace FamilyPC;

public record Entry(string Child,string Kind,string Key,int Seconds);
public record Segment(long At,string Profile,string Category,string? Joint,string Members,bool Detailed,Entry[] Entries);

// Daily adjustments are additive to the original, unmodified physical-console totals.
// A negative adjustment represents exempt time or time funded by a pool. A positive one is
// personal time spent at a sibling's screen. Neither duplicates a physical sample.
public sealed class DayLedger(DateOnly day)
{
    public DateOnly Day=>day;
    readonly Dictionary<(string,string,string),int> counts=[];
    public int Get(string child,string kind,string key="")=>counts.GetValueOrDefault((child,kind,key));
    public void Set(string child,string kind,string key,int seconds)=>counts[(child,kind,key)]=seconds;
    public int Regular(string id,int physical)=>Math.Max(0,physical+Get(id,"offset"));
    public void Add(IEnumerable<Entry> items)
    {
        foreach(var e in items)Set(e.Child,e.Kind,e.Key,Get(e.Child,e.Kind,e.Key)+e.Seconds);
    }
    public void IncludeGuests(string id,string kind,Dictionary<string,int> seconds)
    {
        foreach(var (key,value) in counts)
            if(key.Item1==id && key.Item2==kind)seconds[key.Item3]=seconds.GetValueOrDefault(key.Item3)+value;
    }

    public Segment Allocate(Slice slice,int physicalBefore,Policy policy,DateTimeOffset at,TimeZoneInfo zone)
    {
        var host=slice.Child;
        var joint=BudgetEngine.Session(policy,host,at);
        string[] members=joint?.Members??[host];
        bool funded=joint is {Personal:false};
        List<Entry> items=[];
        void Charge(string id,string kind,string key,int n)
        {
            if(n!=0)items.Add(new(id,kind,key,n));
        }
        var local=TimeZoneInfo.ConvertTime(at,zone).DateTime;
        var seconds=slice.Seconds;
        var state=policy.Resolve(host,at,zone);
        var hostCategory=state.Classify(slice.App,slice.Page?.Page.Host);
        bool detailed=state.Plan.Features.Timeline && state.Rule.Controls.Activity;
        if(joint!=null)Charge(host,"hosted",joint.Pool,seconds);
        if(funded)Charge(host,"pool",joint!.Pool,seconds);
        foreach(var id in members)
        {
            var resolved=id==host?state:policy.Resolve(id,at,zone);
            var opts=resolved.Rule.Controls;
            if(!opts.Activity)continue;
            var category=resolved.Classify(slice.App,slice.Page?.Page.Host);
            if(resolved.Plan.Features.Budgets)
                Charge(id,"category",category?.Id??"other",seconds);
            if(id!=host)
            {
                if(slice.App.Length>0)Charge(id,"guestApp",slice.App,seconds);
                if(opts.WebHistory && slice.Page!=null)Charge(id,"guestSite",slice.Page.Page.Host,seconds);
                Charge(id,"together",joint!.Pool,seconds);
            }
            bool free=funded || resolved.Exempt(category,slice.App,slice.Page?.Page.Host);
            int charge=free?0:seconds;
            int used=Regular(id,id==host?physicalBefore:Get(id,"physical"));
            if(charge>0 && resolved.Plan.Features.Shared && policy.Plan.Pool(id) is {} pool)
            {
                int n=charge;
                if(pool.Mode=="extra")
                {
                    n=opts.DailyLimit?Math.Max(0,charge-resolved.Rule.At(local,used,at).Remaining):0;
                    // Once billed to the extra pool these seconds should not
                    // consume a later personal top-up or a larger profile.
                    charge-=n;
                }
                Charge(id,"pool",pool.Id,n);
            }
            Charge(id,"offset","",charge-(id==host?seconds:0));
        }
        Set(host,"physical","",physicalBefore+seconds);
        Add(items);
        return new(at.ToUnixTimeSeconds(),state.Name,hostCategory?.Name??"Other",joint?.Id,
            joint==null?"":string.Join(",",members),detailed,[..items]);
    }
}

public record ActivitySpan(long Id,long At,int Seconds,string App,string? Site,string Profile,string Category,string[] Members);
public sealed partial class History
{
    const string FamilySchema="""
        CREATE TABLE IF NOT EXISTS family_seconds(
            day TEXT NOT NULL, child TEXT NOT NULL, kind TEXT NOT NULL, name TEXT NOT NULL, seconds INTEGER NOT NULL,
            PRIMARY KEY(day,child,kind,name)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS spans(
            id INTEGER PRIMARY KEY, child TEXT NOT NULL, day TEXT NOT NULL, at INTEGER NOT NULL, seconds INTEGER NOT NULL,
            app TEXT NOT NULL, site TEXT, profile TEXT NOT NULL, category TEXT NOT NULL, session TEXT, members TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS spans_day ON spans(child,day,id DESC);
        """;
    static bool Exists(SqliteCommand cmd,string name)
    {
        cmd.Parameters.Clear();
        cmd.CommandText="SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name";
        cmd.Parameters.AddWithValue("$name",name);
        return cmd.ExecuteScalar()!=null;
    }

    public DayLedger Ledger(DateOnly day,Usage usage)
    {
        var ledger=new DayLedger(day);
        foreach(var id in usage.Days.Keys)ledger.Set(id,"physical","",usage.Seconds(id,day));
        if(!File.Exists(path))return ledger;
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        if(!Exists(cmd,"family_seconds"))return ledger;
        cmd.Parameters.Clear();
        cmd.CommandText="SELECT child,kind,name,seconds FROM family_seconds WHERE day=$d";
        cmd.Parameters.AddWithValue("$d",DayKey(day));
        using var reader=cmd.ExecuteReader();
        while(reader.Read())ledger.Set(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetInt32(3));
        return ledger;
    }

    static void SaveSegment(SqliteCommand cmd,Slice slice,Segment data)
    {
        foreach(var entry in data.Entries)
        {
            cmd.Parameters.Clear();
            cmd.CommandText="""
                INSERT INTO family_seconds VALUES ($day,$child,$kind,$key,$n)
                ON CONFLICT(day,child,kind,name) DO UPDATE SET seconds=seconds+excluded.seconds
                """;
            cmd.Parameters.AddWithValue("$day",DayKey(slice.Day));
            cmd.Parameters.AddWithValue("$child",entry.Child);
            cmd.Parameters.AddWithValue("$kind",entry.Kind);
            cmd.Parameters.AddWithValue("$key",entry.Key);
            cmd.Parameters.AddWithValue("$n",entry.Seconds);
            cmd.ExecuteNonQuery();
        }
        if(!data.Detailed)return;
        cmd.Parameters.Clear();
        cmd.Parameters.AddWithValue("$day",DayKey(slice.Day));
        cmd.Parameters.AddWithValue("$child",slice.Child);
        cmd.Parameters.AddWithValue("$at",data.At);
        cmd.Parameters.AddWithValue("$n",slice.Seconds);
        cmd.Parameters.AddWithValue("$app",slice.App);
        cmd.Parameters.AddWithValue("$site",(object?)slice.Page?.Page.Host??DBNull.Value);
        cmd.Parameters.AddWithValue("$profile",data.Profile);
        cmd.Parameters.AddWithValue("$category",data.Category);
        cmd.Parameters.AddWithValue("$joint",(object?)data.Joint??DBNull.Value);
        cmd.Parameters.AddWithValue("$members",data.Members);
        cmd.CommandText="""
            UPDATE spans SET seconds=seconds+$n WHERE id=(SELECT id FROM spans WHERE child=$child AND day=$day ORDER BY id DESC LIMIT 1)
                AND at+seconds=$at AND app=$app AND site IS $site AND profile=$profile AND category=$category
                AND session IS $joint AND members=$members
            """;
        if(cmd.ExecuteNonQuery()!=0)return;
        cmd.CommandText="""
            INSERT INTO spans(child,day,at,seconds,app,site,profile,category,session,members)
            VALUES($child,$day,$at,$n,$app,$site,$profile,$category,$joint,$members)
            """;
        cmd.ExecuteNonQuery();
    }

    public ActivitySpan[] Spans(string child,DateOnly day,long? before=null)
    {
        if(!File.Exists(path))return [];
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        if(!Exists(cmd,"spans"))return [];
        cmd.Parameters.Clear();
        cmd.CommandText="""
            SELECT id,at,seconds,app,site,profile,category,members FROM spans
            WHERE child=$child AND day=$day AND id<$before ORDER BY id DESC LIMIT 100
            """;
        cmd.Parameters.AddWithValue("$child",child);
        cmd.Parameters.AddWithValue("$day",DayKey(day));
        cmd.Parameters.AddWithValue("$before",before??long.MaxValue);
        using var r=cmd.ExecuteReader();
        List<ActivitySpan> rows=[];
        while(r.Read())rows.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetInt32(2),r.GetString(3),
            r.IsDBNull(4)?null:r.GetString(4),r.GetString(5),r.GetString(6),r.GetString(7).Split(',',StringSplitOptions.RemoveEmptyEntries)));
        return [..rows];
    }
}
