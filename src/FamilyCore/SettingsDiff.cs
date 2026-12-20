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
        foreach (var (id,rule) in current.Rules)
        {
            var before=ProfileSettings.From(rule);
            var after=ProfileSettings.From(proposed.Rules[id]);
            Switches(id,before.Options,after.Options,OptionsCatalog.Child);
            Compare(id,"Idle lock",Idle(before.Options.IdleLockMinutes),Idle(after.Options.IdleLockMinutes));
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
