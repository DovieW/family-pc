using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using FamilyPC;
using Microsoft.Win32;

namespace FamilyCompanion;

internal sealed class Companion : ApplicationContext
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint id);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);

    private readonly NotifyIcon icon;
    private long lastMessage;
    private readonly ChildPanel dashboard;
    private readonly string pipe;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    private DateTime reminded;
    private bool running, disposed, tracking, media, chromeOpen;
    private DateTime nextWindowCheck;
    private readonly CancellationTokenSource shutdown = new();
    private DateTime nextReleaseCheck;

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value;
        if (args is ["--admin"])
        {
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            {
                try { Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--admin") { UseShellExecute=true, Verb="runas" })?.Dispose(); }
                catch (System.ComponentModel.Win32Exception) { }
                return;
            }
            using var admin = new AdminPanel(new Files(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"FamilyPC")));
            Application.Run(admin);
            return;
        }
        string roster = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "accounts.txt");
        if (sid == null || !File.Exists(roster) || !File.ReadLines(roster).Contains(sid)) return;
        using var single = new Mutex(false, @"Local\FamilyPCCompanion");
        try { if (!single.WaitOne(args is ["--refresh"] ? 12000 : 0)) return; }
        catch (AbandonedMutexException) { /* The previous companion exited. */ }
        try
        {
            using var app = new Companion(sid, args is ["--refresh"]);
            Application.Run(app);
        }
        finally { single.ReleaseMutex(); }
    }

    private Companion(string sid, bool refresh)
    {
        pipe = "FamilyPC-" + sid;
        var manifest = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "FamilyPC", "chrome", sid + ".json");
        dashboard = new ChildPanel(File.Exists(manifest));
        dashboard.PageChanged += async ()=>await Poll();
        dashboard.FamilySend += async (kind,value,reason)=>await Poll(kind,value,reason);
        dashboard.Send += async (kind,value) => await Poll(kind,value);
        icon = new NotifyIcon { Icon = Ui.Logo, Text = "Family PC · Connecting", Visible = true };
        icon.Click += async (_,_) => { dashboard.Show(); dashboard.Activate(); await Poll(); };
        timer.Tick += async (_,_) => await Poll();
        timer.Start();
        if (!refresh) dashboard.Show();
        else _ = dashboard.Handle;
        var sessionToken = shutdown.Token;
        _ = Task.Run(() => ScreenSharing.Listen(sid,dashboard,sessionToken),sessionToken);
    }

    private void RefreshRelease()
    {
        if (DateTime.UtcNow < nextReleaseCheck || !dashboard.SafeToRefresh) return;
        nextReleaseCheck = DateTime.UtcNow.AddSeconds(25);
        try
        {
            using var config = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\FamilyPC");
            if (config?.GetValue("ActiveRelease") is not string id || !Guid.TryParseExact(id,"N",out _)) return;
            // The registry pointer is written by the installer only after the
            // replacement passed its health checks. No pipe input can choose a path.
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"FamilyPC");
            var path = Path.Combine(root,id,"FamilyCompanion.exe");
            if (path.Equals(Application.ExecutablePath,StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(path) || !File.Exists(Path.Combine(root,id,"accounts.txt"))) return;
            using var next = Process.Start(new ProcessStartInfo(path,"--refresh") { UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(path)! });
            if (next != null) ExitThread();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { dashboard.Feedback("The update needs another sign-in to finish."); }
    }

    private async Task Poll(string? kind = null, string? value = null,string? explanation=null)
    {
        if (running || disposed)
        {
            if (kind != null) dashboard.Feedback("Checking time. Try again in a moment.");
            return;
        }
        running = true;
        try
        {
            // Wait for the worker to confirm this account records activity.
            var window = tracking ? GetForegroundWindow() : IntPtr.Zero;
            string? label = null;
            bool playing=false;
            if (window != IntPtr.Zero && GetWindowThreadProcessId(window, out var pid) != 0)
            {
                try
                {
                    using var process = Process.GetProcessById((int)pid);
                    label = process.ProcessName;
                    if(media && !label.Equals("chrome",StringComparison.OrdinalIgnoreCase))
                        playing=await Task.Run(()=>Playback.Playing(pid),shutdown.Token);
                }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception) { }
            }
            if(DateTime.UtcNow>=nextWindowCheck)
            {
                chromeOpen=await Task.Run(Playback.ChromeWindow,shutdown.Token);
                nextWindowCheck=DateTime.UtcNow.AddSeconds(8);
            }
            if(disposed)return;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            await using var link = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await link.ConnectAsync(1500,timeout.Token);
            var request = new ChildMessage(label, kind, value, dashboard.Visible, dashboard.ShareReady,playing,Before:dashboard.Before,ChromeOpen:chromeOpen,Explanation:explanation);
            await link.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request)+"\n"),timeout.Token);
            using var reader = new StreamReader(link);
            string raw = await reader.ReadLineAsync(timeout.Token) ?? throw new IOException();
            var reply = JsonSerializer.Deserialize<ChildReply>(raw) ?? throw new IOException();
            if (disposed) return;
            tracking = reply.Activity;
            media=reply.Media;
            icon.Text = "Family PC · " + (!tracking ? "Tracking off" : !reply.Limited ? "No daily limit" :
                (int)Math.Ceiling(reply.Remaining/60.0) + " minutes left today");
            if(reply.Message is {} message && message.Id>lastMessage)
            {
                lastMessage=message.Id;
                icon.ShowBalloonTip(8000,"A note from "+message.Author,"Open My day to read your message.",ToolTipIcon.Info);
            }
            dashboard.SetSharing(reply.ShareMode);
            if (reply.Panel != null) dashboard.Display(request.Before==dashboard.Before?reply.Panel:reply.Panel with {Archive=null});
            if (reply.Feedback != null) dashboard.Feedback(reply.Feedback);
            if (reply.Feedback == History.RequestSent) dashboard.Sent(kind,value);
            if (kind == null) RefreshRelease();
            if (reply.Minimize && window != IntPtr.Zero && window == GetForegroundWindow())
            {
                ShowWindowAsync(window, 6);
                if (DateTime.UtcNow - reminded > TimeSpan.FromSeconds(15))
                {
                    reminded = DateTime.UtcNow;
                    icon.ShowBalloonTip(8000, "App unavailable", "This app is blocked or out of time." +
                        (reply.CanAskApp ? " Open My time to ask a parent." : ""), ToolTipIcon.Info);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or OperationCanceledException or JsonException)
        {
            if (!disposed)
            {
                tracking = false;
                dashboard.SetSharing("off");
                dashboard.Feedback("Waiting for the PC service. Check that your request appears below before retrying.");
                icon.Text = "Family PC · Waiting for connection";
            }
        }
        finally { running = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            shutdown.Cancel();
            timer.Dispose();
            icon.Dispose();
            dashboard.Dispose();
            shutdown.Dispose();
        }
        base.Dispose(disposing);
    }
}
