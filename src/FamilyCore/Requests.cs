using Microsoft.Data.Sqlite;

namespace FamilyPC;

public sealed record Wish(string Id, string Kind, string Target, DateTimeOffset Created,
    DateTimeOffset Updated, int Reminders, string Status, string? Note = null,string? Explanation=null,string? Actor=null,string? Label=null)
{
    public Wish ForDisplay(ChildPlan plan,Device device) => this with
    {
        Label=Kind switch
        {
            "profile"=>plan.Profiles.FirstOrDefault(p=>p.Id==Target)?.Name??"Removed profile",
            "category"=>plan.Categories.FirstOrDefault(c=>c.Id==Target)?.Name??"Removed category",
            "together"=>string.Join(", ",Target.Split(',').Select(id=>device.Children.FirstOrDefault(c=>c.Id==id)?.Name??"Former member")),
            _=>null
        }
    };
    public string Description() => Kind switch
    {
        "time" => Status=="pending"?"15 more minutes today":"15 more minutes",
        "site" => "Open " + Target,
        "app" => "Use " + Target,
        "internet" => "Connect " + Target + " to the internet",
        "profile" => "Switch profile · "+(Label??Target),
        "category" => "More time · "+(Label??Target),
        "together" => "Together with "+(Label??Target),
        "install" => "Ask an adult to install " + Target,
        "usb" => "Use removable storage for 15 minutes",
        _ => throw new InvalidDataException("Unsupported request.")
    };

    public static bool EndsToday(string kind)=>kind is "time" or "category" or "together" or "profile";
    public bool IsPastDay(DateTimeOffset now,TimeZoneInfo zone)=>EndsToday(Kind) &&
        TimeZoneInfo.ConvertTime(Created,zone).Date<TimeZoneInfo.ConvertTime(now,zone).Date;

    public Change Approval(int revision, string? duration=null, int? minutes=null,bool? personal=null) => Kind switch
    {
        "profile"=>new(revision,"activate",Key:Target,Duration:duration,Minutes:minutes??30),
        "category"=>new(revision,"credit",Key:Target,Minutes:minutes??15),
        "together"=>new(revision,"joint",Members:Target.Split(','),Personal:personal,Minutes:minutes??30),
        "time" => new(revision, "bonus", Minutes:minutes ?? 15),
        "site" or "app" or "internet" when duration!="permanent" =>
            new(revision,"grant",Mode:Kind,Key:Target,Duration:duration,Minutes:minutes),
        "internet" => new(revision,"internet",App:Target,Paused:false),
        "site" => new(revision, "addSite", Site:Target),
        "app" => new(revision, "app", App:Target),
        "usb" when duration=="permanent" => new(revision,"usb",Paused:false),
        "usb" => new(revision, "usb", Minutes:minutes ?? 15,Duration:duration),
        "install" => new(revision, "manual"),
        _ => throw new InvalidDataException("Unsupported request.")
    };
}

public record Outcome(string Status, DateTimeOffset At, string? Note = null);
public record ChildMessage(string? Program, string? Kind = null, string? Value = null, bool Panel = false, bool ShareReady = false, bool Playing=false, long? Before=null, bool ChromeOpen=false,string? Explanation=null);
public record Choice(string Id,string Name);
public record MyFamily(TimeView Time,Features Features,Choice[] Profiles,Choice[] Siblings,Letter[] Messages,
    Desired[] Wishlist,string[] CanAsk);
public record ChildView(string Name, bool Enforce, string Reason, int Remaining, string Start, string End,
    string WebMode, string[] Approved, string[] Blocked, Dictionary<string,int> Apps,
    bool StorageBlocked, string[] Restricted, Wish[] Requests, int Budget = 0, ChildOptions? Options = null, string? NextHours=null,
    Grant[]? Grants=null, string[]? InternetApps=null, Dictionary<string,int>? SiteLimits=null,
    EventPage? Archive=null,string? HoursToday=null,DateTimeOffset? StorageUntil=null,
    Dictionary<string,int>? AppSeconds=null, Dictionary<string,int>? SiteSeconds=null,MyFamily? Family=null);
