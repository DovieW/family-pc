using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace FamilyPC;

// The extension filters on-device first. Repeat at the worker boundary before
// any data reaches disk. Never accept arbitrary schemes, URL userinfo or POST data.
public sealed record PageInfo(string Host,string? Url,string? Title)
{
    private static readonly Regex Sensitive=new(
        @"(?:access.?token|refresh.?token|id.?token|bearer|password|passwd|pwd|token|session|secret|signature|authorization|client.?secret|credential|(?:^|[^\w])(?:code|auth|key|api.?key|jwt|state|ticket|sso|sig|sid|otp|pin|assertion|samlresponse|pass|reset|verify|nonce)(?:$|[^\w]))",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex Opaque=new(@"[A-Za-z0-9_\-]{40,}|eyJ[A-Za-z0-9_\-]{8,}\.",RegexOptions.NonBacktracking);

    public static PageInfo? Parse(string? url,string? title,bool full)
    {
        if (url==null || url.Length>8192 || !Uri.TryCreate(url,UriKind.Absolute,out var u) ||
            u.Scheme is not ("http" or "https") || u.HostNameType!=UriHostNameType.Dns) return null;
        string host;
        try { host=Guard.Domain(u.IdnHost); }
        catch(Exception e) when(e is InvalidDataException or UriFormatException) { return null; }
        if (!full || url.Length>4096) return new(host,null,null);
        var stripped = new UriBuilder(u){UserName="",Password=""};
        static bool Private(string raw)
        {
            var text=Uri.UnescapeDataString(Uri.UnescapeDataString(raw.Replace('+',' ')));
            return Sensitive.IsMatch(text) || Opaque.IsMatch(text) || text.Any(char.IsControl) ||
                text.Contains("://",StringComparison.Ordinal);
        }
        if(Private(u.AbsolutePath))return new(host,null,null);
        stripped.Query=string.Join('&',u.Query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries)
            .Where(item=>!Private(item)));
        if(Private(u.Fragment))stripped.Fragment="";
        var safeTitle=title==null || Private(title) || title.Contains('@') ? null : title.Trim();
        if (safeTitle?.Length>320) safeTitle=safeTitle[..320];
        return new(host,stripped.Uri.AbsoluteUri,safeTitle);
    }
}

public sealed record PageSample(string Id, DateTimeOffset At, PageInfo Page, bool Blocked=false);
public sealed record Visit(long Id,DateTimeOffset At,string Host,string? Url,string? Title,int Seconds,bool Blocked);
public sealed record ActivitySummary(int Total,AppTime[] Apps,AppTime[] Websites,int[] Hours);
public sealed record ActivityReport(DateOnly From,DateOnly To,ActivitySummary Current,ActivitySummary Previous,
    Visit[] Visits,long? Before);

public sealed partial class History
{
    private const string BrowsingSchema="""
        CREATE TABLE IF NOT EXISTS visits(
          seq INTEGER PRIMARY KEY,child TEXT NOT NULL,visit TEXT NOT NULL,at INTEGER NOT NULL,day TEXT NOT NULL,
          host TEXT NOT NULL,url TEXT,title TEXT,seconds INTEGER NOT NULL,blocked INTEGER NOT NULL,
          UNIQUE(child,visit,day));
        CREATE INDEX IF NOT EXISTS visits_child_day ON visits(child,day,seq);
        CREATE INDEX IF NOT EXISTS visits_child_seq ON visits(child,seq DESC);
        CREATE TABLE IF NOT EXISTS sites(child TEXT NOT NULL,day TEXT NOT NULL,hour INTEGER NOT NULL,
          host TEXT NOT NULL,seconds INTEGER NOT NULL, PRIMARY KEY(child,day,hour,host)) WITHOUT ROWID;
        """;

