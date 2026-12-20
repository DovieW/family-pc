using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FamilyCompanion;

// Runs visibly as the enrolled user. The service receives just an executable name.
internal sealed class Companion : ApplicationContext
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint id);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);

    private readonly NotifyIcon icon;
    private readonly string pipe;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    private string status = "Waiting for Family PC.";
    private DateTime reminded;

    [STAThread]
    private static void Main()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value;
        if (sid == null || !Array.Exists(File.ReadAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "accounts.txt")), line => line == sid)) return;
        using var single = new System.Threading.Mutex(true, @"Local\FamilyPCCompanion", out var first);
        if (!first) return;
        Application.EnableVisualStyles();
        using var app = new Companion(sid);
        Application.Run(app);
    }

    private Companion(string sid)
    {
        pipe = "FamilyPC-" + sid;
        icon = new NotifyIcon { Icon = SystemIcons.Information, Text = "Family PC · Activity is measured", Visible = true };
        icon.Click += (_, _) => Explain();
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try { await Poll(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
            {
                status = "Cannot reach Family PC. Ask a parent to check the service.";
                icon.Text = "Family PC · Waiting for connection";
            }
            finally { timer.Start(); }
        };
        timer.Start();
        Explain();
    }

    private void Explain() => icon.ShowBalloonTip(15000, "Family PC", "Your family can see active time and app names on this computer. History is kept permanently. No screen images or typed text are recorded. " + status, ToolTipIcon.Info);

    private async Task Poll()
    {
        var window = GetForegroundWindow();
        var label = "";
        if (window != IntPtr.Zero && GetWindowThreadProcessId(window, out var pid) != 0)
        {
            using var process = Process.GetProcessById((int)pid);
            label = process.ProcessName;
        }
        string response = await Task.Run(() =>
        {
            using var link = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.None,
                TokenImpersonationLevel.Identification);
            link.Connect(1500);
            var request = Encoding.UTF8.GetBytes(label + "\n");
            link.Write(request, 0, request.Length);
            using var reader = new StreamReader(link);
            return reader.ReadLine() ?? throw new IOException();
        });
        var fields = response.Split('|');
        if (fields.Length != 2 || !int.TryParse(fields[1], out int minutes)) throw new IOException();
        status = minutes + " minutes of PC time left today.";
        icon.Text = "Family PC · " + status;
        if (fields[0] == "limit" && window != IntPtr.Zero && window == GetForegroundWindow())
        {
            ShowWindowAsync(window, 6); // SW_MINIMIZE. Leave unsaved work intact.
            if (DateTime.UtcNow - reminded > TimeSpan.FromSeconds(15))
            {
                reminded = DateTime.UtcNow;
                icon.ShowBalloonTip(8000, "App unavailable", "This app is blocked or out of time. Ask a parent to change its limit.", ToolTipIcon.Info);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); icon.Dispose(); }
        base.Dispose(disposing);
    }
}
