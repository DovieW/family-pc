namespace FamilyPC;

public sealed class Meter(Usage usage, TimeZoneInfo zone)
{
    private readonly Dictionary<string, (DateTimeOffset time, int session, string app)> last = new();

    public int Sample(string id, DateTimeOffset now, int? activeSession, string? app = null, List<Slice>? pending = null)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var date = DateOnly.FromDateTime(local.Date);
        if (!usage.Days.TryGetValue(id, out var days))
            usage.Days[id] = days = [];
        foreach (var day in days.Keys.Where(d => d < date.AddDays(-6) || d > date).ToArray())
            days.Remove(day);
        if (last.Remove(id, out var sample) && sample.session == activeSession)
        {
            // Never charge a restart, a suspended machine or an unattended gap.
            var elapsed = (int)(now - sample.time).TotalSeconds;
            if (elapsed is > 0 and <= 15)
            {
                // Split a sample on the PC's local hour boundary, including DST changes.
                if (pending != null)
                {
                    foreach (var chunk in Enumerable.Range(1, elapsed)
                        .Select(i => TimeZoneInfo.ConvertTime(now.AddSeconds(-i), zone))
                        .GroupBy(instant => (instant.Date, instant.Hour)))
                    {
                        pending.Add(new(id, DateOnly.FromDateTime(chunk.Key.Date), chunk.Key.Hour, sample.app, chunk.Count()));
                    }
                }
                var prior = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(sample.time, zone).Date);
                var today = prior == date ? elapsed : Math.Min(elapsed, (int)local.TimeOfDay.TotalSeconds);
                days[date] = days.GetValueOrDefault(date) + today;
                if (today < elapsed) days[prior] = days.GetValueOrDefault(prior) + elapsed - today;
            }
        }
        if (activeSession.HasValue) last[id] = (now, activeSession.Value, app ?? "");
        return days.GetValueOrDefault(date);
    }
}
