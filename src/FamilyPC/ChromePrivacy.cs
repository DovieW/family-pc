using Microsoft.Win32;
using System.Runtime.Versioning;

namespace FamilyPC;

public static class ChromePrivacy
{
    public const string Path = @"Software\Policies\Google\Chrome";
    public const string Policy = "IncognitoModeAvailability";
    public const string Owner = "FamilyPCManagedIncognito";
    public const string Exceptions = "IncognitoModeUrlAllowlist";
    public const int Disabled = 1;
    public enum Action { Ignore, Apply, Conflict, Retained }

    public static Action Plan(bool enforce, bool managed, object? current)
    {
        if (!enforce) return managed ? Action.Retained : Action.Ignore;
        if (current is Disabled) return Action.Ignore;
        if (current != null && !managed) return Action.Conflict;
        return Action.Apply;
    }

    [SupportedOSPlatform("windows")]
    public static Action Guest(RegistryKey hive,bool enforce,bool enabled)
    {
        const string setting="BrowserGuestModeEnabled",receipt="FamilyPCManagedGuest";
        using var current=hive.OpenSubKey(Path);
        bool managed=current?.GetValue(receipt) is 1;
        var value=current?.GetValue(setting);
        if(!enforce)return managed?Action.Retained:Action.Ignore;
        if(!enabled)
        {
            if(!managed)return Action.Ignore;
            using var owned=hive.OpenSubKey(Path,true);
            if(owned?.GetValue(setting) is 0)owned.DeleteValue(setting,false);
            owned?.DeleteValue(receipt,false);
            return Action.Ignore;
        }
        if(value is 0)return Action.Ignore;
        if(value!=null)return Action.Conflict;
        using var key=hive.CreateSubKey(Path);
        key.SetValue(receipt,1,RegistryValueKind.DWord);
        key.SetValue(setting,0,RegistryValueKind.DWord);
        return Action.Apply;
    }

    // The caller supplies only a loaded, enrolled child's hive.
    [SupportedOSPlatform("windows")]
    public static Action Sync(RegistryKey childHive, bool enforce, bool enabled = true)
    {
        using var existing = childHive.OpenSubKey(Path);
        if (!enabled && !enforce) return existing?.GetValue(Owner) is 1 ? Action.Retained : Action.Ignore;
        if (!enabled)
        {
            if (existing?.GetValue(Owner) is 1)
            {
                using var owned = childHive.OpenSubKey(Path, writable:true);
                if (owned?.GetValue(Policy) is Disabled) owned.DeleteValue(Policy, false);
                owned?.DeleteValue(Owner, false);
            }
            return Action.Ignore;
        }
        var action = Plan(enforce, existing?.GetValue(Owner) is 1, existing?.GetValue(Policy));
        if (action == Action.Apply)
        {
            using var key = childHive.CreateSubKey(Path);
            key.SetValue(Owner, 1, RegistryValueKind.DWord);
            key.SetValue(Policy, Disabled, RegistryValueKind.DWord);
        }
        // Explicit URL exceptions take precedence. Report them for review
        // without deleting a pre-existing administrator policy.
        if (enforce)
        {
            using var userExceptions = childHive.OpenSubKey(Path + "\\" + Exceptions);
            using var machineExceptions = Registry.LocalMachine.OpenSubKey(Path + "\\" + Exceptions);
            if (userExceptions?.ValueCount > 0 || machineExceptions?.ValueCount > 0)
                return Action.Conflict;
        }
        return action;
    }
}
