using FamilyPC;

namespace FamilyCompanion;

internal sealed partial class ChildPanel : Form
{
    private readonly TimeBanner banner = new();
    private readonly ChildList access = new("My access"), wishes = new("My requests");
    private readonly Label feedback = Ui.Text("",9), hint = Ui.Text("",9), privacy = Ui.Text("",9);
    private readonly Label reminderNote = Ui.Text("",9);
    private readonly Label sharingNote = Ui.Text("Choose a display to share until you stop or lock.",9);
    private readonly TextBox target = new() { Dock=DockStyle.Fill, MaxLength=60, AccessibleName="Site or program name",
        Font=Ui.Face(11), Margin=new Padding(4,8,4,4) };
    private readonly SoftButton accessTab = Tile("My access","check",true), requestsTab = Tile("My requests","message",true);
    private readonly SoftButton ask = new() { Primary=true, Text="Send request", Glyph="send", AutoSize=false, Dock=DockStyle.Fill };
    private readonly SoftButton remind = Tile("Remind a parent","message");
    private readonly string[] kinds = ["time","site","app","install","usb","internet"];
    private readonly SoftButton[] choices = [
        Tile("15 more minutes","time"), Tile("Website","site"), Tile("App","app"),
        Tile("Install","install"), Tile("USB drive","usb"),Tile("Internet for an app","internet") ];
    private readonly Screen[] displays = Screen.AllScreens;
    private readonly ComboBox screenChoice = new() { DropDownStyle=ComboBoxStyle.DropDownList,Width=150,AccessibleName="Display to share" };
    private readonly Button share;
    private readonly Paper screenRow = new() { Padding=new Padding(12,5,12,5), Margin=new Padding(0,12,0,0) };
    private readonly TableLayoutPanel main;
    private readonly bool chrome;
    private readonly Label note = Ui.Text("",9);
    private ChildOptions options = ChildOptions.Defaults;
    private bool ready, showingRequests;
    private int kind;
    private Wish[] awaiting=[];
    private string? pendingId;
    private string shareMode = "off";
    private SharePrompt? sharing;
    internal bool ShareReady => shareMode == "signin" && sharing is { Visible:true, Permit:not null };
    internal bool SafeToRefresh => dayBoard==null && OwnedForms.Length==0 && sharing == null && target.TextLength == 0 && !ContainsFocus;
    public event Action<string,string?>? Send;

    private static SoftButton Tile(string label,string icon,bool tab=false) => new()
        { Text=label, Glyph=icon, Subtle=tab, AutoSize=false, Dock=DockStyle.Fill, Margin=new Padding(3) };

