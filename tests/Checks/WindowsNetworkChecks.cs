using FamilyPC;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

// Run only on a disposable, elevated Windows test runner. No production
// account, configuration or network connection is involved.
[SupportedOSPlatform("windows")]
internal static class WindowsNetworkChecks
{
    internal static void Run()
    {
        var includes=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Windows Kits","10","Include");
        var header=Directory.EnumerateDirectories(includes).OrderDescending()
            .Select(dir=>Path.Combine(dir,"um","fwpmu.h")).First(File.Exists);
        var text=File.ReadAllText(header);
        void Compare(string key,Guid value)
        {
            var body=Regex.Match(text,@"DEFINE_GUID\s*\(\s*"+key+@"\s*,([^)]+)\)",RegexOptions.CultureInvariant);
            var fields=Regex.Matches(body.Groups[1].Value,@"0[xX]([a-fA-F0-9]+)")
                .Select(x=>Convert.ToUInt32(x.Groups[1].Value,16)).ToArray();
            if(fields.Length!=11 || new Guid(unchecked((int)fields[0]),unchecked((short)fields[1]),
                unchecked((short)fields[2]),fields.Skip(3).Select(x=>checked((byte)x)).ToArray())!=value)
                throw new InvalidOperationException("Installed Windows SDK mismatch for "+key);
        }
        Compare("FWPM_LAYER_ALE_AUTH_CONNECT_V4",InternetRule.V4);
        Compare("FWPM_LAYER_ALE_AUTH_CONNECT_V6",InternetRule.V6);
        Compare("FWPM_CONDITION_ALE_USER_ID",InternetRule.UserId);
        Compare("FWPM_CONDITION_ALE_APP_ID",InternetRule.AppId);
        Console.WriteLine("PASS  Windows SDK filtering identifiers");
        InternetRules.Rehearse();
        Console.WriteLine("PASS  Windows accepted both address families with and without application conditions. Transaction aborted and cleanup verified.");
    }
}
