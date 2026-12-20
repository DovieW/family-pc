using FamilyPC;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace FamilyCompanion;

internal static class ScreenSharing
{
    [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint id);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(SafeAccessTokenHandle token,int type,
        out int value,int size,out int actual);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformationW(IntPtr handle,
        int index, StringBuilder value, int length, out int needed);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    private static bool AtConsole(uint ownSession)
    {
        if (ownSession == 0 || ownSession != WTSGetActiveConsoleSessionId()) return false;
        var desktop = OpenInputDesktop(0,false,1); // DESKTOP_READOBJECTS
        if (desktop == IntPtr.Zero) return false;
        try
        {
            var name = new StringBuilder(64);
            return GetUserObjectInformationW(desktop,2,name,name.Capacity*2,out _) &&
                "Default".Equals(name.ToString(),StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseDesktop(desktop); }
    }
    private static bool StandardAccount(string sid)
    {
        using var self = WindowsIdentity.GetCurrent();
        // Reject both elevated administrators and filtered UAC administrator tokens.
        return self.User?.Value == sid && !new WindowsPrincipal(self).IsInRole(WindowsBuiltInRole.Administrator)
            && GetTokenInformation(self.AccessToken,18,out int elevation,4,out _) && elevation == 1;
    }

    internal static async Task Listen(string sid, ChildPanel panel, CancellationToken token)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        uint ownSession = (uint)process.SessionId;
        if (!StandardAccount(sid)) return;
        while (!token.IsCancellationRequested)
        {
            try
            {
                // Only the machine's FamilyPC dashboard service can ask. No network or sibling clients.
                var acl = new PipeSecurity();
                acl.SetAccessRuleProtection(true,false);
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                    PipeAccessRights.FullControl,AccessControlType.Deny));
                acl.AddAccessRule(new PipeAccessRule(new NTAccount(@"NT SERVICE\FamilyPC"),
                    PipeAccessRights.ReadWrite,AccessControlType.Allow));
                using var pipe = NamedPipeServerStreamAcl.Create(Sharing.Pipe(sid),PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.FirstPipeInstance,512,65536,acl);
                await pipe.WaitForConnectionAsync(token);
                if (!GetNamedPipeClientSessionId(pipe.SafePipeHandle,out uint client) || client != 0 ||
                    !AtConsole(ownSession) || !StandardAccount(sid)) continue;
                await Share(pipe,panel,ownSession,token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception)
            {
                // Fail closed when Windows or the dashboard service is unavailable.
                if (token.IsCancellationRequested) return;
                try { await Task.Delay(TimeSpan.FromSeconds(2), token); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private static async Task Share(NamedPipeServerStream pipe, ChildPanel panel,uint ownSession,CancellationToken token)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(token);
        var cancel = session.Token;
        using var encoder = new ReadingFrames();
        var prompt = await panel.InvokeAsync(() => panel.BeginVisit(session),cancel);
        if (prompt == null) return;
        try
        {
            long start = Environment.TickCount64;
            byte[] command = new byte[1];
            while (!cancel.IsCancellationRequested)
            {
                session.CancelAfter(TimeSpan.FromSeconds(Sharing.SilenceSeconds));
                await pipe.ReadExactlyAsync(command,cancel);
                if (command[0] is < 1 or > 3 || !AtConsole(ownSession)) break;
                var grant = await panel.InvokeAsync(() => prompt.Permit,cancel);
                long age = Environment.TickCount64-start;
                if (age >= (grant == null ? Sharing.InviteSeconds : Sharing.MaximumSeconds) * 1000) break;
                if (grant == null)
                {
                    await Sharing.WriteAsync(pipe,ReadOnlyMemory<byte>.Empty,cancel);
                    continue;
                }
                bool Visible() => !cancel.IsCancellationRequested && IsWindowVisible(grant.Window) &&
                    !IsIconic(grant.Window) && AtConsole(ownSession);
                if (!Visible() || !Screen.AllScreens.Any(s => s.DeviceName == grant.Name && s.Bounds == grant.Bounds)) break;
                var bytes = encoder.ReadDisplay(grant.Bounds,command[0]);
                if (!Visible()) break;
                await Sharing.WriteAsync(pipe,bytes,cancel);
            }
        }
        finally
        {
            session.Cancel();
            if (!token.IsCancellationRequested)
                await panel.InvokeAsync(() => prompt.Finish(session),token);
        }
    }
}
