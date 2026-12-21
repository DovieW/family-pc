using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FamilyPC;

public sealed record UpdateSettings(string Repository, string PublicKey, int StartHour = 2, int EndHour = 5, int QuietMinutes = 10)
{
    public void Validate()
    {
        Guard.That(Regex.IsMatch(Repository,@"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9][a-zA-Z0-9_.-]{0,99}\z")
            && PublicKey.StartsWith("-----BEGIN PUBLIC KEY-----",StringComparison.Ordinal) &&
            StartHour is >=0 and <=23 && EndHour is >=1 and <=24 && EndHour != StartHour &&
            QuietMinutes is >=1 and <=120,"Invalid update settings.");
        using var verifier = RSA.Create();
        verifier.ImportFromPem(PublicKey);
        Guard.That(verifier.KeySize >= 3072,"Use a release verification key of at least 3072 bits.");
    }
    public bool InWindow(int hour) => StartHour == EndHour ? false : StartHour < EndHour
        ? hour >= StartHour && hour < EndHour : hour >= StartHour || hour < EndHour;
}

public sealed record ReleaseInfo(int Schema, string Product, string Repository, string Version, long Bytes, string Sha256)
{
    public const string Archive = "FamilyPC-win-x64.zip";
    public const string Manifest = "family-pc-release.json";
    public const string Signature = "family-pc-release.sig";
    public const int MaxLength = 192 * 1024 * 1024;
    public static Version Parse(string value)
    {
        Guard.That(System.Version.TryParse(value,out var v) && v.Build >= 0 && v.Revision == -1 &&
            value == v.ToString(3), "Expected a three-part release version.");
        return v!;
    }
    public static Version Installed(string path) =>
        Parse(AssemblyName.GetAssemblyName(Path.Combine(path,"FamilyPC.dll")).Version!.ToString(3));

    public static ReleaseInfo Verify(UpdateSettings settings, byte[] data, byte[] signature)
    {
        settings.Validate();
        using var key = RSA.Create();
        key.ImportFromPem(settings.PublicKey);
        Guard.That(data.Length is >0 and <=4096 && signature.Length <=1024 &&
            key.VerifyData(data,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pss),
            "Release signature did not match.");
        var info = JsonSerializer.Deserialize<ReleaseInfo>(data, Files.Json) ?? throw new InvalidDataException();
        Guard.That(info.Schema == 1 && info.Product == "FamilyPC-win-x64" && info.Repository == settings.Repository &&
            info.Bytes is >0 and <=MaxLength && Regex.IsMatch(info.Sha256,@"\A[A-F0-9]{64}\z"), "Unexpected release metadata.");
        _ = Parse(info.Version);
        return info;
    }

    public void CheckPackage(Stream source)
    {
        source.Position = 0;
        Guard.That(source.Length == Bytes && Convert.ToHexString(SHA256.HashData(source)) == Sha256, "Package checksum mismatch.");
        source.Position = 0;
    }

    // A cached restore can leave a correct new DLL beside an old project
    // dependency entry. Check the active target in both executable manifests.
    private static void Dependencies(ZipArchive zip,string project,string version)
    {
        const string message="Inconsistent Windows dependencies. Run a fresh locked restore and rebuild.";
        var entry=zip.GetEntry($"app/{project}.deps.json");
        if(entry==null || entry.Length is <=0 or >4*1024*1024)throw new InvalidDataException(message);
        try
        {
            using var stream=entry.Open();
            using var document=JsonDocument.Parse(stream);
            var root=document.RootElement;
            var runtime=root.GetProperty("runtimeTarget").GetProperty("name").GetString();
            Guard.That(runtime?.EndsWith("/win-x64",StringComparison.Ordinal)==true,message);
            var target=root.GetProperty("targets").GetProperty(runtime!);
            var projects=root.GetProperty("libraries");
            foreach(string component in new[]{project,"FamilyCore"})
            {
                var key=component+"/"+version;
                Guard.That(projects.GetProperty(key).GetProperty("type").GetString()=="project" &&
                    target.GetProperty(key).GetProperty("runtime").TryGetProperty(component+".dll",out _),message);
            }
            Guard.That(target.GetProperty(project+"/"+version).GetProperty("dependencies")
                .GetProperty("FamilyCore").GetString()==version,message);
        }
        catch(Exception e) when(e is JsonException or KeyNotFoundException or InvalidOperationException)
        {throw new InvalidDataException(message,e);}
    }

