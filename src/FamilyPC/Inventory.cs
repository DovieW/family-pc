using Microsoft.Win32;
using System.Runtime.Versioning;

namespace FamilyPC;

[SupportedOSPlatform("windows")]
internal static class Inventory
{
    private const string Uninstall=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private static string? Label(object? raw)
    {
        if(raw is not string value)return null;
        value=string.Concat(value.Where(c=>!char.IsControl(c)).Take(120)).Trim();
        return value.Length==0?null:value;
    }

    public static ProgramSnapshot Scan(Child child,ProgramCatalog catalog)
    {
        var items=new HashSet<InstalledProduct>();
        bool partial=false;
        void Read(RegistryKey parent,string path,string source,bool apps=false)
        {
            try
            {
                using var list=parent.OpenSubKey(path);
                if(list==null){if(source=="Profile")partial=true;return;}
                foreach(string id in list.GetSubKeyNames())
                {
                    if(items.Count>=750){partial=true;break;}
                    if(apps)
                    {
                        var parts=id.Split('_');
                        if(parts.Length>=2 && Label(parts[0]) is { } product)
                            items.Add(new(product,null,Label(parts[1]),source));
                        continue;
                    }
                    using var key=list.OpenSubKey(id);
                    if(key==null || key.GetValue("SystemComponent") is 1)continue;
                    string? Field(string name)=>Label(key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames));
                    if(Field("DisplayName") is { } label)items.Add(new(label,Field("Publisher"),Field("DisplayVersion"),source));
                }
            }
            catch(Exception e) when(e is IOException or System.Security.SecurityException or UnauthorizedAccessException)
            {partial=true;}
        }
        foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
        {
            using var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view);
            Read(machine,Uninstall,"Computer");
        }
        Read(Registry.Users,child.Sid+"\\"+Uninstall,"Profile");
        Read(Registry.Users,child.Sid+@"\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages","Package",true);
        var paths=catalog.Executables.ToLookup(ProgramCatalog.Present);
        return new(DateTimeOffset.UtcNow,[..items.OrderBy(p=>p.Name,StringComparer.OrdinalIgnoreCase)],
            [..paths[true].Select(ProgramCatalog.Name).Distinct().Order()],
            [..paths[false].Select(ProgramCatalog.Name).Distinct().Order()],partial);
    }
}
