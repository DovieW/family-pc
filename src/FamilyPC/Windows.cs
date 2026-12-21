using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace FamilyPC;

[SupportedOSPlatform("windows")]
public sealed record ConsoleSession(int Id, string Sid, string State, long IdleTicks = 0)
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct Info
    {
        public uint Level;
        // WTSINFOEXW contains an 8-byte aligned WTSINFOEX_LEVEL1_W union.
        public int Padding, Id, Connection, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 33)] public string Station;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 21)] public string User;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 18)] public string Domain;
        public long Logon, Connect, Disconnect, LastInput, Current;
        public uint IncomingBytes, OutgoingBytes, IncomingFrames, OutgoingFrames, InCompressed, OutCompressed;
    }

    [DllImport("kernel32.dll")] static extern int WTSGetActiveConsoleSessionId();
    [DllImport("wtsapi32.dll", SetLastError = true)]
    static extern bool WTSQueryUserToken(int id, out SafeAccessTokenHandle token);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    static extern bool WTSQuerySessionInformationW(IntPtr server, int id, int kind, out IntPtr data, out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr data);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    static extern bool WTSDisconnectSession(IntPtr server, int id, bool wait);
    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern bool WTSSendMessageW(IntPtr server, int id, string title, int titleSize,
        string body, int bodySize, int style, int timeout, out int response, bool wait);

    public static ConsoleSession? Read()
    {
        int id = WTSGetActiveConsoleSessionId();
        if (id == -1) return null;
        if (!WTSQueryUserToken(id, out var token))
        {
            int error = Marshal.GetLastWin32Error();
            if (error == 1008) return null; // No user is signed in.
            throw new Win32Exception(error);
        }
        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
        {
            var sid = identity.User?.Value;
            if (sid == null || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                return null;
            if (!WTSQuerySessionInformationW(IntPtr.Zero, id, 25, out var data, out var size))
                throw new Win32Exception();
            try
            {
                Guard.That(size >= Marshal.SizeOf<Info>(), "Session information unavailable.");
                var info = Marshal.PtrToStructure<Info>(data);
                Guard.That(info.Level == 1 && info.Id == id, "Session changed.");
                if (info.Connection != 0 || info.Flags == 0) return new(id, sid, "locked");
                Guard.That(info.Flags == 1, "Unknown lock status.");
                long idle = info.LastInput > 0 && info.Current > info.LastInput ? info.Current - info.LastInput : 0;
                return new(id, sid, idle >= TimeSpan.FromMinutes(3).Ticks ? "idle" : "active", idle);
            }
            finally { WTSFreeMemory(data); }
        }
    }

    public bool Pause(ChildOptions? idleOnly = null)
    {
        var current = Read();
        if (current?.Id != Id || current.Sid != Sid || current.State == "locked") return false;
        if (idleOnly != null && !idleOnly.LocksAfter(current.IdleTicks)) return false;
        if (!WTSDisconnectSession(IntPtr.Zero, Id, false)) throw new Win32Exception();
        return true;
    }

    public void Notify(string text)
    {
        const string title = "Family PC";
        if (!WTSSendMessageW(IntPtr.Zero, Id, title, title.Length * 2, text, text.Length * 2, 64, 20, out _, false))
            throw new Win32Exception();
    }
}

public sealed record BrowserLists(string[] Blocked, string[] Allowed)
{
    public static BrowserLists From(Rule rule)
    {
        var blocks = rule.BlockedSites ?? [];
        return new(rule.WebMode == "approved" ? ["*", ..blocks] : blocks,
            rule.Sites.Select(site => "https://" + site).ToArray());
    }
}

[SupportedOSPlatform("windows")]
public static class Browsers
{
    private static readonly string[] Paths = [@"Software\Policies\Microsoft\Edge", ChromePrivacy.Path];
    private const string Owner = "FamilyPCManaged";
    private static readonly string[] Lists = ["URLBlocklist", "URLAllowlist"];

    private static bool Owned(RegistryKey key) => key.GetValue(Owner) is 1;

    public static string Sync(Child profile, Rule rule, bool enforce)
    {
        using var hive = Registry.Users.OpenSubKey(profile.Sid, writable:enforce);
        if (hive is null) return "pending";
        return Apply(hive, rule, enforce);
    }