    // Absolute rows are specified in logical pixels. A zero row fills the rest.
    private static TableLayoutPanel Grid(int columns,params int[] heights)
    {
        var grid = new TableLayoutPanel { Dock=DockStyle.Fill, RowCount=heights.Length,
            ColumnCount=columns, Margin=Padding.Empty, Padding=Padding.Empty };
        for(int i=0;i<columns;i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/columns));
        foreach(var h in heights)
            grid.RowStyles.Add(h==0 ? new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.Absolute,h));
        return grid;
    }

    public ChildPanel(bool chromeRequests=false)
    {
        chrome=chromeRequests;
        Ui.Window(this,"Family PC · My time",new Size(942,650));
        MinimumSize=new Size(748,636);
        AutoScroll=true;
        main=Grid(1,148,0,0,0,30);
        main.RowStyles[2].SizeType=SizeType.Absolute;
        main.RowStyles[2].Height=0;
        main.BackColor=Ui.Canvas;
        main.Padding=new Padding(20,18,20,8);
        main.Controls.Add(banner,0,0);
        var content=Grid(2,0);
        content.ColumnStyles[0].Width=59;
        content.ColumnStyles[1].Width=41;
        content.Margin=new Padding(0,14,0,0);
        main.Controls.Add(content,0,1);
        var left=new Paper { Margin=new Padding(0,0,7,0), Padding=new Padding(12,9,12,9) };
        var right=new Paper { Margin=new Padding(7,0,0,0), Padding=new Padding(15,10,15,10) };
        content.Controls.Add(left,0,0);
        content.Controls.Add(right,1,0);

        var lists=Grid(1,46,0,43);
        left.Controls.Add(lists);
        var tabs=Grid(3,0);
        tabs.ColumnStyles[0].Width=33;tabs.ColumnStyles[1].Width=40;tabs.ColumnStyles[2].Width=27;
        tabs.Controls.Add(archiveTab,2,0);
        tabs.Controls.Add(accessTab,0,0);
        tabs.Controls.Add(requestsTab,1,0);
        accessTab.Click+=(_,_)=>ShowRequests(false);
        requestsTab.Click+=(_,_)=>ShowRequests(true);
        lists.Controls.Add(tabs,0,0);
        var body=new Panel { Dock=DockStyle.Fill, Margin=new Padding(0,6,0,0) };
        body.Controls.AddRange([access,wishes]);
        lists.Controls.Add(body,0,1);
        var footer=new Panel { Dock=DockStyle.Fill,Margin=Padding.Empty };
        var reminder=Grid(2,0);
        reminder.ColumnStyles[0].Width=51;
        reminder.ColumnStyles[1].Width=49;
        reminder.Controls.Add(remind,0,0);
        reminder.Controls.Add(reminderNote,1,0);
        reminder.Name="ReminderRow";
        footer.Controls.AddRange([note,reminder]);
        lists.Controls.Add(footer,0,2);
        SetupArchive(footer,body);
        foreach(var label in new[]{note,hint,feedback,privacy,reminderNote})
        {
            label.ForeColor=Ui.Muted;
            label.AutoSize=false;
            label.Margin=new Padding(4,2,4,2);
            label.Dock=DockStyle.Fill;
            label.TextAlign=ContentAlignment.MiddleLeft;
            label.AutoEllipsis=true;
        }
        feedback.ForeColor=Ui.Ink;
        access.DoubleClick+=(_,_)=>UseAccess();
        access.KeyDown+=(_,e)=>{ if (e.KeyCode==Keys.Enter) { e.SuppressKeyPress=true; UseAccess(); } };
        wishes.SelectedIndexChanged+=(_,_)=>UpdateReminder();
        remind.Click+=(_,_)=>{
            if (wishes.SelectedItem is ChildRow row && CanNudge(row)) Send?.Invoke("remind",row.Key);
            else Feedback("Choose a pending request first.");
        };

        var composer=Grid(2,36,39,39,39,39,41,45,0);
        right.Controls.Add(composer);
        void Wide(System.Windows.Forms.Control control,int row)
        {
            composer.Controls.Add(control,0,row);
            composer.SetColumnSpan(control,2);
        }
        Wide(Ui.Text("Ask a parent",14,true),0);
        Wide(choices[0],1);
        Wide(choices[5],4);
        for(int i=0;i<choices.Length;i++)
        {
            int index=i;
            choices[i].Click+=(_,_)=>Choose(index,true);
            if(i is >0 and <5) composer.Controls.Add(choices[i],(i-1)%2,2+(i-1)/2);
        }
        var entry=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
        entry.Controls.AddRange([target,hint]);
        target.Dock=DockStyle.None;
        target.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        target.Bounds=new(4,9,entry.Width-8,28);
        Wide(entry,5);
        Wide(ask,6);
        Wide(feedback,7);
        ask.Click+=(_,_)=>Submit();
        target.TextChanged+=(_,_)=>ShowPending();
        target.KeyDown+=(_,e)=>{ if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Submit();} };

        for(int i=0;i<displays.Length;i++) screenChoice.Items.Add($"Display {i+1}" + (displays[i].Primary ? " · Main" : ""));
        if(displays.Length>0) screenChoice.SelectedIndex=Math.Max(0,Array.FindIndex(displays,s=>s.Primary));
        share=Ui.Button("Share for this sign-in",ToggleSharing);
        var screen=Grid(3,0);
        screen.ColumnStyles[0]=new ColumnStyle(SizeType.Percent,100);
        screen.ColumnStyles[1]=new ColumnStyle(SizeType.AutoSize);
        screen.ColumnStyles[2]=new ColumnStyle(SizeType.AutoSize);
        screenChoice.Anchor=AnchorStyles.Left;
        screenChoice.Margin=new Padding(8,0,8,0);
        sharingNote.AutoSize=false;
        sharingNote.TextAlign=ContentAlignment.MiddleLeft;
        sharingNote.Dock=DockStyle.Fill;
        screen.Controls.Add(sharingNote,0,0);
        screen.Controls.Add(screenChoice,1,0);
        screen.Controls.Add(share,2,0);
        screenRow.Controls.Add(screen);
        screenRow.Visible=false;
        main.Controls.Add(screenRow,0,2);
        FamilyBar();
        main.Controls.Add(privacy,0,4);
        Controls.Add(main);
        ShowRequests(false);
        SetOptions(ChildOptions.Defaults);
        Disposed+=(_,_)=>sharing?.Close();
        FormClosing+=(_,e)=>{ if(e.CloseReason==CloseReason.UserClosing){ e.Cancel=true;Hide(); } };
    }

    private void ShowRequests(bool open)
    {
        Before=null;pages.Clear();
        archive.Visible=archiveTab.Active=older.Parent!.Visible=false;
        showingRequests=open;
        access.Visible=accessTab.Active=note.Visible=!open;
        wishes.Visible=requestsTab.Active=open;
        remind.Parent!.Visible=open;
        UpdateReminder();
    }

    private bool CanNudge(ChildRow row) =>
        ready && options.CanAsk("remind") && Allowed(row.Glyph) && row.Badge=="Pending" &&
        row.NudgeAfter<=DateTimeOffset.UtcNow;

    private void UpdateReminder()
    {
        var row=wishes.SelectedItem as ChildRow;
        remind.Enabled=showingRequests && row!=null && CanNudge(row);
        reminderNote.Text=!options.CanAsk("remind") ? "Reminders are off." :
            row?.Badge!="Pending" ? "Choose a pending request." :
            !Allowed(row.Glyph) ? "This request type is off." :
            row.NudgeAfter is { } next && next>DateTimeOffset.UtcNow
                ? $"Try again in {Math.Max(1,Math.Ceiling((next-DateTimeOffset.UtcNow).TotalMinutes))} min."
                : "Once every 15 minutes.";
    }

    private void UseAccess()
    {
        if(access.SelectedItem is not ChildRow item)return;
        if(item.Key=="reason")
        {
            MessageBox.Show(this,item.Detail,"Why access is limited",MessageBoxButtons.OK,MessageBoxIcon.Information);
            return;
        }
        if(!item.Key.Contains(':'))return;
        int index=Array.IndexOf(kinds,item.Glyph);
        if(index<0 || !choices[index].Enabled) { Feedback("This type of request is off.");return; }
        Choose(index,true);
        target.Text=item.Key.Split(':',2)[1];
        target.SelectAll();
    }

    private void Choose(int index,bool focus=false)
    {
        if (kind!=index) target.Clear();
        kind=index;
        for(int i=0;i<choices.Length;i++) choices[i].Active=i==kind && choices[i].Enabled;
        bool typed=kind is 1 or 2 or 3 or 5 && choices[kind].Enabled;
        target.Visible=typed;
        hint.Visible=!typed;
        ask.Enabled=choices[kind].Enabled;
        target.MaxLength=kind switch { 1=>253,2 or 5=>75,_=>60 };
        target.PlaceholderText=kind switch {1=>"Website, like example.org",2=>"App name, like mspaint",5=>"App name, like chrome",_=>"Program name"};
        hint.Text = !ready ? "Connecting to the PC…" : !ask.Enabled ? "New requests are off." :
            kind==0 ? "Add 15 minutes to today’s time." : "Use a removable drive for 15 minutes.";
        ShowPending();
        if (focus)
        {
            feedback.Text="";
            if (typed) target.Focus();
        }
    }
    private void ShowPending()
    {
        string choice=kinds[kind];
        string? key=target.Text.Trim();
        if(choice is "time" or "usb")key="";
        else if(key.Length>0)
        {
            try
            {
                if(choice=="site")key=Guard.Domain(key);
                if(choice is "app" or "internet")key=Guard.App(key);
            }
            catch(InvalidDataException){key=null;}
        }
        pendingId=ask.Enabled ? awaiting.FirstOrDefault(w=>w.Kind==choice && w.Target==key)?.Id : null;
        ask.Text=pendingId==null?"Send request":"View pending request";
        if(pendingId!=null && choice is "time" or "usb")hint.Text="You already asked. Check for a reply.";
        else if(ask.Enabled && choice is "time" or "usb")
            hint.Text=choice=="time" ? "Add 15 minutes to today’s time." : "Use a removable drive for 15 minutes.";
    }
    private void Submit()
    {
        if (!ready || !Allowed(kinds[kind])) return;
        if (target.Visible && string.IsNullOrWhiteSpace(target.Text)) { Feedback("Enter a domain or program name."); target.Focus(); return; }
        ShowRequests(true);
        if(pendingId!=null)
        {
            for(int i=0;i<wishes.Items.Count;i++)
                if(wishes.Items[i] is ChildRow row && row.Key==pendingId){wishes.SelectedIndex=i;break;}
            Feedback("Your request is waiting for a reply.");
            return;
        }
        Feedback("Sending…");
        SendStandard(kinds[kind],target.Text);
    }
    private void SetOptions(ChildOptions controls)
    {
        options=controls;
        for(int i=0;i<choices.Length;i++) choices[i].Enabled=ready && Allowed(kinds[i]);
        int first=Array.FindIndex(choices,c=>c.Enabled);
        Choose(choices[kind].Enabled ? kind : Math.Max(0,first));
        note.Text=chrome && options.ChromeRequests && options.CanAsk("site")
            ? "Ask here or in Chrome → Extensions → Family PC."
            : first<0 ? "Your family has turned off requests."
            : options.CanAsk("site") && options.CanAsk("app") ? "Double-click a site or app to ask about it."
            : "Choose an available request on the right.";
        privacy.Text=options.Activity
            ? options.WebHistory
                ? options.FullHistory?"Your family can see time, apps, websites, URLs and page titles. History stays on this PC."
                    :"Your family can see time, apps and active websites. History stays on this PC."
                : "Your family can see time and app names. History stays on this PC. Live View never records."
            : "Activity tracking is off. Previous history stays on this PC. Live View never records.";
        UpdateReminder();
    }

    internal void SetSharing(string mode)
    {
        if (mode == shareMode) return;
        sharing?.Close();
        shareMode=mode;
        main.RowStyles[2].Height=mode=="signin" ? Ui.Px(this,70) : 0;
        screenRow.Visible=mode=="signin";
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
        sharingNote.Text="Parents can view this display until you stop or lock.";
    }
    private void Track(SharePrompt form)
    {
        sharing=form;
        form.Disposed += (_,_) => {
            sharing=null;
            if (!IsDisposed)
            {
                screenChoice.Enabled=true;
                share.Text="Share for this sign-in";
                sharingNote.Text="Choose a display to share until you stop or lock.";
            }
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
    internal void Feedback(string message){feedback.Text=message;dayBoard?.Feedback(message);}
    internal void Sent(string? requestKind,string? text)
    {
        if (requestKind==kinds[kind] && text==target.Text) target.Clear();
    }

    private static string TimeOfDay(string value) =>
        TimeOnly.TryParseExact(value,"HH:mm",System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out var time) ? time.ToString("h:mm tt",System.Globalization.CultureInfo.InvariantCulture) : value;

    internal void Display(ChildView view)
    {
        ShowFamily(view.Family);
        var controls=view.Options ?? ChildOptions.Defaults;
        if (!ready || controls!=options)
        {
            ready=true;
            SetOptions(controls);
        }
        bool limited=family?.Time.Limited(options)??(options.Activity && options.DailyLimit);
        int minutes=(int)Math.Ceiling(view.Remaining/60.0);
        string title=family?.Time.ExemptOnly==true?"Offline activities only":view.Reason switch
        {
            "paused"=>"Time is paused",
            "schedule"=>"Outside computer hours",
            "limit"=>"Time’s up for today",
            _=>!limited ? "No daily limit" : minutes>=60 ? $"{minutes/60}h {minutes%60:00}m left" : $"{minutes} min left"
        };
        string hours=options.Hours ? TimeOfDay(view.Start)+" – "+TimeOfDay(view.End) : "No set hours";
        if(options.Hours && !string.IsNullOrEmpty(view.HoursToday))hours=view.HoursToday;
        if(view.Reason=="schedule" && view.NextHours!=null)hours="Next opening · "+view.NextHours;
        string detail=hours+(options.Activity && options.DailyLimit ? $"    ·    {view.Budget} min today" : "")+
            (options.IdleLockMinutes>0 ? $"    ·    Locks after {options.IdleLockMinutes} min away" : "");
        var group=family?.Time.Group;
        if(group!=null)detail="Together    ·    "+(group.Personal?"Each person’s time":"Joint allowance")+"    ·    "+hours;
        banner.Set("Hi, "+view.Name+"!",title,detail,view.Enforce ? "Family rules on" : "Preview only",
            limited && group==null ? Math.Clamp(view.Remaining*100/Math.Max(1,view.Budget*60),0,100) : -1);
        List<ChildRow> rows =
        [
            new("web","site","Websites",!options.Websites ? "Family PC filtering is off" :
                view.WebMode=="approved" ? "Only approved sites" : "All except blocked sites",
                options.Websites ? "Filtered" : "Off"),
            new("storage","usb","USB drives","Removable storage",view.StorageBlocked ? "Blocked" : "Allowed",view.StorageBlocked)
        ];
        var now=DateTimeOffset.UtcNow;
        string Left(DateTimeOffset until)=>Ui.Minutes(Math.Max(0,(int)(until-now).TotalSeconds))+" left";
        foreach(var grant in (view.Grants??[]).Where(g=>g.Until>now).OrderBy(g=>g.Until))
        {
            string permission=grant.Kind switch
            {
                "site"=>grant.Target,"app"=>Ui.AppName(grant.Target),"internet"=>"Internet · "+Ui.AppName(grant.Target),
                "hours"=>"Outside hours","chromeRecovery"=>"Chrome recovery",_=>"Dashboard recovery"
            };
            rows.Add(new(grant.Kind+":"+grant.Target,grant.Kind,permission,"Until "+grant.Until.LocalDateTime.ToString("t"),Left(grant.Until)));
        }
        if(view.StorageUntil>now)rows.Add(new("usb","usb","USB access","Until "+view.StorageUntil.Value.LocalDateTime.ToString("t"),Left(view.StorageUntil.Value)));
        if(options.InternetControl)
        {
            rows.Add(new("network","internet","Internet access","Only approved programs can go online","Limited"));
            foreach(string name in view.InternetApps??[])
                rows.Add(new("internet:"+name,"internet",Ui.AppName(name),"Internet list","Listed"));
        }
        if (options.Activity && options.AppLimits)
            foreach (var (app,limit) in view.Apps)
            {
                bool blocked=view.Restricted.Contains(app) || limit==0;
                int left=Math.Max(0,limit*60-(view.AppSeconds?.GetValueOrDefault(app)??0));
                rows.Add(new("app:"+app,"app",Ui.AppName(app),"App · "+limit+" min daily",blocked||left==0 ? "Unavailable" : Ui.Minutes(left)+" left",blocked||left==0));
            }
        if (options.Websites)
        {
            if(options.Activity && options.WebHistory && options.SiteLimits)
                foreach(var (site,limit) in view.SiteLimits??[])
                {
                    long used=view.SiteSeconds?.Where(x=>Rule.MatchesDomain(x.Key,site)).Sum(x=>(long)x.Value)??0;
                    int left=(int)Math.Max(0,limit*60-used);
                    rows.Add(new("limit:"+site,"site",site,"Website · "+limit+" min daily",Ui.Minutes(left)+" left",left==0));
                }
            rows.AddRange(view.Approved.Select(s=>new ChildRow("site:"+s,"site",s,"Website","Allowed")));
            rows.AddRange(view.Blocked.Select(s=>new ChildRow("site:"+s,"site",s,"Website","Blocked",true)));
        }
        if (options.BlockGuest)rows.Add(new("guest","lock","Guest mode","Chrome guest profiles","Blocked",true));
        if (options.BlockIncognito) rows.Add(new("private","lock","Incognito","Private windows in Chrome","Blocked",true));
        if(family?.Features.Reasons==true && !family.Time.Allowed)
            rows.Insert(0,new("reason","lock","Why access is limited",family.Time.Explanation,"Details",true));
        access.ShowRows(rows);
        ShowArchive(view.Archive);

        var requests=view.Requests.Select(w=>new ChildRow(w.Id,w.Kind,w.Description(),
            !string.IsNullOrEmpty(w.Note)?"Reply · "+w.Note:w.Updated.LocalDateTime.ToString("g")+(w.Reminders>0 ? "  ·  "+w.Reminders+(w.Reminders==1 ? " reminder" : " reminders") : ""),
            w.Status switch {"approved"=>"Approved","pending"=>"Pending","declined"=>"Declined","expired"=>"Expired",_=>"Adult needed"},
            w.Status!="approved",w.Updated.AddMinutes(15))).ToList();
        if (requests.Count==0) requests.Add(new("empty","message","No requests yet","Your replies will appear here.",""));
        wishes.ShowRows(requests);
        awaiting=[..view.Requests.Where(w=>w.Status=="pending")];
        ShowPending();
        int count=awaiting.Length;
        string label=count>0 ? $"My requests ({count})" : "My requests";
        if (requestsTab.Text!=label) requestsTab.Text=label;
        UpdateReminder();
    }
}
