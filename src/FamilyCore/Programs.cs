using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace FamilyPC;

// Only the elevated, local reviewer can associate an executable with a rule.
// Neither an observed foreground name nor a telephone request is a file path.
public sealed record ProgramCatalog(bool Network, string[] Executables)
{
    public static ProgramCatalog Read(Files files)
    {
        string path=files.PathOf("programs.json");
        var catalog=File.Exists(path)?Files.Read<ProgramCatalog>(path):new(false,[]);
        Guard.That(catalog.Executables.Length<=256,"Review up to 256 executable paths.");
        foreach(var executable in catalog.Executables) _=Name(executable);
        return catalog;
    }

    public static string Name(string path)
    {
        Guard.That(path!=null && path.Length<=512 &&
            Regex.IsMatch(path,@"\A[A-Za-z]:\\Program Files(?: \(x86\))?\\(?:[^\\/:*?""<>|%\x00-\x1F]+\\)+[^\\/:*?""<>|%\x00-\x1F]+\.exe\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant) &&
            !path.Split('\\').Any(p=>p.EndsWith(' ') || p.EndsWith('.')),"Select an application under Program Files.");
        string name=Guard.App(path![(path!.LastIndexOf('\\')+1)..]);
        Guard.That(!Guard.ProtectedApps.Contains(name),"Choose an ordinary application.");
        return name;
    }

    [SupportedOSPlatform("windows")]
    public static bool Present(string path)
    {
        _=Name(path);
        if(!File.Exists(path) || Path.GetFullPath(path)!=path ||
            !new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86}.Any(folder=>
                path.StartsWith(Environment.GetFolderPath(folder)+"\\",StringComparison.OrdinalIgnoreCase))) return false;
        try
        {
            for(FileSystemInfo? node=new FileInfo(path);node!=null;node=node is FileInfo file?file.Directory:((DirectoryInfo)node).Parent)
                if(node.Attributes.HasFlag(FileAttributes.ReparsePoint))return false;
            return true;
        }
        catch(Exception error) when(error is UnauthorizedAccessException or IOException){return false;}
    }

    public void Save(Files files)
    {
        Guard.That(Executables.Length<=256 && Executables.Distinct(StringComparer.OrdinalIgnoreCase).Count()==Executables.Length,"Duplicate or excessive paths.");
        foreach(var path in Executables) _=Name(path);
        Files.Write(files.PathOf("programs.json"),this);
    }
}

public sealed record InstalledProduct(string Name,string? Publisher,string? Version,string Source);
public sealed record SeenApp(string App,DateOnly LastDay,long Seconds);
public sealed record ProgramSnapshot(DateTimeOffset Updated, InstalledProduct[] Products,string[] Reviewed,string[] Missing, bool Partial);
public sealed record ProgramReport(ProgramSnapshot? Inventory, SeenApp[] Observed, bool Enabled)
{
    public static ProgramReport For(Files files,Device device,string child)
    {
        Guard.That(device.Children.Any(c=>c.Id==child),"Unknown child.");
        var policy=files.LoadPolicy(device);
        if(!policy.Checks.Inventory)return new(null,[],false);
        string path=files.PathOf($"reports/inventory-{child}.json");
        return new(File.Exists(path)?Files.Read<ProgramSnapshot>(path):null,files.History.Observed(child),true);
    }
}

public sealed partial class History
{
    public SeenApp[] Observed(string child)
    {
        if(!File.Exists(path))return [];
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            SELECT app,MAX(day),SUM(seconds) FROM activity WHERE child=$child
            AND app<>'' GROUP BY app ORDER BY 2 DESC,3 DESC,1 LIMIT 500
            """;
        cmd.Parameters.AddWithValue("$child",child);
        using var reader=cmd.ExecuteReader();
        var apps=new List<SeenApp>();
        while(reader.Read())apps.Add(new(reader.GetString(0),DateOnly.ParseExact(reader.GetString(1),"yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture),reader.GetInt64(2)));
        return [..apps];
    }
}
