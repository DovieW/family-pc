namespace FamilyPC;

public sealed class Meter(Usage usage, TimeZoneInfo zone, History? database=null)
{
    private readonly record struct SamplePoint(DateTimeOffset Time, DateTimeOffset Unbilled, int Session, string App, PageSample? Page,Policy? Policy);
    private readonly Dictionary<DateOnly,DayLedger> ledgers=[];
    public DayLedger Ledger(DateOnly day)
    {
        if(!ledgers.TryGetValue(day,out var ledger))
        {
            foreach(var key in ledgers.Keys.Where(key=>Math.Abs(key.DayNumber-day.DayNumber)>1).ToArray())ledgers.Remove(key);
            ledger=ledgers[day]=database?.Ledger(day,usage)??new DayLedger(day);
        }
        return ledger;
    }
    private readonly Dictionary<string,SamplePoint> last = new();

    public int Sample(string id, DateTimeOffset now, int? activeSession, string? app = null, List<Slice>? pending = null, PageSample? page = null, Policy? policy=null)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).Date);
        if (!usage.Days.TryGetValue(id, out var days))
            usage.Days[id] = days = [];
        foreach (var day in days.Keys.Where(d => d < date.AddDays(-6) || d > date).ToArray())
            days.Remove(day);

        var unbilled = now;
        if (last.Remove(id, out var sample) && sample.Session == activeSession)
        {
            // Test the real interval first. Carry fractional time only within a
            // continuous active session so a slightly early poll never loses a second.
            var gap = now - sample.Time;
            if (gap >= TimeSpan.Zero && gap <= TimeSpan.FromSeconds(15))
            {
                int elapsed = (int)(now - sample.Unbilled).TotalSeconds;
                unbilled = sample.Unbilled.AddSeconds(elapsed);
                if (elapsed > 0) Charge(id, days, sample, elapsed, pending);
            }
        }
        if (activeSession.HasValue) last[id] = new(now, unbilled, activeSession.Value, app ?? "", app=="chrome"?page:null,policy);
        return days.GetValueOrDefault(date);
    }

    private void Charge(string id, Dictionary<DateOnly,int> days, SamplePoint sample, int elapsed, List<Slice>? pending)
    {
        // Bucket the same seconds for the time limit and SQLite. Use the first
        // instant of each second, including across midnight and DST transitions.
        var local = TimeZoneInfo.ConvertTime(sample.Unbilled,zone);
        int begin = 0;
        void Save(int end)
        {
            var day = DateOnly.FromDateTime(local.Date);
            int seconds = end - begin;
            int before=days.GetValueOrDefault(day);
            var slice=new Slice(id,day,local.Hour,sample.App,seconds,sample.Page);
            if(sample.Policy?.Family!=null)
                slice=slice with {Segment=Ledger(day).Allocate(slice,before,sample.Policy,sample.Unbilled.AddSeconds(begin),zone)};
            days[day] = before + seconds;
            pending?.Add(slice);
        }
        // Expiry timestamps need not land on the fractional second of the
        // poll. Split at the first billed second on or after each boundary.
        var runtime=sample.Policy?.Live;
        bool Between(DateTimeOffset? at,DateTimeOffset next)=>local<at && at<=next;
        var joint=runtime?.Joint;
        for (int i = 1; i < elapsed; i++)
        {
            var next = TimeZoneInfo.ConvertTime(sample.Unbilled.AddSeconds(i),zone);
            if (local.Date == next.Date && local.Hour == next.Hour &&
                (sample.Policy?.Family==null || local.Minute==next.Minute &&
                    !Between(runtime?.Manual.GetValueOrDefault(id)?.Until,next) &&
                    (joint==null || !Between(joint.Until,next) && !joint.Members.Any(member=>
                        Between(runtime?.Manual.GetValueOrDefault(member)?.Until,next)))))continue;
            Save(i);
            local = next;
            begin = i;
        }
        Save(elapsed);
    }
}
