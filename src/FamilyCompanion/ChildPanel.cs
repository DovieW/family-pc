using FamilyPC;

namespace FamilyCompanion;

internal sealed class ChildPanel : Form
{
    private readonly Label title = Ui.Text("Your computer time",20,true);
    private readonly ProgressBar bar = new() { Dock=DockStyle.Fill, Height=10,Maximum=100, AccessibleName="Daily time remaining" };
    private readonly Label hours = Ui.Text("Connecting to Family PC…");
    private readonly Label status = Ui.Text("");
    private readonly ListView access = Ui.List(("Access",170),("What you can use",475));
    private readonly ListView wishes = Ui.List(("Request",310),("Status",125),("Last update",165),("Nudges",72));
    private readonly ComboBox kind = new() { DropDownStyle=ComboBoxStyle.DropDownList, Width=170, AccessibleName="Request type" };
    private readonly TextBox target = new() { Width=220, MaxLength=60, AccessibleName="Site or program name" };
    private readonly TabControl tabs = new() { Dock=DockStyle.Fill };
    private readonly string[] kinds = ["time","site","app","install","usb"];
    private readonly Screen[] displays = Screen.AllScreens;
    private readonly ComboBox screenChoice = new() { DropDownStyle=ComboBoxStyle.DropDownList,Width=170,AccessibleName="Display to share" };
    private readonly Button share;
    private readonly FlowLayoutPanel screenRow;
    private string shareMode = "off";
    private SharePrompt? sharing;
    internal bool ShareReady => shareMode == "signin" && sharing is { Visible:true, Permit:not null };
    internal bool SafeToRefresh => sharing == null && target.TextLength == 0 && !ContainsFocus;
    public event Action<string,string?>? Send;

    public ChildPanel(bool chromeRequests = false)
    {
        Ui.Window(this,"Family PC · My time",new Size(810,580));
        kind.Items.AddRange(["15 more minutes","Open a website","Use an app","Install a program","Use a USB drive"]);
        kind.SelectedIndexChanged += (_,_) =>
        {
            target.Visible = kind.SelectedIndex is 1 or 2 or 3;
            target.Clear();
            target.MaxLength = kind.SelectedIndex switch { 1=>253, 2=>75, _=>60 };
            target.PlaceholderText = kind.SelectedIndex switch { 1 => "example.org", 2 => "App name, like mspaint", _ => "Program name" };
        };
        kind.SelectedIndex=0;
        var ask = Ui.Button("Ask a parent",() =>
        {
            if (target.Visible && string.IsNullOrWhiteSpace(target.Text)) { Feedback("Enter a domain or program name."); return; }
            Send?.Invoke(kinds[kind.SelectedIndex],target.Text);
            tabs.SelectedIndex=1;
        },true);
        var remind = Ui.Button("Remind a parent",() =>
        {
            var id = Ui.Selected(wishes);
            if (id == null) Feedback("Choose a pending request first.");
            else Send?.Invoke("remind",id);
        });
        var tip = chromeRequests
            ? "Double-click an item here or ask from Chrome → Extensions → Family PC."
            : "Double-click a listed app or website to ask about it.";
        tabs.TabPages.Add(Ui.Page("My access",Ui.Stack(0,access,Ui.Text(tip))));
        tabs.TabPages.Add(Ui.Page("My requests",Ui.Stack(0,wishes,Ui.Row(remind,Ui.Text("One reminder every 15 minutes.")))));
        access.DoubleClick += (_,_) =>
        {
            var entry = Ui.Selected(access);
            if (entry == null || !entry.Contains(':')) return;
            var parts = entry.Split(':',2);
            kind.SelectedIndex = parts[0] switch { "app"=>2, "site"=>1, _=>0 };
            target.Text = parts[1];
        };
        for (int i=0;i<displays.Length;i++) screenChoice.Items.Add($"Display {i+1}" + (displays[i].Primary ? " · Main" : ""));
        if (displays.Length > 0) screenChoice.SelectedIndex = Math.Max(0,Array.FindIndex(displays,s=>s.Primary));
        share=Ui.Button("Share for this sign-in",ToggleSharing);
        screenRow=Ui.Row(screenChoice,share,Ui.Text("Parents can see this screen until you stop or lock.",9));
        screenRow.Visible=false;
        Controls.Add(Ui.Stack(4,title,hours,bar,Ui.Row(kind,target,ask),tabs,status,screenRow,
            Ui.Text("Your family sees app names and time. History stays on this PC. Live View never records.",9)));
        Disposed += (_,_) => sharing?.Close();
        FormClosing += (_,e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel=true;
            Hide();
        };
    }

