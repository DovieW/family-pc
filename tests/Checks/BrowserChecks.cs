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
            check(ChromePrivacy.Guest(child,false,true)==ChromePrivacy.Action.Ignore && chrome.GetValue("BrowserGuestModeEnabled")==null,
                "preview leaves Guest alone");
            check(ChromePrivacy.Guest(child,true,true)==ChromePrivacy.Action.Apply && chrome.GetValue("BrowserGuestModeEnabled") is 0,
                "Guest disabled for this child");
            chrome.SetValue("BrowserGuestModeEnabled",1);
            check(ChromePrivacy.Guest(child,true,false)==ChromePrivacy.Action.Ignore && chrome.GetValue("BrowserGuestModeEnabled") is 1 &&
                chrome.GetValue("FamilyPCManagedGuest")==null,"preserve another administrator Guest change");
            check(ChromePrivacy.Guest(child,true,true)==ChromePrivacy.Action.Conflict,"Guest policy drift needs review");
            chrome.DeleteValue("BrowserGuestModeEnabled");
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
            var off = approved with { Options=new ChildOptions(Websites:false,BlockIncognito:false) };
            check(Browsers.Apply(child,off,false)=="retained" && chrome.GetValue(ChromePrivacy.Policy) is 1,
                "preview leaves previously managed browser settings untouched when switches are off");
            AssertLists(blocked);
            Browsers.Apply(child,approved with { Options=new ChildOptions(BlockIncognito:false) },true);
            check(chrome.GetValue(ChromePrivacy.Policy)==null && chrome.GetValue(ChromePrivacy.Owner)==null,
                "Incognito can be released independently of websites");
            AssertLists(approved);
            Browsers.Apply(child,approved with { Options=new ChildOptions(Websites:false) },true);
            check(chrome.GetValue(ChromePrivacy.Policy) is 1 && chrome.GetValue("FamilyPCManaged")==null &&
                chrome.GetValue("FamilyPCManagedURLAllowlist")==null && chrome.GetValue("FamilyPCManagedURLBlocklist")==null &&
                chrome.SubKeyCount==0 && chrome.GetValue("ExtensionSettings") as string=="fixture",
                "filtering can be disabled without changing Incognito or extension settings");
            Browsers.Apply(child,approved,true);
            AssertLists(approved);
            using var edited = chrome.OpenSubKey("URLBlocklist",true)!;
            edited.DeleteValue("2");
            check(Browsers.Apply(child,approved,true)=="written" && edited.GetValue("2") as string=="games.school.example",
                "repair a missing managed URL entry");
            edited.SetValue("2","edited.example");
            edited.SetValue("7","external.example");
            check(Browsers.Apply(child,blocked,true)=="conflict" && edited.GetValue("2") as string=="edited.example" &&
                edited.GetValue("7") as string=="external.example","a subsequent enforcement pass preserves edited and added values");
            chrome.SetValue(ChromePrivacy.Policy,2);
            check(Browsers.Apply(child,off,true)=="conflict" && edited.GetValue("1")==null &&
                edited.GetValue("2") as string=="edited.example" && edited.GetValue("7") as string=="external.example" &&
                chrome.GetValue(ChromePrivacy.Policy) is 2 && chrome.GetValue(ChromePrivacy.Owner)==null,
                "release removes only matching entries and leaves later changes alone");
            check(Browsers.Apply(child,approved,true)=="conflict" && edited.GetValue("7") as string=="external.example",
                "re-enabling refuses to overwrite other policy owners");
            Browsers.Apply(external,off,true);
            check(existing.GetValue("1") as string=="https://existing.example","turning off ignores externally managed lists");
            const string path=@"Software\Policies\Microsoft\Windows\RemovableStorageDevices";
            using var usb=sandbox.CreateSubKey("Storage");
            check(Storage.Apply(usb,true,false)=="preview" && usb.SubKeyCount==0,"preview never adds storage restrictions");
            check(Storage.Apply(usb,true,true)=="written" && Storage.Apply(usb,true,true)=="written","apply and recheck storage");
            using var devices=usb.OpenSubKey(path,true)!;
            check(devices.GetValue("Deny_All") is 1 && Storage.Apply(usb,false,true)=="allowed" &&
                devices.GetValue("Deny_All")==null && devices.GetValue("FamilyPCManaged")==null,"release only owned storage settings");
            Storage.Apply(usb,true,true);
            devices.SetValue("Deny_All",0);
            check(Storage.Apply(usb,false,true)=="conflict" && devices.GetValue("Deny_All") is 0 &&
                devices.GetValue("FamilyPCManaged")==null && Storage.Apply(usb,true,true)=="conflict",
                "protect another administrator's removable storage change");
            check(adult.SubKeyCount == 0 && adult.ValueCount == 0, "sibling registry fixture untouched");
        }
        finally { user.DeleteSubKeyTree(name,false); }
    }
}
