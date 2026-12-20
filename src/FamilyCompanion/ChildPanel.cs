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
    public event Action<string,string?>? Send;

    public ChildPanel()
    {
        Ui.Window(this,"Family PC · My time",new Size(810,580));
        kind.Items.AddRange(["15 more minutes","Open a website","Use an app","Install a program","Use a USB drive"]);
        kind.SelectedIndexChanged += (_,_) =>
        {
            target.Visible = kind.SelectedIndex is 1 or 2 or 3;
            target.Clear();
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
        tabs.TabPages.Add(Ui.Page("My access",Ui.Stack(0,access,Ui.Text("Double-click a listed app or website to ask about it."))));
        tabs.TabPages.Add(Ui.Page("My requests",Ui.Stack(0,wishes,Ui.Row(remind,Ui.Text("One reminder every 15 minutes.")))));
        access.DoubleClick += (_,_) =>
        {
            var entry = Ui.Selected(access);
            if (entry == null || !entry.Contains(':')) return;
            var parts = entry.Split(':',2);
            kind.SelectedIndex = parts[0] switch { "app"=>2, "site"=>1, _=>0 };
            target.Text = parts[1];
        };
        Controls.Add(Ui.Stack(4,title,hours,bar,Ui.Row(kind,target,ask),tabs,status,
            Ui.Text("Your family can see app names and active time. History stays on this PC permanently.",9)));
        FormClosing += (_,e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel=true;
            Hide();
        };
    }

    internal void Feedback(string message) => status.Text=message;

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