    public static string Apply(RegistryKey hive, Rule rule, bool enforce)
    {
        var privacy = ChromePrivacy.Sync(hive, enforce, rule.Controls.BlockIncognito);
        var guest=ChromePrivacy.Guest(hive,enforce,rule.Controls.BlockGuest);
        if(guest is ChromePrivacy.Action.Conflict or ChromePrivacy.Action.Retained)privacy=guest;
        if (!rule.Controls.Websites)
        {
            bool conflict = false;
            foreach (var path in Paths)
            {
                using var browser = hive.OpenSubKey(path, writable:enforce);
                if (browser == null || !Owned(browser)) continue;
                if (!enforce) return "retained";
                foreach (var list in Lists)
                {
                    using var key = browser.OpenSubKey(list, writable:true);
                    if (key == null)
                    {
                        browser.DeleteValue(Owner + list,false);
                        continue;
                    }
                    var prior = browser.GetValue(Owner + list) as string[];
                    foreach (string name in key.GetValueNames())
                    {
                        // Version 0.2 used only a list ownership marker. Keep entries
                        // another administrator added or edited after the last write.
                        if (int.TryParse(name, out int i) && i > 0 && name == i.ToString() &&
                            (prior == null || (i <= prior.Length && Equals(key.GetValue(name),prior[i-1]))))
                            key.DeleteValue(name,false);
                        else conflict = true;
                    }
                    if (key.ValueCount == 0 && key.SubKeyCount == 0) browser.DeleteSubKey(list,false);
                    else conflict = true;
                    browser.DeleteValue(Owner + list,false);
                }
                browser.DeleteValue(Owner,false);
            }
            if (conflict || privacy == ChromePrivacy.Action.Conflict) return "conflict";
            return privacy == ChromePrivacy.Action.Retained ? "retained" : "off";
        }
        var lists = BrowserLists.From(rule);
        foreach (var path in Paths)
        {
            using var existing = hive.OpenSubKey(path);
            if (existing == null) continue;
            if (!Owned(existing) && existing.GetSubKeyNames().Intersect(Lists, StringComparer.OrdinalIgnoreCase).Any())
                return "conflict";
            if (Owned(existing) && !enforce) return "retained";
            if (Owned(existing) && (HasOtherEntries(existing,Lists[0],lists.Blocked) ||
                HasOtherEntries(existing,Lists[1],lists.Allowed)))return "conflict";
        }
        if (!enforce) return privacy == ChromePrivacy.Action.Retained ? "retained" : "preview";
        foreach (var path in Paths)
        {
            using var browser = hive.CreateSubKey(path);
            if (!Owned(browser)) browser.SetValue(Owner, 1);
            // Restrict first. A partial update must never clear the block rule.
            using var deny = browser.CreateSubKey(Lists[0]);
            Replace(deny, lists.Blocked);
            using var allow = browser.CreateSubKey(Lists[1]);
            Replace(allow, lists.Allowed);
            Remember(browser, Lists[0], lists.Blocked);
            Remember(browser, Lists[1], lists.Allowed);
        }
        return privacy == ChromePrivacy.Action.Conflict ? "conflict" : "written";
    }

    // Accept the previous or desired value during a retry after an interrupted
    // write. Re-create missing values, but preserve later additions and edits.
    private static bool HasOtherEntries(RegistryKey browser,string name,string[] desired)
    {
        using var key=browser.OpenSubKey(name);
        if(key==null)return false;
        if(key.SubKeyCount!=0)return true;
        var prior=browser.GetValue(Owner+name) as string[];
        foreach(var entry in key.GetValueNames())
        {
            if(!int.TryParse(entry,out int i) || i<=0 || entry!=i.ToString())return true;
            if(prior==null)continue; // original numbered list format
            object? value=key.GetValue(entry);
            if(i<=prior.Length && Equals(value,prior[i-1]))continue;
            if(i>desired.Length || !Equals(value,desired[i-1]))return true;
        }
        return false;
    }

    private static void Remember(RegistryKey browser, string name, string[] entries)
    {
        if (browser.GetValue(Owner + name) is not string[] old || !old.SequenceEqual(entries))
            browser.SetValue(Owner + name, entries, RegistryValueKind.MultiString);
    }

    private static void Replace(RegistryKey list, string[] entries)
    {
        var desired = entries.Select((v, i) => (Name: (i + 1).ToString(), Value: v))
            .ToDictionary(x => x.Name, x => x.Value);
        foreach (var (key, value) in desired)
            if (!Equals(list.GetValue(key), value)) list.SetValue(key, value, RegistryValueKind.String);
        foreach (string key in list.GetValueNames().Except(desired.Keys)) list.DeleteValue(key, false);
    }
}

[SupportedOSPlatform("windows")]
public static class Storage
{
    private const string Path = @"Software\Policies\Microsoft\Windows\RemovableStorageDevices";
    private const string Owner = "FamilyPCManaged";

    public static string Sync(Child child, bool blocked, bool enforce)
    {
        using var hive = Registry.Users.OpenSubKey(child.Sid, writable:true);
        return hive==null ? "pending" : Apply(hive,blocked,enforce);
    }

    internal static string Apply(RegistryKey hive,bool blocked,bool enforce)
    {
        using var existing = hive.OpenSubKey(Path, writable:true);
        bool managed = existing?.GetValue(Owner) is 1;
        if (!managed && existing?.GetValue("Deny_All") != null) return "conflict";
        if (!enforce || !blocked)
        {
            if (managed)
            {
                var current=existing!.GetValue("Deny_All");
                if(current is 1)existing.DeleteValue("Deny_All", false);
                existing.DeleteValue(Owner, false);
                if(current!=null && current is not 1)return "conflict";
            }
            return enforce ? "allowed" : "preview";
        }
        if (!managed || existing!.GetValue("Deny_All") is not 1)
        {
            using var key = hive.CreateSubKey(Path);
            key.SetValue(Owner,1,RegistryValueKind.DWord);
            key.SetValue("Deny_All",1,RegistryValueKind.DWord);
        }
        return "written";
    }
}
