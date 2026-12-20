using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FamilyPC;

// All Windows sessions count, including administrators, visitors and RDP.
// An unreadable session cannot be considered idle.
[SupportedOSPlatform("windows")]
internal static class WindowsIdle
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Station { public int Id; public IntPtr Name; public int State; }
    [DllImport("wtsapi32.dll")] private static extern bool WTSEnumerateSessionsW(IntPtr server,int reserved,int version,out IntPtr entries,out int count);
    [DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformationW(IntPtr server,int id,int kind,out IntPtr data,out int size);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr data);
    [DllImport("kernel32.dll")] private static extern uint WTSGetActiveConsoleSessionId();

    private static bool Quiet(int id)
    {
        if (!WTSQuerySessionInformationW(IntPtr.Zero,id,5,out var name,out int length)) return false;
        try
        {
            if (length >= 2 && Marshal.ReadInt16(name)==0) return true; // sign-in screen
        }
        finally { WTSFreeMemory(name); }
        if (!WTSQuerySessionInformationW(IntPtr.Zero,id,25,out var data,out int size)) return false;
        try
        {
            if (size<Marshal.SizeOf<ConsoleSession.Info>()) return false;
            var info = Marshal.PtrToStructure<ConsoleSession.Info>(data);
            return info.Level==1 && info.Id==id && info.Flags==0;
        }
        finally { WTSFreeMemory(data); }
    }
    private static bool SignedInAndUnlocked()
    {
        if (!WTSEnumerateSessionsW(IntPtr.Zero,0,1,out var rows,out var count)) return true;
        try
        {
            uint console = WTSGetActiveConsoleSessionId();
            if (console == uint.MaxValue || count<=0) return true;
            bool seen=false;
            for (int i=0;i<count;i++)
            {
                var s=Marshal.PtrToStructure<Station>(rows+i*Marshal.SizeOf<Station>());
                if (s.Id==0) continue;
                if (s.Id==console) seen=true;
                if (s.State is 4 or 6 && s.Id!=console) continue; // disconnected or listening
                if (s.State is not (0 or 1 or 4) || !Quiet(s.Id)) return true;
            }
            return !seen;
        }
        finally { WTSFreeMemory(rows); }
    }
    private static int Count(string name)
    {
        var matches = Process.GetProcessesByName(name);
        foreach (var p in matches) p.Dispose();
        return matches.Length;
    }

    internal static bool Busy(Files files, UpdateSettings settings)
    {
        if (SignedInAndUnlocked() || Count("sshd-session")>0 || Count("sshd")>1) return true;
        var activity = files.PathOf("control/last-view.txt");
        if (File.GetLastWriteTimeUtc(activity)>DateTime.UtcNow.AddMinutes(-settings.QuietMinutes)) return true;
        var usage = files.LoadUsage();
        if ((DateTimeOffset.UtcNow-usage.Updated).TotalSeconds is < -5 or > 45) return true;
        return usage.Now.Values.Any(r=>r.State is "active" or "idle" or "unknown");
    }
}
