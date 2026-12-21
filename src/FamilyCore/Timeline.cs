using Microsoft.Data.Sqlite;

namespace FamilyPC;

public sealed record FamilyEvent(long Id,string Child,string Event,string Kind,string Target,DateTimeOffset At,
    string? Note=null,string? RequestId=null);
public sealed record EventPage(FamilyEvent[] Items, long? Before);

public sealed partial class History
{
    private const string TimelineSchema = """
        CREATE TABLE IF NOT EXISTS timeline (
            seq INTEGER PRIMARY KEY, child TEXT NOT NULL, event TEXT NOT NULL,
            kind TEXT NOT NULL, target TEXT NOT NULL, at INTEGER NOT NULL,
            note TEXT, request_id TEXT);
        CREATE INDEX IF NOT EXISTS timeline_day ON timeline(child,at DESC,seq DESC);
        CREATE INDEX IF NOT EXISTS timeline_child ON timeline(child,seq DESC);
        CREATE INDEX IF NOT EXISTS timeline_request ON timeline(request_id) WHERE request_id IS NOT NULL;
        CREATE TABLE IF NOT EXISTS cutoff (child TEXT NOT NULL, day TEXT NOT NULL, PRIMARY KEY(child,day));
        CREATE TABLE IF NOT EXISTS permission_watch (
            child TEXT NOT NULL, kind TEXT NOT NULL, target TEXT NOT NULL, until_s INTEGER NOT NULL,
            PRIMARY KEY(child,kind,target));
        """;

    private static void MigrateHistory(SqliteCommand cmd)
    {
        cmd.CommandText="PRAGMA user_version";
        long version=Convert.ToInt64(cmd.ExecuteScalar());
        if(version>2) throw new InvalidDataException("This history requires a newer release.");
        if(version<2)
        {
            // Old databases have no individual reminder timestamps. Never invent one.
            cmd.CommandText=TimelineSchema+"""
                INSERT INTO timeline(child,event,kind,target,at,request_id)
                SELECT child,'requested',kind,target,created,id FROM requests ORDER BY created,id;
                INSERT INTO timeline(child,event,kind,target,at,request_id)
                SELECT child,status,kind,target,updated,id FROM requests WHERE status!='pending' ORDER BY updated,id;
                PRAGMA user_version=2;
                """;
            cmd.ExecuteNonQuery();
        }
    }