    private static void AddVisit(SqliteCommand cmd,string child,DateOnly day,PageSample visit,int seconds,int hour)
    {
        cmd.Parameters.Clear();
        cmd.CommandText="""
            INSERT INTO visits(child,visit,at,day,host,url,title,seconds,blocked)
              VALUES($child,$id,$at,$day,$host,$url,$title,$s,$blocked)
            ON CONFLICT(child,visit,day) DO UPDATE SET seconds=seconds+excluded.seconds,title=COALESCE(excluded.title,title)
            """;
        cmd.Parameters.AddWithValue("$child",child);
        cmd.Parameters.AddWithValue("$day",DayKey(day));
        cmd.Parameters.AddWithValue("$id",visit.Id);
        cmd.Parameters.AddWithValue("$at",visit.At.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$host",visit.Page.Host);
        cmd.Parameters.AddWithValue("$url",(object?)visit.Page.Url??DBNull.Value);
        cmd.Parameters.AddWithValue("$title",(object?)visit.Page.Title??DBNull.Value);
        cmd.Parameters.AddWithValue("$blocked",visit.Blocked);
        cmd.Parameters.AddWithValue("$s",seconds);
        cmd.ExecuteNonQuery();
        if(seconds<=0)return;
        cmd.CommandText="""
            INSERT INTO sites(child,day,hour,host,seconds) VALUES($child,$day,$hour,$host,$s)
            ON CONFLICT(child,day,hour,host) DO UPDATE SET seconds=seconds+excluded.seconds
            """;
        cmd.Parameters.AddWithValue("$hour",hour);
        cmd.ExecuteNonQuery();
    }

    public void Seen(string id,PageSample visit,TimeZoneInfo zone)
    {
        using var db=Open(true);
        using var cmd=db.CreateCommand();
        var local=TimeZoneInfo.ConvertTime(visit.At,zone);
        AddVisit(cmd,id,DateOnly.FromDateTime(local.Date),visit,0,local.Hour);
    }

    public Dictionary<string,int> WebsiteSeconds(string id,DateOnly day)
    {
        var result=new Dictionary<string,int>();
        if(!File.Exists(path))return result;
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT host,sum(seconds) FROM sites WHERE child=$c AND day=$d GROUP BY host";
        cmd.Parameters.AddWithValue("$c",id);
        cmd.Parameters.AddWithValue("$d",DayKey(day));
        using var r=cmd.ExecuteReader();
        while(r.Read())result.Add(r.GetString(0),r.GetInt32(1));
        return result;
    }

    public ActivityReport Report(string child,DateOnly from,DateOnly to,long? before=null,string? search=null,int size=50)
    {
        int count=to.DayNumber-from.DayNumber+1;
        Guard.That(count is >0 and <=366 && from.DayNumber>=count && (search?.Length??0)<=128 &&
            (before==null||before>0) && size is >0 and <=100,"Choose a date range up to one year.");
        using var db=Open(false);
        ActivitySummary Summary(DateOnly start,DateOnly end)
        {
            using var cmd=db.CreateCommand();
            cmd.Parameters.AddWithValue("$id",child);
            cmd.Parameters.AddWithValue("$start",DayKey(start));
            cmd.Parameters.AddWithValue("$end",DayKey(end));
            const string where=" WHERE child=$id AND day BETWEEN $start AND $end ";
            int[] hours=new int[24];
            cmd.CommandText="SELECT hour,sum(seconds) FROM activity"+where+"GROUP BY hour";
            using(var reader=cmd.ExecuteReader())
                while(reader.Read())hours[reader.GetInt32(0)]=reader.GetInt32(1);
            AppTime[] Totals(string table,string field)
            {
                cmd.CommandText=$"SELECT {field},sum(seconds) FROM {table}"+where+
                    $"GROUP BY {field} ORDER BY sum(seconds) DESC,{field} LIMIT 200";
                using var reader=cmd.ExecuteReader();
                var result=new List<AppTime>();
                while(reader.Read()) result.Add(new(reader.GetString(0),reader.GetInt32(1)));
                return [..result];
            }
            return new(hours.Sum(),Totals("activity","app"),Totals("sites","host"),hours);
        }
        var current=Summary(from,to);
        var previous=Summary(from.AddDays(-count),from.AddDays(-1));
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            SELECT seq,at,host,url,title,seconds,blocked FROM visits
            WHERE child=$id AND day BETWEEN $start AND $end AND seq<$before
            AND ($q='' OR instr(lower(host),lower($q)) OR instr(lower(url),lower($q)) OR instr(lower(title),lower($q)))
            ORDER BY seq DESC LIMIT $size
            """;
        cmd.Parameters.AddWithValue("$id",child);
        cmd.Parameters.AddWithValue("$start",DayKey(from));
        cmd.Parameters.AddWithValue("$end",DayKey(to));
        cmd.Parameters.AddWithValue("$before",before??long.MaxValue);
        cmd.Parameters.AddWithValue("$q",search?.Trim()??"");
        cmd.Parameters.AddWithValue("$size",size+1);
        using var r=cmd.ExecuteReader();
        var visits=new List<Visit>();
        while(r.Read())visits.Add(new(r.GetInt64(0),DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(1)),r.GetString(2),
            r.IsDBNull(3)?null:r.GetString(3),r.IsDBNull(4)?null:r.GetString(4),r.GetInt32(5),r.GetBoolean(6)));
        return new(from,to,current,previous,[..visits.Take(size)],visits.Count>size?visits[size-1].Id:null);
    }
}