public record ChildReply(int Remaining, bool Minimize, string? Feedback = null, ChildView? Panel = null,
    string ShareMode = "off", bool Activity = true, bool Limited = true, bool CanAskApp = true, bool Media=false,Letter? Message=null);

public sealed partial class History
{
    public const string RequestSent = "Request sent.";
    private const string RequestTables = """
        CREATE TABLE IF NOT EXISTS requests (
            id TEXT PRIMARY KEY, child TEXT NOT NULL, kind TEXT NOT NULL, target TEXT NOT NULL,
            created INTEGER NOT NULL, updated INTEGER NOT NULL, reminders INTEGER NOT NULL DEFAULT 0,
            status TEXT NOT NULL DEFAULT 'pending');
        CREATE INDEX IF NOT EXISTS requests_child ON requests(child,updated DESC);
        CREATE INDEX IF NOT EXISTS requests_inbox ON requests(child,(status='pending') DESC,updated DESC);
        CREATE INDEX IF NOT EXISTS requests_creation ON requests(child,created DESC);
        CREATE INDEX IF NOT EXISTS pending_time ON requests(created) WHERE status='pending' AND kind='time';
        CREATE UNIQUE INDEX IF NOT EXISTS one_pending ON requests(child,kind,target) WHERE status='pending';
        """;

