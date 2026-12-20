using FamilyPC;
using System.Runtime.InteropServices;

namespace FamilyCompanion;

// This explicit, local choice is the only path that can issue a SharePermit.
internal sealed class SharePrompt : Form
{
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr window, int scope);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr window);
    private CancellationTokenSource? viewer;
    private readonly bool standing;
    private readonly Label indicator = Ui.Text("A parent is viewing this screen",11,true);
    private bool registered;
    private readonly Screen[] monitors = Screen.AllScreens;
    private readonly ComboBox choices = new() { DropDownStyle=ComboBoxStyle.DropDownList, Width=360, AccessibleName="Display to share" };
    private readonly Button stop;
    private readonly FlowLayoutPanel prompt, banner;
    private readonly System.Windows.Forms.Timer timer = new() { Interval=500 };
    private readonly long opened = Environment.TickCount64;

    internal sealed record SharePermit(string Name, Rectangle Bounds, IntPtr Window);
    internal SharePermit? Permit { get; private set; }

    internal SharePrompt(CancellationTokenSource? session)
    {
        viewer = session;
        standing = session == null;
        Text = "Family PC · Live View";
        BackColor = Ui.Canvas;
        Font = new Font("Segoe UI",10);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        MinimizeBox = MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(10);
        for (int i=0; i<monitors.Length; i++)
        {
            var s = monitors[i];
            choices.Items.Add($"Display {i+1}   ·   {s.Bounds.Width} × {s.Bounds.Height}" + (s.Primary ? "   ·   Main" : ""));
        }
        if (monitors.Length > 0) choices.SelectedIndex = Math.Max(0, Array.FindIndex(monitors,s => s.Primary));
        var decline = Ui.Button("No thanks",Close);
        var allow = Ui.Button("Share this display",Grant,true);
        prompt = new FlowLayoutPanel { AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink,
            FlowDirection=FlowDirection.TopDown,WrapContents=false };
        prompt.Controls.AddRange([
            Ui.Text("Share your screen with a parent?",15,true),
            Ui.Text("They’ll see everything on the display you choose."),
            Ui.Text("Close anything private first. There’s no sound or recording."),
            Ui.Text("You can stop at any time. Sharing ends after 10 minutes."),
            choices, Ui.Row(decline,allow)
        ]);
        stop = Ui.Button("Stop sharing",Close,true);
        banner = Ui.Row(indicator,stop);
        banner.Dock = DockStyle.None;
        banner.WrapContents = false;
        banner.Visible = false;
        Controls.AddRange([prompt,banner]);
        CancelButton = decline;
        Shown += (_,_) => { if (!standing) decline.Focus(); };
        FormClosed += (_,_) => Revoke();
        timer.Tick += (_,_) => {
            var age = (Environment.TickCount64-opened)/1000;
            if ((!standing && (viewer?.IsCancellationRequested != false ||
                age >= (Permit == null ? Sharing.InviteSeconds : Sharing.MaximumSeconds))) ||
                !Visible || WindowState != FormWindowState.Normal) Close();
        };
        timer.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        registered = WTSRegisterSessionNotification(Handle,0);
    }
    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (registered) WTSUnRegisterSessionNotification(Handle);
        registered = false;
        base.OnHandleDestroyed(e);
    }
    protected override void WndProc(ref Message m)
    {
        // Revoke even if Windows locked and unlocked between two frames.
        if (m.Msg == 0x02B1 || m.Msg == 0x007E) // WM_WTSSESSION_CHANGE or WM_DISPLAYCHANGE
        {
            Revoke();
            if (IsHandleCreated) BeginInvoke(Close);
        }
        base.WndProc(ref m);
    }

    internal void AllowUntilLock(Screen selected)
    {
        if (!standing || Permit != null) return;
        choices.SelectedIndex = Array.FindIndex(monitors,s => s.DeviceName==selected.DeviceName && s.Bounds==selected.Bounds);
        if (choices.SelectedIndex < 0) return;
        StartPosition = FormStartPosition.Manual;
        _ = Handle;
        if (!registered) return;
        Grant();
        SetIndicator(false);
        Show();
    }

    private void SetIndicator(bool watching)
    {
        indicator.Text = watching ? "A parent is viewing this screen" : "Parents can view until you lock";
        Text = watching ? "Family PC · Live View active" : "Family PC · Sharing available";
        BackColor = watching ? Color.FromArgb(255,207,117) : Ui.Mint;
        Refresh();
    }

    internal bool Watch(CancellationTokenSource connection)
    {
        if (!standing || viewer != null || Permit == null || !Visible || !registered) return false;
        viewer = connection;
        SetIndicator(true);
        return true;
    }
    internal void Finish(CancellationTokenSource connection)
    {
        if (IsDisposed || viewer != connection) return;
        viewer = null;
        if (standing) SetIndicator(false); else Close();
    }

    private void Grant()
    {
        if (!registered || Permit != null || choices.SelectedIndex < 0 || viewer?.IsCancellationRequested == true ||
            Environment.TickCount64-opened >= Sharing.InviteSeconds*1000) { Close(); return; }
        var target = monitors[choices.SelectedIndex];
        prompt.Visible = false;
        Padding = new Padding(2);
        banner.Visible = true;
        BackColor = Color.FromArgb(255,222,143);
        Text = "Family PC · Sharing this display";
        CancelButton = stop;
        PerformLayout();
        Location = new Point(target.WorkingArea.Left + Math.Max(0,(target.WorkingArea.Width-Width)/2),target.WorkingArea.Top+6);
        stop.Focus();
        Permit = new(target.DeviceName,target.Bounds,Handle);
    }

    private void Revoke()
    {
        Permit = null;
        if (viewer?.IsCancellationRequested == false) viewer.Cancel();
        viewer = null;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { Revoke(); timer.Dispose(); }
        base.Dispose(disposing);
    }
}
