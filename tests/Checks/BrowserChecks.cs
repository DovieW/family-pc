using FamilyPC;
using Microsoft.Win32;
using System.Runtime.Versioning;

internal static class BrowserChecks
{
    public static void Run(Rule fixture, Action<bool,string> check, bool mutant)
    {
        var approved = fixture with { WebMode="approved", Sites=["school.example","math.school.example"],
            BlockedSites=["games.school.example","videos.example"] };
        var blocked = fixture with { WebMode="blocked", Sites=["math.school.example"], BlockedSites=["school.example"] };
        approved.Validate();
        blocked.Validate();
        var first = BrowserLists.From(approved);
        check(first.Blocked.SequenceEqual(["*","games.school.example","videos.example"]) &&
            first.Allowed.SequenceEqual(["https://school.example","https://math.school.example"]),
            "approved-only mode includes the catch-all, narrower blocks and HTTPS exceptions");
        var next = BrowserLists.From(blocked);
        check(next.Blocked.SequenceEqual(["school.example"]) && next.Allowed.SequenceEqual(["https://math.school.example"]),
            "blocklist mode retains the specific HTTPS exception and removes the catch-all");
        var open = BrowserLists.From(blocked with { BlockedSites=null, Sites=[] });
        check(open.Blocked.Length == 0 && open.Allowed.Length == 0, "empty website lists stay empty");
        if (!mutant && OperatingSystem.IsWindows()) RegistryFixture(approved, blocked, check);
    }

    [SupportedOSPlatform("windows")]
    private static void RegistryFixture(Rule approved, Rule blocked, Action<bool,string> check)
    {
        var name = @"Software\FamilyPCFixture-" + Guid.NewGuid().ToString("N");
        string[] browsers = [@"Software\Policies\Google\Chrome", @"Software\Policies\Microsoft\Edge"];
        using var user = Registry.CurrentUser;
        try
        {
            using var sandbox = user.CreateSubKey(name);
            using var child = sandbox.CreateSubKey("Child");
            using var adult = sandbox.CreateSubKey("Admin");
            check(Browsers.Apply(child,approved,false) == "preview" && child.SubKeyCount == 0,
                "preview creates no browser policies");
            using var chrome = child.CreateSubKey(browsers[0]);
            chrome.SetValue("ExtensionSettings","fixture");
            using var external = sandbox.CreateSubKey("External");
            using var existing = external.CreateSubKey(browsers[1]+@"\URLAllowlist");
            existing.SetValue("1","https://existing.example");
            check(Browsers.Apply(external,approved,true) == "conflict" &&
                existing.GetValue("1") as string == "https://existing.example", "external URL policy is preserved");
            void AssertLists(Rule rule)
            {
                var expected = BrowserLists.From(rule);
                foreach (string browser in browsers)
                {
                    void Verify(string list,string[] wanted)
                    {
                        using var key = child.OpenSubKey(browser + "\\" + list);
                        check(key != null && key.ValueCount == wanted.Length &&
                            wanted.Select((item,i) => key.GetValue((i+1).ToString()) as string == item).All(v => v),
                            $"isolated {browser} {list} {rule.WebMode} values");
                    }
                    Verify("URLBlocklist",expected.Blocked);
                    Verify("URLAllowlist",expected.Allowed);
                }
            }
            Browsers.Apply(child,approved,true);
            AssertLists(approved);
            check(chrome.GetValue("IncognitoModeAvailability") is 1 &&
                chrome.GetValue("ExtensionSettings") as string == "fixture", "Chrome Incognito and extension policies coexist");
            Browsers.Apply(child,blocked,true);
            AssertLists(blocked);
            check(Browsers.Apply(child,approved,false) == "retained", "preview reports existing policies without overwriting");
            AssertLists(blocked);
            check(adult.SubKeyCount == 0 && adult.ValueCount == 0, "sibling registry fixture untouched");
        }
        finally { user.DeleteSubKeyTree(name,false); }
    }
}
