namespace FamilyPC;

public static class Demo
{
    public static void Create(Files files)
    {
        var device = new Device("Family PC", "demo.example.test", "192.168.1.20", "UTC", false,
            [new("mia", "Mia", "S-1-5-21-1-2-3-1001"), new("noah", "Noah", "S-1-5-21-1-2-3-1002")]);
        var policy = new Policy(1, new()
        {
            ["mia"] = new(new(90, "07:00", "19:30"), new(120, "08:00", "20:00"), ["khanacademy.org", "scratch.mit.edu", "typing.com"]),
            ["noah"] = new(new(60, "08:00", "18:00"), new(90, "08:00", "19:00"), ["pbskids.org", "typing.com"], true)
        });
        var now = new DemoTime().GetUtcNow();
        var usage = Usage.Empty() with { Updated = now, Revision = 1 };
        usage.Now["mia"] = new("active", "preview", null, "msedge", true, ShareReady:true);
        usage.Now["noah"] = new("locked", "preview");
        static Dictionary<DateOnly, int> Week(DateTimeOffset now, int[] minutes) =>
            minutes.Select((m, i) => (day: DateOnly.FromDateTime(now.Date).AddDays(i - 6), m))
                .ToDictionary(v => v.day, v => v.m * 60);
        usage.Days["mia"] = Week(now, [38, 62, 27, 0, 73, 52, 44]);
        usage.Days["noah"] = Week(now, [15, 20, 40, 25, 0, 32, 18]);
        Directory.CreateDirectory(files.PathOf("control"));
        Directory.CreateDirectory(files.PathOf("reports"));
        Files.Write(files.PathOf("device.json"), device);
        Files.Write(files.PolicyFile, policy);
        var slices = new List<Slice>();
        foreach (var (id, days) in usage.Days)
        {
            foreach (var (day, seconds) in days)
            {
                slices.Add(new(id, day, 10, "winword", seconds / 4));
                slices.Add(new(id, day, 12, "mspaint", seconds / 4));
                slices.Add(new(id, day, 15, "msedge", seconds / 2));
            }
        }
        files.History.Save(usage, slices, DateOnly.FromDateTime(now.Date));
        files.History.Submit("noah", "site", "science.example", now.AddMinutes(-20));
    }
}

public class DemoTime : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(DateTime.UtcNow.Date.AddHours(15).AddMinutes(14), TimeSpan.Zero);
}