    public Wish[] Requests(string child, Dictionary<string,Outcome>? answers = null,
        DateTimeOffset? now=null,TimeZoneInfo? zone=null)
    {
        if (!File.Exists(path)) return [];
        using var db = Open(false);
        using var cmd = db.CreateCommand();
        cmd.CommandText="PRAGMA user_version";
        bool archive=Convert.ToInt64(cmd.ExecuteScalar())>=2;
        var details=Exists(cmd,"explanations") && Exists(cmd,"edits")?
            "(SELECT body FROM explanations WHERE request=requests.id),(SELECT actor FROM edits WHERE request=requests.id ORDER BY id DESC LIMIT 1)":"NULL,NULL";
        cmd.Parameters.Clear();
        var reply=archive?"(SELECT note FROM timeline WHERE request_id=requests.id ORDER BY seq DESC LIMIT 1)":"NULL";
        cmd.CommandText = $"""
            SELECT id,kind,target,created,updated,reminders,status,{reply},{details} FROM requests WHERE child=$child
            ORDER BY (status='pending') DESC, updated DESC LIMIT 25
            """;
        cmd.Parameters.AddWithValue("$child", child);
        using var reader = cmd.ExecuteReader();
        var list = new List<Wish>();
        while (reader.Read())
        {
            string id = reader.GetString(0);
            var answer = answers?.GetValueOrDefault(id);
            var wish=new Wish(id,reader.GetString(1),reader.GetString(2),DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(3)),
                answer?.At ?? DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(4)),reader.GetInt32(5),
                answer?.Status ?? reader.GetString(6), answer?.Note ?? (reader.IsDBNull(7)?null:reader.GetString(7)), reader.IsDBNull(8)?null:reader.GetString(8),reader.IsDBNull(9)?null:reader.GetString(9));
            // The read-only dashboards must also handle the interval before
            // the first worker poll after midnight.
            if(wish.Status=="pending" && now.HasValue && wish.IsPastDay(now.Value,zone??TimeZoneInfo.Utc))
                wish=wish with {Status="expired",Updated=EndOfRequestDay(wish.Created,zone??TimeZoneInfo.Utc)};
            list.Add(wish);
        }
        return list.ToArray();
    }

    private static DateTimeOffset EndOfRequestDay(DateTimeOffset created,TimeZoneInfo zone)
    {
        var tomorrow=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(created,zone).Date).AddDays(1);
        return DateTimeOffset.FromUnixTimeSeconds(StartOf(tomorrow,zone));
    }

    private static void ExpireTimeRequests(SqliteCommand cmd,DateTimeOffset now,TimeZoneInfo zone,Func<Policy>? latest=null)
    {
        cmd.Parameters.Clear();
        cmd.CommandText="SELECT id,child,created FROM requests WHERE status='pending' AND kind IN ('time','category','profile','together') AND created<$day";
        cmd.Parameters.AddWithValue("$day",StartOf(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,zone).Date),zone));
        List<(string Id,string Child,DateTimeOffset Created)> rows=[];
        using(var reader=cmd.ExecuteReader())
            while(reader.Read())rows.Add((reader.GetString(0),reader.GetString(1),DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(2))));
        // A child can ask at 00:00 before the next worker tick. Settle
        // replies saved just before midnight before freeing the pending slot.
        if(rows.Count!=0 && latest!=null)RecordAnswers(cmd,latest());
        foreach(var item in rows)
        {
            var end=EndOfRequestDay(item.Created,zone);
            cmd.Parameters.Clear();
            cmd.CommandText="UPDATE requests SET status='expired',updated=$at WHERE id=$id AND status='pending'";
            cmd.Parameters.AddWithValue("$at",end.ToUnixTimeSeconds());
            cmd.Parameters.AddWithValue("$id",item.Id);
            if(cmd.ExecuteNonQuery()==1)RequestEvent(cmd,item.Child,item.Id,"expired",end);
        }
        cmd.Parameters.Clear();
    }

    public void ExpireTimeRequests(DateTimeOffset now,TimeZoneInfo zone)
    {
        using var db=Open(true);
        using var tx=db.BeginTransaction();
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        ExpireTimeRequests(cmd,now,zone);
        tx.Commit();
    }

    // Called only by the PC worker. The account comes from its dedicated local pipe.
    public string Submit(string child, string kind, string? input, DateTimeOffset now, DateOnly? cutoff=null,TimeZoneInfo? zone=null,
        Func<Policy>? latest=null,string? explanation=null)
    {
        var active=latest?.Invoke();
        var resolved=active?.Resolve(child,now,zone??TimeZoneInfo.Utc);
        if(resolved!=null && !cutoff.HasValue)Guard.That(resolved.CanAsk(kind),"This request is turned off.");
        if(!string.IsNullOrWhiteSpace(explanation))
        {
            Guard.That(resolved?.Plan.Features.Explanations==true,"Request explanations are off.");
            explanation=Text(explanation);
        }
        string Together()
        {
            Guard.That(active?.Live?.Joint is not {} session || session.Until<=now,
                "A Together session is in progress. Check My day.");
            var keys=(input??"").Split(',').Where(k=>k!=child).Distinct().Order().ToArray();
            Guard.That(keys.Length>0 && active!=null && keys.All(k=>BudgetEngine.CanJoin(active,child,k)),
                "Choose eligible siblings in your together group.");
            return string.Join(",",keys);
        }
        string target = kind switch
        {
            "time" or "usb" => "",
            "profile" when resolved?.Plan.Profiles.Any(p=>p.Id==input)==true=>input!,
            "category" when resolved?.Plan.Categories.Any(c=>c.Id==input && resolved.CategoryMinutes(c)>=0)==true=>input!,
            "together"=>Together(),
            "app" or "internet" => Guard.App(input ?? ""),
            "site" => Guard.Domain(input ?? ""),
            "install" when !string.IsNullOrWhiteSpace(input) && input.Length <= 60 &&
                input.All(c => char.IsLetterOrDigit(c) || " ._+-".Contains(c)) => input.Trim(),
            "remind" when Guid.TryParseExact(input, "N", out _) => input!,
            _ => throw new InvalidDataException("Choose a request and check the name.")
        };
        using var db = Open(true);
        using var cmd = db.CreateCommand();
        using var tx=db.BeginTransaction();
        cmd.Transaction=tx;
        // Clear yesterday's uniqueness slot and pending cap in the same
        // transaction as any new request or reminder.
        ExpireTimeRequests(cmd,now,zone??TimeZoneInfo.Utc,latest);
        if(cutoff.HasValue)
        {
            Guard.That(kind=="time","Only time can be requested at cutoff.");
            cmd.CommandText="INSERT OR IGNORE INTO cutoff(child,day) VALUES($c,$d)";
            cmd.Parameters.AddWithValue("$c",child);
            cmd.Parameters.AddWithValue("$d",DayKey(cutoff.Value));
            if(cmd.ExecuteNonQuery()!=1){tx.Commit();return "Already checked today.";}
            // The PC has one automatic event per local day. It must work at
            // cutoff even when the child has reached either submission cap.
            // Reuse their existing time request without resetting reminder timing.
            cmd.Parameters.Clear();
            cmd.CommandText="SELECT id FROM requests WHERE child=$c AND kind='time' AND status='pending'";
            cmd.Parameters.AddWithValue("$c",child);
            string? existing=cmd.ExecuteScalar() as string;
            string timeId=existing??Guid.NewGuid().ToString("N");
            if(existing==null)
            {
                cmd.CommandText="""
                    INSERT INTO requests(id,child,kind,target,created,updated)
                    VALUES($id,$c,'time','',$now,$now)
                    """;
                cmd.Parameters.AddWithValue("$id",timeId);
                cmd.Parameters.AddWithValue("$now",now.ToUnixTimeSeconds());
                cmd.ExecuteNonQuery();
            }
            RequestEvent(cmd,child,timeId,"cutoff",now);
            tx.Commit();
            return RequestSent;
        }
        var id=Guid.NewGuid().ToString("N");
        cmd.CommandText = kind == "remind" ? """
            UPDATE requests SET reminders=reminders+1, updated=$now
            WHERE id=$target AND child=$child AND status='pending' AND updated <= $now-900
            """ : """
            INSERT OR IGNORE INTO requests(id,child,kind,target,created,updated)
            SELECT $id,$child,$kind,$target,$now,$now
            WHERE (SELECT count(*) FROM requests WHERE child=$child AND status='pending') < 8
              AND (SELECT count(*) FROM requests WHERE child=$child AND created > $now-3600) < 16
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$child", child);
        cmd.Parameters.AddWithValue("$kind", kind);
        cmd.Parameters.AddWithValue("$target", target);
        cmd.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
        int changed = cmd.ExecuteNonQuery();
        if(changed==1 && kind!="remind" && !string.IsNullOrWhiteSpace(explanation))
        {
            cmd.Parameters.Clear();
            cmd.CommandText="INSERT INTO explanations VALUES($id,$value)";
            cmd.Parameters.AddWithValue("$id",id);
            cmd.Parameters.AddWithValue("$value",explanation);
            cmd.ExecuteNonQuery();
        }
        if(changed==1)RequestEvent(cmd,child,kind=="remind"?target:id,
            kind=="remind"?"reminded":"requested",now);
        tx.Commit();
        if (kind == "remind") return changed == 1 ? "Reminder sent." : "Wait 15 minutes between reminders or check the reply.";
        return changed == 1 ? RequestSent : "Check pending requests before asking again.";
    }

    public void RecordAnswers(Policy policy)
    {
        if (!File.Exists(path)) return;
        using var db = Open(true);
        using var transaction = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        RecordAnswers(cmd,policy);
        transaction.Commit();
    }

    private static void RecordAnswers(SqliteCommand cmd,Policy policy)
    {
        foreach (var (child,rule) in policy.Rules)
        {
            foreach (var (id,answer) in rule.Answers ?? [])
            {
                cmd.CommandText="UPDATE requests SET status=$status,updated=$at WHERE child=$child AND id=$id AND status='pending'";
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$child",child);
                cmd.Parameters.AddWithValue("$id",id);
                cmd.Parameters.AddWithValue("$status",answer.Status);
                cmd.Parameters.AddWithValue("$at",answer.At.ToUnixTimeSeconds());
                if(cmd.ExecuteNonQuery()==1)RequestEvent(cmd,child,id,answer.Status,answer.At,answer.Note);
            }
        }
    }
}