    internal void SetSharing(string mode)
    {
        if (mode == shareMode) return;
        sharing?.Close();
        shareMode = mode;
        screenRow.Visible = mode == "signin";
    }
    private void ToggleSharing()
    {
        if (sharing != null) { sharing.Close(); return; }
        if (shareMode != "signin" || screenChoice.SelectedIndex < 0) return;
        var bar = new SharePrompt(null);
        Track(bar);
        bar.AllowUntilLock(displays[screenChoice.SelectedIndex]);
        if (!ShareReady)
        {
            bar.Dispose();
            Feedback("Cannot verify the display. Try signing in again.");
            return;
        }
        screenChoice.Enabled = false;
        share.Text = "Stop sharing";
    }
    private void Track(SharePrompt form)
    {
        sharing=form;
        form.Disposed += (_,_) => {
            sharing=null;
            if (!IsDisposed) { screenChoice.Enabled=true; share.Text="Share for this sign-in"; }
        };
    }
    internal SharePrompt? BeginVisit(CancellationTokenSource visit)
    {
        if (shareMode == "signin") return ShareReady && sharing!.Watch(visit) ? sharing : null;
        if (shareMode != "ask" || sharing != null) return null;
        var prompt = new SharePrompt(visit);
        Track(prompt);
        prompt.Show();
        return prompt;
    }
    internal void Feedback(string message) => status.Text=message;
    internal void Sent(string? requestKind,string? text)
    {
        // A request may be submitted just before an update. Discard only the
        // acknowledged text, preserving any new draft entered in the meantime.
        if (requestKind==kinds[kind.SelectedIndex] && text==target.Text) target.Clear();
    }

    internal void Display(ChildView view)
    {
        title.Text = $"{view.Name}   ·   {(int)Math.Ceiling(view.Remaining/60.0)} minutes left";
        bar.Value = Math.Clamp(view.Remaining*100/Math.Max(1,view.Budget*60),0,100);
        hours.Text = $"{view.Start} to {view.End}   ·   {view.Reason}   ·   " +
            (view.Enforce ? "Family rules enabled" : "Preview only");
        List<(string,string[])> rows =
        [
            ("web",["Websites",view.WebMode=="approved" ? "Only approved websites" : "All except blocked sites"]),
            ("storage",["Removable drives",view.StorageBlocked ? "Blocked by family rules" : "Allowed by family rules"])
        ];
        rows.AddRange(view.Approved.Select(site=>("site:"+site,new[]{"Approved",site})));
        rows.AddRange(view.Blocked.Select(site=>("site:"+site,new[]{"Blocked",site})));
        rows.AddRange(view.Apps.Select(kv=>("app:"+kv.Key,new[]{"App",kv.Key+"   ·   "+
            (view.Restricted.Contains(kv.Key) || kv.Value == 0 ? "Unavailable" : kv.Value+" min daily")})));
        Ui.Rows(access,rows);
        Ui.Rows(wishes,view.Requests.Select(w=>(w.Id,new[]{w.Description(),w.Status,w.Updated.LocalDateTime.ToString("g"),w.Reminders.ToString()})));
        tabs.TabPages[1].Text = $"My requests ({view.Requests.Count(w => w.Status=="pending")} pending)";
    }
}
