using System.Globalization;
using System.Text.Json.Serialization;

namespace FamilyPC;

public sealed record TimeWindow(string Start, string End)
{
    public static int Minute(string value, bool end = false)
    {
        if (end && value == "24:00") return 1440;
        if (!TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time)) throw new InvalidDataException("Use 24-hour times like 08:30.");
        return time.Hour * 60 + time.Minute;
    }
    public bool Includes(int minute) => minute >= Minute(Start) && minute < Minute(End,true);

    // A repeated clock hour can cross a boundary twice and can also leave
    // a window at the instant the wall clock moves back. Include all three.
    internal static void Boundaries(SortedSet<DateTimeOffset> output,DateOnly day,int minute,TimeZoneInfo zone)
    {
        if(day==DateOnly.MaxValue && minute==1440)return;
        var local=day.ToDateTime(TimeOnly.MinValue).AddMinutes(minute);
        while(zone.IsInvalidTime(local))local=local.AddMinutes(1);
        if(!zone.IsAmbiguousTime(local))
        {
            output.Add(TimeZoneInfo.ConvertTimeToUtc(local,zone));
            return;
        }
        var offsets=zone.GetAmbiguousTimeOffsets(local);
        var early=new DateTimeOffset(local,offsets.Max());
        var late=new DateTimeOffset(local,offsets.Min());
        output.Add(early);
        output.Add(late);
        long low=early.UtcTicks,high=late.UtcTicks;
        while(high-low>1)
        {
            long mid=low+(high-low)/2;
            if(zone.GetUtcOffset(new DateTimeOffset(mid,TimeSpan.Zero))==early.Offset)low=mid;
            else high=mid;
        }
        output.Add(new DateTimeOffset(high,TimeSpan.Zero));
    }

    // Called for an open window. On most days no time-zone conversion is
    // needed beyond checking the expected offset at its end.
    public int SecondsToClose(DateTimeOffset now,TimeZoneInfo zone)
    {
        var local=TimeZoneInfo.ConvertTime(now,zone);
        int end=Minute(End,true);
        int seconds=end*60-(int)local.TimeOfDay.TotalSeconds;
        if(!zone.SupportsDaylightSavingTime || zone.GetUtcOffset(now.AddSeconds(seconds))==local.Offset)return seconds;
        var today=DateOnly.FromDateTime(local.Date);
        var times=new SortedSet<DateTimeOffset>();
        Boundaries(times,today,Minute(Start),zone);
        Boundaries(times,today,end,zone);
        foreach(var instant in times)
        {
            if(instant<=now)continue;
            var then=TimeZoneInfo.ConvertTime(instant,zone);
            if(then.Date!=local.Date || !Includes(then.Hour*60+then.Minute))
                return (int)Math.Ceiling((instant-now).TotalSeconds);
        }
        return seconds;
    }
}

// Sparse overrides make it possible to go back to weekday/weekend defaults.
public sealed record DayPlan(int Minutes, TimeWindow[] Windows)
{
    public void Validate()
    {
        Guard.That(Minutes is >= 0 and <= 1440 && Windows.Length <= 12,"Check the daily minutes and up to 12 windows.");
        int last = 0;
        foreach (var w in Windows)
        {
            if (w is null) throw new InvalidDataException("Missing hours.");
            int start = TimeWindow.Minute(w.Start);
            int end = TimeWindow.Minute(w.End,true);
            Guard.That(last <= start && start < end, "Enter ordered, non-overlapping hours. Split overnight hours at midnight.");
            last = end;
        }
    }
    public static DayPlan From(Plan plan) => new(plan.Minutes, [new(plan.Start,plan.End)]);
    public string Describe() => Windows.Length == 0 ? "Closed" : string.Join(", ",Windows.Select(w => w.Start+"–"+w.End));
}

public sealed record CalendarRules(Dictionary<string,DayPlan> Week, Dictionary<string,DayPlan> Dates)
{
    public static CalendarRules Empty => new([],[]);
    public static bool IsWeekday(string key) => Enum.GetNames<DayOfWeek>().Contains(key);
    public static bool IsDate(string key) => DateOnly.TryParseExact(key,"yyyy-MM-dd",CultureInfo.InvariantCulture,
        DateTimeStyles.None,out _);
    public void Validate()
    {
        Guard.That(Week.Count <= 7 && Week.Keys.All(IsWeekday) && Dates.Count <= 366 && Dates.Keys.All(IsDate),
            "Use weekday names or up to 366 dates in yyyy-MM-dd format.");
        foreach (var plan in Week.Values.Concat(Dates.Values))
        {
            if (plan is null) throw new InvalidDataException("Missing day plan.");
            plan.Validate();
        }
    }
    public CalendarRules Edit(string key, DayPlan? value)
    {
        Guard.That(IsDate(key) || IsWeekday(key),"Choose a weekday or date.");
        var next = new CalendarRules(new(Week),new(Dates));
        var items = IsWeekday(key) ? next.Week : next.Dates;
        if (value is null) items.Remove(key); else items[key] = value;
        next.Validate();
        return next;
    }
}

public sealed partial record Rule
{
    [JsonIgnore] public CalendarRules Calendar => Schedule ?? CalendarRules.Empty;

    public DayPlan Day(DateOnly day)
    {
        if (Controls.Exceptions && Schedule?.Dates.TryGetValue(day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture), out var holiday)==true)
            return holiday;
        if (Controls.Weekdays && Schedule?.Week.TryGetValue(day.DayOfWeek.ToString(), out var custom)==true)
            return custom;
        return DayPlan.From(day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? Weekend : School);
    }

    public Decision At(DateTime local, int used, DateTimeOffset? instant = null)
    {
        var today = DateOnly.FromDateTime(local);
        var day = Day(today);
        int minute = local.Hour * 60 + local.Minute;
        var current = day.Windows.FirstOrDefault(w => w.Includes(minute));
        var display = current ?? day.Windows.FirstOrDefault(w => TimeWindow.Minute(w.Start)>minute) ?? day.Windows.LastOrDefault();
        var plan = new Plan(day.Minutes,display?.Start ?? "00:00",display?.End ?? "00:00");
        int bonus = today == BonusDate ? BonusMinutes : 0;
        int budget = Math.Min(1440, day.Minutes + bonus);
        int left = Math.Max(0, budget * 60 - used);
        bool outside = Controls.Hours && current is null && !(instant is {} now && Has("hours","",now));
        string reason = Paused ? "paused" : outside ? "schedule"
            : Controls.Activity && Controls.DailyLimit && left == 0 ? "limit" : "available";
        return new(reason,left,budget,bonus,plan,day.Windows);
    }

    // Only a change in hours can be predicted here. Manual pauses and daily
    // exhaustion are displayed separately from the next scheduled opening.
    public string? NextHours(DateTime local,int? remaining=null)
    {
        if (!Controls.Hours) return null;
        var today=DateOnly.FromDateTime(local);
        for (int offset=0; offset<=373; offset++)
        {
            if(offset==0 && remaining==0 && Controls.Activity && Controls.DailyLimit)continue;
            var date=today.AddDays(offset);
            var day=Day(date);
            if (Controls.Activity && Controls.DailyLimit && day.Minutes==0 && (date!=BonusDate || BonusMinutes==0)) continue;
            foreach (var w in day.Windows)
                if (offset>0 || TimeWindow.Minute(w.Start)>local.Hour*60+local.Minute)
                    return date.ToString("ddd MMM d",CultureInfo.InvariantCulture)+" at "+w.Start;
        }
        return null;
    }
}
