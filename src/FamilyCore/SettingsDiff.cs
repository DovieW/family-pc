using System.Text.Json;

namespace FamilyPC;

// Compare validated settings only. Never include sign-in details, history or grants.
public sealed record SettingChange(string? Profile, string Setting, string Before, string After);

public static class SettingsDiff
{
    public static IReadOnlyList<SettingChange> Between(Policy current, Policy proposed)
    {
        var result = new List<SettingChange>();
        void Compare(string? id,string key,string before,string after)
        {
            if (before!=after) result.Add(new(id,key,before,after));
        }
        static string Toggle(bool value)=>value ? "On" : "Off";
        void Switches<T>(string? id,T before,T after,OptionGroup[] groups)
        {
            var old=JsonSerializer.SerializeToElement(before,Files.Json);
            var next=JsonSerializer.SerializeToElement(after,Files.Json);
            foreach (var item in groups.SelectMany(g=>g.Items))
            {
                string title=item.Key.StartsWith("ask",StringComparison.Ordinal) ? "Request · "+item.Title : item.Title;
                Compare(id,title,Toggle(old.GetProperty(item.Key).GetBoolean()),Toggle(next.GetProperty(item.Key).GetBoolean()));
            }
        }
        static string Hours(Plan plan)=>$"{plan.Minutes} min · {plan.Start} – {plan.End}";
        static string Idle(int value)=>value==0 ? "Off" : value+" min";
        static string Share(string mode)=>mode switch { "signin"=>"Once per sign-in", "ask"=>"Ask every visit", _=>"Off" };
        static string Web(string mode)=>mode=="approved" ? "Approved only" : "Allow except blocked";
        static string Limit(ProfileSettings p,string app)=>p.Apps.TryGetValue(app,out int minutes)
            ? minutes==0 ? "Blocked" : minutes+" min" : "No limit";
        static Dictionary<string,string> Sites(ProfileSettings p)=>p.Sites.Select(d=>(d,"Approved"))
            .Concat(p.BlockedSites.Select(d=>(d,"Blocked"))).ToDictionary(x=>x.d,x=>x.Item2);

        Switches(null,current.Checks,proposed.Checks,OptionsCatalog.Computer);
        static string Stable(object item)=>JsonSerializer.Serialize(item,Files.Json);
        Compare(null,"Configuration history",Toggle(current.Plan.Undo),Toggle(proposed.Plan.Undo));
        Compare(null,"Shared time",Stable(current.Plan.Pools),Stable(proposed.Plan.Pools));
        foreach (var (id,rule) in current.Rules)
        {
            var first=current.Plan.For(id);
            var second=proposed.Plan.For(id);
            Compare(id,"Family features",Stable(first.Features),Stable(second.Features));
            Compare(id,"Named profiles",Stable(first.Profiles),Stable(second.Profiles));
            Compare(id,"Profile schedule",Stable(first.Schedule),Stable(second.Schedule));
            Compare(id,"Activity categories",Stable(first.Categories),Stable(second.Categories));
            var before=ProfileSettings.From(rule);
            var after=ProfileSettings.From(proposed.Rules[id]);
            Switches(id,before.Options,after.Options,OptionsCatalog.Child);
            Compare(id,"Idle lock",Idle(before.Options.IdleLockMinutes),Idle(after.Options.IdleLockMinutes));
            Compare(id,"Last idle lock duration",Idle(before.Options.SavedIdleMinutes),Idle(after.Options.SavedIdleMinutes));
            Compare(id,"Count time",before.Options.Accounting,after.Options.Accounting);
            Compare(id,"Inactivity",Idle(before.Options.InactiveMinutes),Idle(after.Options.InactiveMinutes));
            Compare(id,"Warning lead time",Idle(before.Options.WarningMinutes),Idle(after.Options.WarningMinutes));
            static string HoursFor(CalendarRules? schedule,string day) =>
                schedule!=null && (schedule.Week.TryGetValue(day,out var p) || schedule.Dates.TryGetValue(day,out p))
                    ? p.Minutes+" min · "+p.Describe() : "Use defaults";
            static IEnumerable<string> Keys(CalendarRules? s) => s==null ? [] : s.Week.Keys.Concat(s.Dates.Keys);
            foreach (var day in Keys(before.Schedule).Union(Keys(after.Schedule)).Order())
                Compare(id,day,HoursFor(before.Schedule,day),HoursFor(after.Schedule,day));
            foreach (var name in before.InternetApps!.Union(after.InternetApps!).Order())
                Compare(id,"Internet · "+name,Toggle(before.InternetApps!.Contains(name)),Toggle(after.InternetApps!.Contains(name)));
            static string Cap(ProfileSettings s,string name)=>s.SiteLimits!.TryGetValue(name,out int n) ? n+" min" : "No limit";
            foreach (var name in before.SiteLimits!.Keys.Union(after.SiteLimits!.Keys).Order())
                Compare(id,"Site limit · "+name,Cap(before,name),Cap(after,name));
            Compare(id,"Weekdays",Hours(before.School),Hours(after.School));
            Compare(id,"Weekends",Hours(before.Weekend),Hours(after.Weekend));
            Compare(id,"Block USB storage",Toggle(before.BlockStorage),Toggle(after.BlockStorage));
            Compare(id,"Live View",Share(before.ShareMode),Share(after.ShareMode));
            Compare(id,"Browsing mode",Web(before.WebMode),Web(after.WebMode));
            var oldSites=Sites(before);
            var newSites=Sites(after);
            foreach(var name in oldSites.Keys.Union(newSites.Keys).Order(StringComparer.Ordinal))
                Compare(id,"Site · "+name,oldSites.GetValueOrDefault(name,"No rule"),newSites.GetValueOrDefault(name,"No rule"));
            foreach(var name in before.Apps.Keys.Union(after.Apps.Keys).Order(StringComparer.Ordinal))
                Compare(id,"App · "+name,Limit(before,name),Limit(after,name));
        }
        return result;
    }
}