    internal static void Inspect(ZipArchive zip,string version)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        Guard.That(zip.Entries.Count is >0 and <=2048,"Unexpected file count.");
        foreach (var entry in zip.Entries)
        {
            string path = entry.FullName;
            Guard.That(path.Length is >0 and <=180 && names.Add(path) &&
                path.Split('/').All(s=>s.Length > 0 && s != "." && s != ".." && !s.EndsWith('.') &&
                    Regex.IsMatch(s,@"\A[A-Za-z0-9_+.-]+\z")) &&
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) == 0 &&
                ((entry.ExternalAttributes >> 16) & 0xF000) is 0 or 0x8000 &&
                entry.Length is >=0 and <=MaxLength, "Invalid archive entry.");
            total += entry.Length;
            Guard.That(total <= 512L * 1024 * 1024, "Expanded package exceeds size limit.");
            Guard.That(!Regex.IsMatch(path,@"(?i)(^|/)(accounts\.txt|device\.json|policy\.json|updates\.json|.*\.(pem|pfx|key|db|cer))\z"),
                "Private files cannot be included in a release.");
        }
        Guard.That(new[]{"app/FamilyPC.exe","app/FamilyPC.dll","app/FamilyCompanion.exe","app/FamilyCompanion.dll",
            "app/FamilyCore.dll","app/FamilyPC.runtimeconfig.json","app/FamilyCompanion.runtimeconfig.json",
            "app/e_sqlite3.dll","app/coreclr.dll","app/hostfxr.dll","app/System.Windows.Forms.dll",
            "Release.ps1","Common.ps1","Update.ps1","Refresh-Maintenance.ps1","Policy.ps1",
            "Application-Control.ps1","Backup.ps1"}.All(names.Contains) &&
            WebShell.Assets.All(asset=>names.Contains("app/wwwroot/"+asset)),
            "Incomplete release.");
        Dependencies(zip,"FamilyPC",version);
        Dependencies(zip,"FamilyCompanion",version);
    }
    public void Extract(string file, string folder)
    {
        using var input = new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        CheckPackage(input);
        using var zip = new ZipArchive(input,ZipArchiveMode.Read);
        Inspect(zip,Version);
        Guard.That(!Directory.Exists(folder),"Use an empty staging location.");
        zip.ExtractToDirectory(folder);
        var expected=Parse(Version);
        foreach(var component in new[]{"FamilyPC","FamilyCompanion","FamilyCore"})
        {
            var assembly=AssemblyName.GetAssemblyName(Path.Combine(folder,"app",component+".dll"));
            Guard.That(assembly.Name==component && assembly.Version?.ToString(3)==expected.ToString(3),
                "Unexpected Windows component or version.");
        }
    }

    // The publisher runs on the owner's build machine. The PC receives only the public key.
    public static void NewKey(string folder,string repository)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
        else Directory.CreateDirectory(folder,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        Guard.That(!Directory.EnumerateFileSystemEntries(folder).Any(),"Use a new directory for release signing.");
        using var key = RSA.Create(3072);
        var settings = new UpdateSettings(repository,key.ExportSubjectPublicKeyInfoPem());
        settings.Validate();
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead|UnixFileMode.UserWrite;
        using (var writer = new StreamWriter(Path.Combine(folder,"signing.pem"),options)) writer.Write(key.ExportPkcs8PrivateKeyPem());
        Files.Write(Path.Combine(folder,"updates.json"),settings);
    }
    public static ReleaseInfo Sign(string folder,string file)
    {
        Guard.That(Path.GetFileName(file) == Archive,"Use the standard release archive name.");
        var directory = Path.GetDirectoryName(file)!;
        var settings = Files.Read<UpdateSettings>(Path.Combine(folder,"updates.json"));
        using var signer = RSA.Create();
        signer.ImportFromPem(File.ReadAllText(Path.Combine(folder,"signing.pem")));
        using var input = File.OpenRead(file);
        var info = new ReleaseInfo(1,"FamilyPC-win-x64",settings.Repository,
            typeof(ReleaseInfo).Assembly.GetName().Version!.ToString(3),input.Length,Convert.ToHexString(SHA256.HashData(input)));
        var data = JsonSerializer.SerializeToUtf8Bytes(info,Files.Json);
        var signature = signer.SignData(data,HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        _ = Verify(settings,data,signature);
        var tmp = Directory.CreateTempSubdirectory("family-pc-check-");
        try { info.Extract(file,Path.Combine(tmp.FullName,"package")); }
        finally { tmp.Delete(true); }
        File.WriteAllBytes(Path.Combine(directory,Manifest),data);
        File.WriteAllBytes(Path.Combine(directory,Signature),signature);
        return info;
    }
}
