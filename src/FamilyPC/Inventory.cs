using Microsoft.Win32;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace FamilyPC;

[SupportedOSPlatform("windows")]
internal static class Inventory
{
    private const string Uninstall=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Packages=@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
    private static string? Label(object? raw)
    {
        if(raw is not string value)return null;
        value=string.Concat(value.Where(c=>!char.IsControl(c) && char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format)
            .Take(120)).Trim();
        return value.Length==0?null:value;
    }

    private static string Key(string id)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToUpperInvariant())));

    internal static ProductSource Read(RegistryKey? parent,string path,string scope,bool shared,ProgramCatalog verified,
        string? architecture=null,bool packages=false)
    {
        var entries=new List<ProductEntry>();
        bool complete=true;
        try
        {
            using var list=parent?.OpenSubKey(path);
            if(list==null)return new(scope,shared,false,[]);
            foreach(string id in list.GetSubKeyNames().Order(StringComparer.OrdinalIgnoreCase))
            {
                if(entries.Count>=1500){complete=false;break;}
                if(packages)
                {
                    // Full package names include version and architecture. A
                    // version change must not appear as a second installation.
                    var parts=id.Split('_');
                    if(parts.Length==5 && Label(parts[0]) is {} name)
                    {
                        var stable=string.Join('_',parts[0],parts[2],parts[3],parts[4]);
                        entries.Add(new(Key(stable),new(name,null,Label(parts[1]),"Package",Label(parts[2]))));
                    }
                    else complete=false;
                    continue;
                }
                using var key=list.OpenSubKey(id);
                if(key==null){complete=false;continue;}
                if(key.GetValue("SystemComponent") is 1)continue;
                string? Field(string name)=>key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                if(Label(Field("DisplayName")) is not {} label)continue;
                string? app=shared?verified.MatchProduct(Field("DisplayIcon"),Field("InstallLocation")):null;
                entries.Add(new(Key(id),new(label,Label(Field("Publisher")),Label(Field("DisplayVersion")),
                    shared?"Computer":"Profile",architecture,app)));
            }
        }
        catch(Exception e) when(e is IOException or System.Security.SecurityException or UnauthorizedAccessException)
        {complete=false;}
        if(entries.DistinctBy(e=>e.Key).Count()!=entries.Count)complete=false;
        return new(scope,shared,complete,[..entries]);
    }

    internal static ProductSource[] Machine(ProgramCatalog verified)
    {
        using var wide=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
        using var narrow=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry32);
        return [Read(wide,Uninstall,"computer64",true,verified,"64-bit list"),
            Read(narrow,Uninstall,"computer32",true,verified,"32-bit list")];
    }

    public static ProductScan Scan(Child child,ProgramCatalog catalog,ProgramCatalog verified,ProductSource[] shared)
    {
        using var profile=Registry.Users.OpenSubKey(child.Sid);
        ProductSource[] sources=[..shared,Read(profile,Uninstall,"profile",false,verified),
            Read(profile,Packages,"packages",false,verified,packages:true)];
        var products=sources.SelectMany(s=>s.Entries).Select(p=>p.Product).Distinct().OrderBy(p=>p.Name,StringComparer.OrdinalIgnoreCase);
        var found=verified.Executables.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paths=catalog.Executables.ToLookup(found.Contains);
        return new(new(DateTimeOffset.UtcNow,[..products],
            [..paths[true].Select(ProgramCatalog.Name).Distinct().Order()],
            [..paths[false].Select(ProgramCatalog.Name).Distinct().Order()],sources.Any(s=>!s.Complete),
            [..sources.Where(s=>!s.Complete).Select(s=>s.Name)]),sources);
    }
}