    private static void Append(SqliteCommand cmd, string child,string action,string kind,string target,
        DateTimeOffset at,string? note=null,string? requestId=null)
    {
        cmd.Parameters.Clear();
        cmd.CommandText="INSERT INTO timeline(child,event,kind,target,at,note,request_id) VALUES($c,$e,$k,$t,$a,$n,$r)";
        cmd.Parameters.AddWithValue("$c",child);
        cmd.Parameters.AddWithValue("$e",action);
        cmd.Parameters.AddWithValue("$k",kind);
        cmd.Parameters.AddWithValue("$t",target);
        cmd.Parameters.AddWithValue("$a",at.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$n",(object?)note ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$r",(object?)requestId ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static void RequestEvent(SqliteCommand cmd,string child,string id,string action,DateTimeOffset at,string? note=null)
    {
        cmd.Parameters.Clear();
        cmd.CommandText="SELECT kind,target FROM requests WHERE child=$c AND id=$r";
        cmd.Parameters.AddWithValue("$c",child);
        cmd.Parameters.AddWithValue("$r",id);
        string kind, target;
        using (var reader=cmd.ExecuteReader())
        {
            if(!reader.Read()) throw new InvalidDataException("Request was not saved.");
            kind=reader.GetString(0);
            target=reader.GetString(1);
        }
        Append(cmd,child,action,kind,target,at,note,id);
    }

    public void Event(string child,string action,string kind,string target,DateTimeOffset at,string? note=null)
    {
        using var db=Open(true);
        using var cmd=db.CreateCommand();
        Append(cmd,child,action,kind,target,at,note);
    }

    public void ObservePermissions(Policy policy,DateTimeOffset now,TimeZoneInfo? zone=null)
    {
        using var db=Open(true);
        using var tx=db.BeginTransaction();
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        var changes=new Dictionary<(string Child,string Kind,string Target),long>();
        // Compare an exception against what the saved profile would allow
        // without it, including when a timer ends at a schedule change.
        var rules=policy.Family==null?policy.Rules:policy.Rules.Keys.ToDictionary(
            id=>id,id=>policy.Resolve(id,now,zone??TimeZoneInfo.Utc).Rule);
        foreach(var (id,rule) in rules)
        {
            foreach(var g in rule.Active(now)) changes[(id,g.Kind,g.Target)]=g.Until.ToUnixTimeSeconds();
            if (rule.AllowStorageUntil is {} at && at>now)
                changes[(id,"usb","")]=at.ToUnixTimeSeconds();
        }
        // A daily site budget can be temporarily lifted for an already
        // approved domain. Remember the underlying rule separately so an
        // older worker can still use its original four-column watch table.
        cmd.CommandText="""
            CREATE TABLE IF NOT EXISTS permission_overlay (
                child TEXT NOT NULL, kind TEXT NOT NULL, target TEXT NOT NULL, until_s INTEGER NOT NULL,
                PRIMARY KEY(child,kind,target));
            SELECT w.child,w.kind,w.target,w.until_s,o.child IS NOT NULL FROM permission_watch w
            LEFT JOIN permission_overlay o USING(child,kind,target,until_s)
            """;
        var prior=new Dictionary<(string Child,string Kind,string Target),(long Until,bool Overlay)>();
        using(var reader=cmd.ExecuteReader())
            while(reader.Read())prior[(reader.GetString(0),reader.GetString(1),reader.GetString(2))]=(reader.GetInt64(3),reader.GetBoolean(4));
        cmd.CommandText="DELETE FROM permission_overlay";
        cmd.ExecuteNonQuery();
        foreach(var (key,until) in changes)
        {
            if(!rules[key.Child].StandingAccess(key.Kind,key.Target))continue;
            cmd.Parameters.Clear();
            cmd.CommandText="INSERT INTO permission_overlay VALUES ($c,$k,$t,$u)";
            cmd.Parameters.AddWithValue("$c",key.Child);
            cmd.Parameters.AddWithValue("$k",key.Kind);
            cmd.Parameters.AddWithValue("$t",key.Target);
            cmd.Parameters.AddWithValue("$u",until);
            cmd.ExecuteNonQuery();
        }
        foreach(var (key,(until,overlay)) in prior)
        {
            if(changes.GetValueOrDefault(key)==until){changes.Remove(key);continue;}
            bool expired=until<=now.ToUnixTimeSeconds();
            if(!expired && changes.Remove(key,out long replacement))
            {
                // A longer deadline is continuous access. No revocation or
                // expiration should reach the notification queue in this case.
                Append(cmd,key.Child,replacement>until?"extended":"shortened",key.Kind,key.Target,now);
                cmd.Parameters.Clear();
                cmd.CommandText="UPDATE permission_watch SET until_s=$u WHERE child=$c AND kind=$k AND target=$t";
                cmd.Parameters.AddWithValue("$u",replacement);
                cmd.Parameters.AddWithValue("$c",key.Child);
                cmd.Parameters.AddWithValue("$k",key.Kind);
                cmd.Parameters.AddWithValue("$t",key.Target);
                cmd.ExecuteNonQuery();
                continue;
            }
            bool allowed=rules.TryGetValue(key.Child,out var rule) && rule.StandingAccess(key.Kind,key.Target);
            bool permanent=!overlay && allowed;
            // An extra timer on an unrestricted app or approved site can
            // end without changing access. A real time-limit override still
            // ends, including a cap inherited from the parent domain.
            bool unchanged=(overlay || expired) && allowed && !(key.Kind=="site" &&
                rule!.DomainLimits.Keys.Any(domain=>Rule.MatchesDomain(key.Target,domain)));
            Append(cmd,key.Child,unchanged?"timer ended":expired?"expired":permanent?"made permanent":"revoked",
                key.Kind,key.Target,expired?DateTimeOffset.FromUnixTimeSeconds(until):now,
                unchanged?"The saved rule still allows access.":null);
            cmd.Parameters.Clear();
            cmd.CommandText="DELETE FROM permission_watch WHERE child=$c AND kind=$k AND target=$t";
            cmd.Parameters.AddWithValue("$c",key.Child);
            cmd.Parameters.AddWithValue("$k",key.Kind);
            cmd.Parameters.AddWithValue("$t",key.Target);
            cmd.ExecuteNonQuery();
        }
        foreach(var (key,until) in changes)
        {
            Append(cmd,key.Child,"granted",key.Kind,key.Target,now);
            cmd.Parameters.Clear();
            cmd.CommandText="INSERT INTO permission_watch VALUES ($c,$k,$t,$u)";
            cmd.Parameters.AddWithValue("$c",key.Child);
            cmd.Parameters.AddWithValue("$k",key.Kind);
            cmd.Parameters.AddWithValue("$t",key.Target);
            cmd.Parameters.AddWithValue("$u",until);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public static long StartOf(DateOnly date,TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        while(zone.IsInvalidTime(local))local=local.AddMinutes(1);
        var offset=zone.IsAmbiguousTime(local)?zone.GetAmbiguousTimeOffsets(local).Max():zone.GetUtcOffset(local);
        return new DateTimeOffset(local,offset).ToUnixTimeSeconds();
    }

    public EventPage Timeline(string child,TimeZoneInfo zone,DateOnly? from=null,DateOnly? to=null,long? before=null,
        string? search=null,bool requestsOnly=false,int size=50,bool programsOnly=false,bool blockedOnly=false)
    {
        Guard.That(!(programsOnly && requestsOnly || blockedOnly && (requestsOnly || programsOnly)) && size is >0 and <=100 && (search?.Length ?? 0)<=128 && (before==null || before>0) &&
            (!from.HasValue || !to.HasValue || from<=to) && to!=DateOnly.MaxValue,"Invalid event filter.");
        if (!File.Exists(path)) return new([],null);
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="PRAGMA user_version";
        if (Convert.ToInt64(cmd.ExecuteScalar())<2) return new([],null);
        // Machine installations have no child attribution. Combine them
        // with only this profile's changes for the program history report.
        var scope=programsOnly?"kind='product' AND (child=$child OR child='')":
            child==""?"child=$child AND kind!='product'":"child=$child";
        cmd.CommandText="SELECT seq,child,event,kind,target,at,note,request_id FROM timeline WHERE "+scope+
            " AND seq<$before AND at>=$from AND at<$to"+(requestsOnly ? " AND request_id IS NOT NULL" : "")+
            (blockedOnly?" AND event='blocked'":"")+
            (string.IsNullOrWhiteSpace(search)?"":" AND (instr(lower(target),lower($q))>0 OR instr(lower(kind),lower($q))>0 OR instr(lower(event),lower($q))>0"+
                (programsOnly?" OR instr(lower(note),lower($q))>0":"")+")")+
            " ORDER BY seq DESC LIMIT $size";
        cmd.Parameters.AddWithValue("$child",child);
        cmd.Parameters.AddWithValue("$before",before ?? long.MaxValue);
        cmd.Parameters.AddWithValue("$q",search ?? "");
        cmd.Parameters.AddWithValue("$from",from.HasValue ? StartOf(from.Value,zone):long.MinValue);
        cmd.Parameters.AddWithValue("$to",to.HasValue ? StartOf(to.Value.AddDays(1),zone):long.MaxValue);
        cmd.Parameters.AddWithValue("$size",size+1);
        using var r=cmd.ExecuteReader();
        var rows=new List<FamilyEvent>();
        while(r.Read()) rows.Add(ReadEvent(r));
        return new([..rows.Take(size)],rows.Count>size?rows[size-1].Id:null);
    }

    private static FamilyEvent ReadEvent(SqliteDataReader r)=>new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),
        r.GetString(4),DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(5)),r.IsDBNull(6)?null:r.GetString(6),r.IsDBNull(7)?null:r.GetString(7));
}
