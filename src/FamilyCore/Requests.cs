using Microsoft.Data.Sqlite;

namespace FamilyPC;

public sealed record Wish(string Id, string Kind, string Target, DateTimeOffset Created,
    DateTimeOffset Updated, int Reminders, string Status)
{
    public string Description() => Kind switch
    {
        "time" => "15 more minutes today",
        "site" => "Open " + Target,
        "app" => "Remove the app limit for " + Target,
        "install" => "Ask an adult to install " + Target,
        "usb" => "Use removable storage for 15 minutes",
        _ => throw new InvalidDataException("Unsupported request.")
    };

    public Change Approval(int revision) => Kind switch
    {
        "time" => new(revision, "bonus", Minutes:15),
        "site" => new(revision, "addSite", Site:Target),
        "app" => new(revision, "app", App:Target),
        "usb" => new(revision, "usb", Minutes:15),
        "install" => new(revision, "manual"),
        _ => throw new InvalidDataException("Unsupported request.")
    };
}

public record Outcome(string Status, DateTimeOffset At);
public record ChildMessage(string? Program, string? Kind = null, string? Value = null, bool Panel = false, bool ShareReady = false);
public record ChildView(string Name, bool Enforce, string Reason, int Remaining, string Start, string End,
    string WebMode, string[] Approved, string[] Blocked, Dictionary<string,int> Apps,
    bool StorageBlocked, string[] Restricted, Wish[] Requests, int Budget = 0, ChildOptions? Options = null);
public record ChildReply(int Remaining, bool Minimize, string? Feedback = null, ChildView? Panel = null,
    string ShareMode = "off", bool Activity = true, bool Limited = true, bool CanAskApp = true);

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
        CREATE UNIQUE INDEX IF NOT EXISTS one_pending ON requests(child,kind,target) WHERE status='pending';
        """;

    public Wish[] Requests(string child, Dictionary<string,Outcome>? answers = null)
    {
        if (!File.Exists(path)) return [];
        using var db = Open(false);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT id,kind,target,created,updated,reminders,status FROM requests WHERE child=$child
            ORDER BY (status='pending') DESC, updated DESC LIMIT 25
            """;
        cmd.Parameters.AddWithValue("$child", child);
        using var reader = cmd.ExecuteReader();
        var list = new List<Wish>();
        while (reader.Read())
        {
            string id = reader.GetString(0);
            var answer = answers?.GetValueOrDefault(id);
            list.Add(new(id,reader.GetString(1),reader.GetString(2),DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(3)),
                answer?.At ?? DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(4)),reader.GetInt32(5),
                answer?.Status ?? reader.GetString(6)));
        }
        return list.ToArray();
    }

    // Called only by the PC worker. The account comes from its dedicated local pipe.
    public string Submit(string child, string kind, string? input, DateTimeOffset now)
    {
        string target = kind switch
        {
            "time" or "usb" => "",
            "app" => Guard.App(input ?? ""),
            "site" => Guard.Domain(input ?? ""),
            "install" when !string.IsNullOrWhiteSpace(input) && input.Length <= 60 &&
                input.All(c => char.IsLetterOrDigit(c) || " ._+-".Contains(c)) => input.Trim(),
            "remind" when Guid.TryParseExact(input, "N", out _) => input!,
            _ => throw new InvalidDataException("Choose a request and check the name.")
        };
        using var db = Open(true);
        using var cmd = db.CreateCommand();
        cmd.CommandText = kind == "remind" ? """
            UPDATE requests SET reminders=reminders+1, updated=$now
            WHERE id=$target AND child=$child AND status='pending' AND updated <= $now-900
            """ : """
            INSERT OR IGNORE INTO requests(id,child,kind,target,created,updated)
            SELECT $id,$child,$kind,$target,$now,$now
            WHERE (SELECT count(*) FROM requests WHERE child=$child AND status='pending') < 8
              AND (SELECT count(*) FROM requests WHERE child=$child AND created > $now-3600) < 16
            """;
        cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        cmd.Parameters.AddWithValue("$child", child);
        cmd.Parameters.AddWithValue("$kind", kind);
        cmd.Parameters.AddWithValue("$target", target);
        cmd.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
        int changed = cmd.ExecuteNonQuery();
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
        cmd.CommandText = "UPDATE requests SET status=$status,updated=$at WHERE child=$child AND id=$id AND status='pending'";
        foreach (var (child,rule) in policy.Rules)
        {
            foreach (var (id,answer) in rule.Answers ?? [])
            {
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$child",child);
                cmd.Parameters.AddWithValue("$id",id);
                cmd.Parameters.AddWithValue("$status",answer.Status);
                cmd.Parameters.AddWithValue("$at",answer.At.ToUnixTimeSeconds());
                cmd.ExecuteNonQuery();
            }
        }
        transaction.Commit();
    }
}
