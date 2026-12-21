namespace FamilyPC;

public sealed class Warnings
{
    private readonly Dictionary<string,int> warned=[];
    private DateOnly? last;

    public string? Check(Evaluation evaluation,DateTimeOffset now,TimeZoneInfo zone)
    {
        var rule=evaluation.Current.Rule;
        var settings=rule.Controls;
        var local=TimeZoneInfo.ConvertTime(now,zone).DateTime;
        var today=DateOnly.FromDateTime(local);
        if(last!=today || !settings.FiveMinuteWarning){last=today;warned.Clear();}
        if(!settings.FiveMinuteWarning || evaluation.Decision.Reason!="available")return null;
        var view=evaluation.View;
        var due=new Dictionary<string,(string Name,int Seconds)>();
        void Check(string key,string name,int seconds)
        {
            if(seconds>0 && seconds<=settings.WarningMinutes*60)due[key]=(name,seconds);
            else warned.Remove(key);
        }
        if(settings.Activity)
        {
            if(settings.DailyLimit && view.Session==null)Check("daily","Personal time",view.Personal);
            if(view.Session!=null)Check("joint","Together time",evaluation.Decision.Remaining);
            if(view.GroupActivityRemaining is {} guest)Check("shared-activity","Together activity",guest);
            if(view.Session==null && view.Pool is {} pool && (pool.Mode=="cap" || view.Personal==0))
                Check("pool-"+pool.Id,pool.Name,pool.Remaining);
            foreach(var c in view.Categories)
            {
                if(c.Remaining is not {} left)continue;
                if(view.Category==c.Id)Check("category-"+c.Id,c.Name,left);
                else if(left>settings.WarningMinutes*60)warned.Remove("category-"+c.Id);
            }
        }
        if(settings.Hours && !rule.Has("hours","",now))
        {
            var window=rule.Day(today).Windows.FirstOrDefault(w=>w.Includes(local.Hour*60+local.Minute));
            if(window!=null)Check("window-"+window.End,"Scheduled time",TimeWindow.Minute(window.End,true)*60-(int)local.TimeOfDay.TotalSeconds);
        }
        if(view.Next is {} next)Check("profile-"+next.At.UtcTicks,"Switch to "+next.Name,(int)Math.Ceiling((next.At-now).TotalSeconds));
        foreach(var key in warned.Keys.Where(k=>!due.ContainsKey(k) && !k.StartsWith("category-")).ToArray())warned.Remove(key);
        List<string> lines=[];
        foreach(var (key,(name,seconds)) in due.OrderBy(k=>k.Value.Seconds))
        {
            if(warned.TryGetValue(key,out int previous) && previous>=seconds){warned[key]=seconds;continue;}
            warned[key]=seconds;
            lines.Add($"{name} · {Math.Ceiling(seconds/60d)} min");
        }
        if(lines.Count==0)return null;
        var available=view.Categories.Where(c=>c.Exempt && c.Remaining!=0).Select(c=>c.Name).Take(3).ToArray();
        return string.Join("   ",lines)+". Please save your work. "+
            (available.Length!=0?"Exempt activities require verified access. ":"")+"Open My time for details.";
    }
}
