using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text.Json;

namespace FamilyPC;

public sealed record Slice(string Child, DateOnly Day, int Hour, string App, int Seconds, PageSample? Page = null, Segment? Segment=null);
public sealed record AppTime(string App, int Seconds);
public sealed record HistoryDay(DateOnly Date, AppTime[] Apps, int[] Hours);

public sealed partial class History(string path)
{
    private static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);

    private SqliteConnection Open(bool writable)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false, DefaultTimeout = 3,
            Mode = writable ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly
        }.ToString());
        try
        {
            db.Open();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    public void Save(Usage current, IEnumerable<Slice> slices, DateOnly today)
    {
        using var db = Open(true);
        using var transaction = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        // The old worker reads "live" with strict JSON field validation.
        // Keep new coverage in a separate singleton. SQLite clears the extra
        // row on any legacy overwrite, even after an interrupted activation.
        var live=current with {Now=current.Now.ToDictionary(p=>p.Key,p=>p.Value with {Coverage=null})};
        var coverage=current.Now.Where(p=>p.Value.Coverage!=null).ToDictionary(p=>p.Key,p=>p.Value.Coverage);
        cmd.CommandText = HouseholdSchema + FamilySchema + RequestTables + BrowsingSchema + """
            CREATE TABLE IF NOT EXISTS live (id INTEGER PRIMARY KEY CHECK(id=1), snapshot TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS live_coverage (id INTEGER PRIMARY KEY CHECK(id=1), details TEXT NOT NULL);
            CREATE TRIGGER IF NOT EXISTS clear_coverage AFTER INSERT ON live BEGIN
                DELETE FROM live_coverage;
            END;
            CREATE TRIGGER IF NOT EXISTS clear_updated_coverage AFTER UPDATE ON live BEGIN
                DELETE FROM live_coverage;
            END;
            CREATE TABLE IF NOT EXISTS activity (
                child TEXT NOT NULL, day TEXT NOT NULL, hour INTEGER NOT NULL CHECK(hour BETWEEN 0 AND 23),
                app TEXT NOT NULL, seconds INTEGER NOT NULL CHECK(seconds>0),
                PRIMARY KEY (child, day, hour, app)) WITHOUT ROWID;
            INSERT OR REPLACE INTO live VALUES (1, $snapshot);
            INSERT INTO live_coverage VALUES (1, $details);
            """;
        cmd.Parameters.AddWithValue("$snapshot", JsonSerializer.Serialize(live, Files.Json));
        cmd.Parameters.AddWithValue("$details", JsonSerializer.Serialize(coverage, Files.Json));
        cmd.ExecuteNonQuery();
        cmd.Parameters.Clear();
        MigrateHistory(cmd);
        cmd.CommandText = """
            INSERT INTO activity (child,day,hour,app,seconds) VALUES($child,$day,$hour,$app,$seconds)
            ON CONFLICT(child,day,hour,app) DO UPDATE SET seconds=seconds+excluded.seconds
            """;
        var segments=new List<Slice>();
        var slicesForPages=new List<Slice>();
        foreach (var s in slices)
        {
            if (s.Seconds <= 0) continue;
            if(s.Segment!=null)segments.Add(s);
            if (s.Page!=null) slicesForPages.Add(s);
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$child", s.Child);
            cmd.Parameters.AddWithValue("$day", DayKey(s.Day));
            cmd.Parameters.AddWithValue("$hour", s.Hour);
            cmd.Parameters.AddWithValue("$app", s.App);
            cmd.Parameters.AddWithValue("$seconds", s.Seconds);
            cmd.ExecuteNonQuery();
        }
        foreach(var slice in segments)SaveSegment(cmd,slice,slice.Segment!);
        foreach(var slice in slicesForPages)
            AddVisit(cmd,slice.Child,slice.Day,slice.Page!,slice.Seconds,slice.Hour);
        transaction.Commit();
    }

    public Usage Snapshot()
    {
        if (!File.Exists(path)) return Usage.Empty();
        using var db = Open(false);
        using var cmd = db.CreateCommand();
        cmd.CommandText="SELECT 1 FROM sqlite_master WHERE type='table' AND name='live_coverage'";
        cmd.CommandText=cmd.ExecuteScalar()==null ? "SELECT snapshot,NULL FROM live WHERE id=1" :
            "SELECT snapshot,details FROM live LEFT JOIN live_coverage USING(id) WHERE live.id=1";
        using var reader=cmd.ExecuteReader();
        if(!reader.Read())return Usage.Empty();
        var usage=JsonSerializer.Deserialize<Usage>(reader.GetString(0),Files.Json)!;
        if(!reader.IsDBNull(1))
            foreach(var (child,coverage) in JsonSerializer.Deserialize<Dictionary<string,Coverage>>(reader.GetString(1),Files.Json)!)
                if(usage.Now.TryGetValue(child,out var status))
                    usage.Now[child]=status with {Coverage=coverage};
        return usage;
    }

    public DateOnly FirstDay(string id, DateOnly fallback)
    {
        if (!File.Exists(path)) return fallback;
        using var db = Open(false);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT day FROM activity WHERE child=$id ORDER BY day LIMIT 1";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() is string day ? DateOnly.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : fallback;
    }

    public HistoryDay Day(string id, DateOnly date)
    {
        int[] hours = new int[24];
        var apps = new Dictionary<string, int>();
        if (File.Exists(path))
        {
            using var db = Open(false);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT app,hour,seconds FROM activity WHERE child=$id AND day=$day";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$day", DayKey(date));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string app = reader.GetString(0);
                int seconds = reader.GetInt32(2);
                hours[reader.GetInt32(1)] += seconds;
                apps[app] = apps.GetValueOrDefault(app) + seconds;
            }
        }
        return new(date, apps.OrderByDescending(kv => kv.Value).Select(kv => new AppTime(kv.Key,kv.Value)).ToArray(), hours);
    }
}
