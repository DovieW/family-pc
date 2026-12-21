using FamilyPC;
using System.Diagnostics;
using Controller = FamilyPC.Control;

namespace FamilyCompanion;

internal sealed partial class AdminPanel : Form
{
    private readonly Files files;
    private readonly Device device;
    private readonly Controller parent;
    private readonly ComboBox people = new() { DropDownStyle=ComboBoxStyle.DropDownList, Width=190, AccessibleName="Child" };
    private readonly Label title = Ui.Text("Family PC",20,true);
    private readonly Label state = Ui.Text("Checking Windows…");
    private readonly TimeBanner allowance = new() { MinimumSize=new Size(120,135), Margin=new Padding(0,0,0,10) };
    private readonly Button extra15,extra30;
    private StorageContext? storageContext;
    private ComputerOptions checks=ComputerOptions.Defaults;
    private readonly Label feedback = Ui.Text("");
    private readonly Label webStatus = Ui.Text("",9);
    private readonly Label appStatus = Ui.Text("",9);
    private readonly ListView requests = Ui.List(("Child",115),("Request",300),("Status",120),("Updated",165),("Reminders",95));
    private readonly ListView current = Ui.List(("Account",160),("State",120),("App",175),("Used",100),("Left",100),("Access",115),("Requests",90));
    private readonly ListView sites = Ui.List(("Website",320),("Access",172),("Daily limit",150),("Today",140));
    private readonly ListView apps = Ui.List(("Program",290),("Limit",155),("Active today",150),("Internet list",160));
    private readonly ListView history = Ui.List(("Application",330),("Time",140));
    private readonly ListView programs = Ui.List(("Program",260),("Publisher or file",260),("Version or time",152),("Source",142));
    private readonly TextBox programSearch=new(){Width=220,AccessibleName="Find programs",PlaceholderText="Program or publisher"};
    private readonly Label inventoryStatus=Ui.Text("",9);
    private readonly NumericUpDown siteMinutes=new(){Minimum=1,Maximum=1440,Value=30,Width=76,AccessibleName="Daily website minutes"};
    private readonly ListView health = Ui.List(("Check",215),("Result",600));
    private readonly DateTimePicker day = new() { Format=DateTimePickerFormat.Short, Width=155, AccessibleName="Activity date" };
    private readonly TextBox domain = new() { Width=235, PlaceholderText="example.org", AccessibleName="Domain" };
    private readonly TextBox app = new() { Width=210, PlaceholderText="mspaint.exe", AccessibleName="Executable name" };
    private readonly NumericUpDown minutes = new() { Minimum=0, Maximum=1440, Value=30, Width=80, AccessibleName="Daily app minutes" };
    private readonly Button pause, web, usb, sharing;
    private readonly System.Windows.Forms.Timer refresh = new() { Interval=5000 };
    private readonly Sections tabs = new();
    private int revision;
    private Rule? selected;
    private string Id => device.Children[people.SelectedIndex].Id;

    public AdminPanel(Files store)
    {
        Ui.Window(this,"Family PC · Administrator",new Size(1080,705));
        MinimumSize=new Size(880,630);
        files=store;
        device=files.LoadDevice();
        parent=new Controller(device,files,TimeProvider.System,false);
        people.Items.AddRange(device.Children.Select(c=>c.Name).ToArray());
        people.SelectedIndex=0;
        pause=Ui.Button("Pause",()=>Apply("pause",paused:!selected!.Paused),true);
        web=Ui.Button("Browsing mode",()=>
        {
            string mode = selected!.WebMode=="approved" ? "blocked":"approved";
            if (Confirm(mode=="blocked" ? "Allow the web except for blocked sites?" : "Restrict browsing to approved sites?"))
                Apply("webMode",mode:mode);
        });
        usb=Ui.Button("Storage",()=>
        {
            if(storageContext is {} scope)
                Dialog(()=>new PermissionEditor(people.Text,revision,storage:scope),f=>((PermissionEditor)f).Result);
            else Apply("usb",paused:!selected!.StorageBlocked(DateTimeOffset.UtcNow));
        });
        sharing=Ui.Button("Live View",EditSharing);
        extra15=Ui.Button("+15 min",()=>Apply("bonus",15));
        extra30=Ui.Button("+30 min",()=>Apply("bonus",30));
        var live = Ui.Stack(1,allowance,current, Ui.Row(pause,extra15,extra30,
            Ui.Button("Reset extra time",()=>Apply("resetBonus")),
            Ui.Button("Default hours",EditHours),Ui.Button("Weekly hours & dates",ScheduleDays)),Ui.Row(usb,sharing,
            Ui.Button("Give access",()=>Permission()),Ui.Button("Temporary access",ActivePermissions),Ui.Button("Protection",Protection)),
            Ui.Row(Ui.Button("Family tools",()=>OpenFamily(),true),Ui.Text("Profiles, shared time, messages, reports and parent accounts",9)));
        current.SelectedIndexChanged += (_,_) =>
        {
            if (Ui.Selected(current) is { } id)
                people.SelectedIndex=Array.FindIndex(device.Children,c=>c.Id==id);
        };
        var wishes = Ui.Stack(0,requests,Ui.Row(Ui.Button("Approve",()=>Decide(true),true),
            Ui.Button("Decline",()=>Decide(false)),Ui.Button("Request history",()=>Explore(2))),Ui.Text("Requests from all children. An approved installation still requires an adult to install the program.",9));
        var browsing = Ui.Stack(1,Ui.Row(web,webStatus),sites,Ui.Row(domain,Ui.Button("Approve",()=>Apply("addSite",site:domain.Text),true),
            Ui.Button("Block",()=>Apply("blockSite",site:domain.Text)),Ui.Button("Remove rule",()=>
            {
                if (Ui.Selected(sites) is { } site) Apply(selected!.Sites.Contains(site) ? "removeSite":"unblockSite",site:site);
            })),Ui.Row(siteMinutes,Ui.Text("min"),Ui.Button("Set daily limit",()=>Apply("siteLimit",(int)siteMinutes.Value,site:domain.Text)),
                Ui.Button("Remove limit",()=>Apply("siteLimit",site:domain.Text)),Ui.Button("Allow for a while",()=>Permission("site",domain.Text))));
        sites.SelectedIndexChanged+=(_,_)=>{ if (Ui.Selected(sites) is { } site) {domain.Text=site;siteMinutes.Value=selected?.DomainLimits.GetValueOrDefault(site,30)??30;} };
        var limits = Ui.Stack(0,apps,Ui.Row(app,minutes,Ui.Text("min"),Ui.Button("Limit",()=>Apply("app",(int)minutes.Value,program:app.Text)),
            Ui.Button("Block",()=>Apply("app",0,program:app.Text)),Ui.Button("Allow",()=>Apply("app",program:app.Text))),
            Ui.Row(Ui.Button("Approve internet",()=>Internet(true)),Ui.Button("Remove internet",()=>Internet(false)),
                Ui.Button("Timed internet",()=>Permission("internet",app.Text)),Ui.Button("Timed app access",()=>Permission("app",app.Text))),appStatus);
        apps.SelectedIndexChanged+=(_,_)=>{ if (Ui.Selected(apps) is { } name) app.Text=name; };
        var days = Ui.Stack(1,Ui.Row(day,Ui.Button("Compare dates",()=>Explore(0)),Ui.Button("Visited pages",()=>Explore(1)),
            Ui.Button("All events",()=>Explore(3))),history);
        var inventory = Ui.Stack(1,Ui.Row(programSearch,Ui.Button("Refresh",Inventory),Ui.Button("Edit limits",()=>
            {
                var choice=Ui.Selected(programs);
                if(choice?.StartsWith("app:",StringComparison.Ordinal)!=true){feedback.Text="Select an executable name first.";return;}
                tabs.SelectedIndex=3;app.Text=choice[4..];
            }),Ui.Button("Program changes",()=>Explore(5))),programs, Ui.Row(Ui.Button("Local Windows setup",()=>Dialog(()=>new ProgramReview(files)),true),
                Ui.Button("Windows installed apps",()=>Start("ms-settings:appsfeatures")),
                Ui.Button("Application control",()=>Start("secpol.msc"))),inventoryStatus);
        programSearch.TextChanged+=(_,_)=>Inventory();
        var diagnostics = Ui.Stack(0,health,Ui.Row(Ui.Button("Refresh",RefreshData),
            Ui.Button("Parents & phones",()=>OpenFamily(9)),Ui.Button("Windows services",()=>Start("services.msc")),
            Ui.Button("Event log",()=>Start("eventvwr.msc")),Ui.Button("Health history",()=>Explore(4))),
            Ui.Row(Ui.Button("Export settings",()=>SettingsFile(true)),Ui.Button("Review settings file",()=>SettingsFile(false)),
                Ui.Text("Private JSON for all profiles. No activity or pairing data.",9)));
        tabs.AddPages([Ui.Page("Today",live),Ui.Page("Requests",wishes),Ui.Page("Websites",browsing),
            Ui.Page("App limits",limits),Ui.Page("History",days),Ui.Page("Programs",inventory),Ui.Page("PC health",diagnostics)]);
        people.Anchor=AnchorStyles.Left;
        people.Margin=new Padding(4,11,16,0);
        people.FlatStyle=FlatStyle.Flat;
        var brand=new PictureBox { Size=new Size(34,34), Margin=new Padding(0,7,5,0), Image=Ui.Logo.ToBitmap(), SizeMode=PictureBoxSizeMode.Zoom };
        brand.Disposed+=(_,_)=>brand.Image?.Dispose();
        var heading=new TableLayoutPanel { ColumnCount=3,RowCount=1,Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var branding=Ui.Row(brand,title);
        branding.WrapContents=false;
        heading.Controls.Add(branding,0,0);
        var actions=Ui.Row(Ui.Text("Child",9,true),people,Ui.Button("Child controls",()=>Preferences(false),true),
            Ui.Button("PC options",()=>Preferences(true)));
        actions.WrapContents=false;
        heading.Controls.Add(actions,2,0);
        state.ForeColor=feedback.ForeColor=Ui.Muted;
        state.Margin=new Padding(2,0,2,15);
        var window=Ui.Stack(2,heading,state,tabs,feedback);
        window.Padding=new Padding(22,10,22,6);
        Controls.Add(window);
        people.SelectedIndexChanged+=(_,_)=>{ domain.Clear(); app.Clear(); RefreshData();if(tabs.SelectedIndex==5)Inventory(); };
        tabs.SelectedIndexChanged+=(_,_)=>{ if (tabs.SelectedIndex==5) Inventory(); RefreshData(); };
        day.ValueChanged+=(_,_)=>RefreshData();
        refresh.Tick+=(_,_)=>RefreshData();
        Shown+=(_,_)=>{ RefreshData(); refresh.Start(); };
    }

    private void EditSharing()
    {
        if (selected==null) return;
        refresh.Stop();
        try
        {
            using var form=new SharingOptions(people.Text,selected.ShareMode);
            if (form.ShowDialog(this)==DialogResult.OK && form.SelectedMode!=selected.ShareMode)
                Apply("shareMode",mode:form.SelectedMode);
        }
        finally { refresh.Start(); }
    }

    private void Preferences(bool forComputer)
    {
        if (selected==null) { feedback.Text="Wait for the PC settings."; return; }
        refresh.Stop();
        try
        {
            using var form=new OptionsEditor(people.Text,selected.Controls,checks,forComputer);
            if (form.ShowDialog(this)==DialogResult.OK) Save(form.Read(revision));
        }
        finally { refresh.Start(); }
    }

    private bool Confirm(string message) => MessageBox.Show(this,message,"Family PC · "+people.Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes;
    private void SettingsFile(bool export)
    {
        refresh.Stop();
        try
        {
            using FileDialog picker=export
                ? new SaveFileDialog { FileName=$"family-pc-r{revision}.json", Title="Export to a new private file", OverwritePrompt=false }
                : new OpenFileDialog { Title="Review a Family PC settings file", CheckFileExists=true };
            picker.Filter="Family PC settings (*.json)|*.json";
            picker.DefaultExt="json";
            picker.RestoreDirectory=true;
            picker.AddToRecent=false;
            if (picker.ShowDialog(this)!=DialogResult.OK) return;
            var current=files.LoadPolicy(device);
            if (export)
            {
                Files.Write(picker.FileName,FamilySettings.From(current),overwrite:false);
                feedback.Text=$"Exported revision {current.Revision}. Keep the file private.";
                return;
            }
            var settings=FamilySettings.Read(picker.FileName);
            var proposed=settings.Merge(current,device);
            using var review=new PolicyReview(device,current,proposed);
            if (review.ShowDialog(this)!=DialogResult.OK) return;
            // Apply the exact values reviewed even if the selected file changed.
            parent.Import(settings,current.Revision);
            feedback.Text=device.Enforce ? "Settings saved. Check the next worker report." : "Settings saved in preview.";
        }
        catch (StalePolicyException) { feedback.Text="Rules changed elsewhere. Review the file again."; }
        catch (System.Text.Json.JsonException) { feedback.Text="Incomplete settings file. Compare it with a fresh export."; }
        catch (IOException) { feedback.Text=export ? "Choose a new file in a writable folder." : "Cannot read this settings file."; }
        catch (Exception e) { feedback.Text=e.Message; }
        finally { RefreshData(); refresh.Start(); }
    }
    private void Start(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute=true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { feedback.Text=e.Message; }
    }
    private void OpenFamily(int index=0)
    {
        try
        {
            using var desk=new FamilyDesk(files,Id);
            if(index!=0)desk.ShowPage(index);
            desk.ShowDialog(this);
            RefreshData();
        }
        catch(Exception e){feedback.Text=e.Message;}
    }
    private void Decide(bool allow)
    {
        if (Ui.Selected(requests) is not { } id) { feedback.Text="Select a pending request."; return; }
        var pieces = id.Split(':',2);
        var who = Array.FindIndex(device.Children,c=>c.Id==pieces[0]);
        if (who < 0 || pieces.Length!=2) return;
        people.SelectedIndex=who;
        var wish = files.History.Requests(Id,selected?.Answers,DateTimeOffset.UtcNow,device.Zone()).FirstOrDefault(w=>w.Id==pieces[1] && w.Status=="pending");
        if (wish == null) { feedback.Text="Already answered."; return; }
        Dialog(()=>new PermissionEditor(people.Text,revision,wish.ForDisplay(files.LoadPolicy(device).Plan.For(Id),device),allow),f=>((PermissionEditor)f).Result);
    }

    private void Apply(string action, int? amount=null, bool? paused=null,string? site=null,string? program=null,
        string? mode=null,string? request=null, Plan? school=null, Plan? weekend=null)
        => Save(new(revision,action,paused,amount,school,weekend,site,program,mode,request));

    private void Save(Change change)
    {
        try
        {
            parent.Apply(Id,change);
            feedback.Text=device.Enforce ? "Saved. Check the Windows report for application." : "Saved in preview.";
        }
        catch (StalePolicyException) { feedback.Text="Rules changed elsewhere. Review and retry."; }
        catch (Exception e) { feedback.Text=e.Message; }
        RefreshData();
    }

    private void EditHours()
    {
        if (selected==null) return;
        using var form = new Form();
        Ui.Window(form,"Schedule · "+people.Text,new Size(700,460));
        (FlowLayoutPanel,Func<Plan>) Editor(string name,Plan p)
        {
            var budget = new NumericUpDown { Minimum=0,Maximum=1440,Value=p.Minutes,Width=90,AccessibleName=name+" minutes" };
            DateTimePicker Clock(string value) => new() { Format=DateTimePickerFormat.Custom,CustomFormat="HH:mm",ShowUpDown=true,
                Width=100,Value=DateTime.Today.Add(TimeSpan.Parse(value)) };
            var from=Clock(p.Start); var until=Clock(p.End);
            return (Ui.Row(Ui.Text(name),budget,Ui.Text("minutes, from"),from,Ui.Text("to"),until),
                ()=>new((int)budget.Value,from.Value.ToString("HH:mm"),until.Value.ToString("HH:mm")));
        }
        var (a,school)=Editor("Weekdays",selected.School);
        var (b,weekend)=Editor("Weekends",selected.Weekend);
        form.Controls.Add(Ui.Stack(3,Ui.Text("Computer hours",18,true),a,b,new Panel(),Ui.Row(
            Ui.Button("Cancel",form.Close),Ui.Button("Save schedule",()=>form.DialogResult=DialogResult.OK,true))));
        refresh.Stop();
        try { if (form.ShowDialog(this)==DialogResult.OK) Apply("schedule",school:school(),weekend:weekend()); }
        finally { refresh.Start(); }
    }

    private void RefreshData()
    {
        try
        {
            var policy = files.LoadPolicy(device);
            var usage = files.LoadUsage();
            var now = DateTimeOffset.UtcNow;
            var local = device.LocalTime(now);
            var today = DateOnly.FromDateTime(local);
            var fresh = (now-usage.Updated).TotalSeconds is >= -5 and <= 35;
            selected=policy.Rules[Id]; revision=policy.Revision; checks=policy.Checks;
            var active = usage.Now.GetValueOrDefault(Id);
            string sync = !fresh ? "No recent worker report" : usage.Revision==revision ? "Worker current" : "Waiting for worker";
            state.Text = (device.Enforce ? "Enforcement enabled" : "Preview only") + "   ·   " + sync;
            int warnings = fresh ? usage.Health?.Values.Count(v=>v.StartsWith("Check ·",StringComparison.Ordinal)) ?? 0 : 0;
            var problems=new List<(string Child,string Control,string Detail)>();
            if(fresh && usage.Revision==revision)
                foreach(var child in device.Children)
                    foreach(var item in usage.Now.GetValueOrDefault(child.Id)?.Issues()??[])
                        problems.Add((child.Name,item.Key,item.Value));
            warnings+=problems.Count;
            tabs.Pages[6].Text = warnings>0 ? $"PC health ({warnings})" : "PC health";
            if (warnings>0) state.Text += $"   ·   {warnings} health {(warnings==1 ? "alert" : "alerts")}";
            pause.Text=selected.Paused ? "Resume":"Pause";
            web.Text = selected.WebMode=="approved" ? "Approved sites only · change":"Allow except blocked · change";
            sharing.Text = "Live View · " + (selected.ShareMode switch { "ask"=>"Ask each time", "off"=>"Off", _=>"Per sign-in" });
            var inbox = device.Children.SelectMany(c => files.History.Requests(c.Id,policy.Rules[c.Id].Answers,now,device.Zone())
                .Select(w => (Child:c,Wish:w.ForDisplay(policy.Plan.For(c.Id),device)))).OrderByDescending(x=>x.Wish.Status=="pending").ThenByDescending(x=>x.Wish.Updated).ToList();
            int total = inbox.Count(x=>x.Wish.Status=="pending");
            tabs.Pages[1].Text=$"Requests ({total})";
            Ui.Rows(requests,inbox.Select(x=>(x.Child.Id+":"+x.Wish.Id,new[]{x.Child.Name,x.Wish.Description(),char.ToUpperInvariant(x.Wish.Status[0])+x.Wish.Status[1..]+(x.Wish.Actor==null?"":" · "+x.Wish.Actor),
                device.LocalTime(x.Wish.Updated).ToString("g"),x.Wish.Reminders.ToString()})));
            var ledger=files.History.Ledger(today,usage);
            var activeRules=device.Children.ToDictionary(c=>c.Id,c=>BudgetEngine.Evaluate(policy,c.Id,now,device.Zone(),ledger,
                k=>files.History.Totals(k,today,ledger),fresh?usage.Now.GetValueOrDefault(c.Id)?.App:null,
                fresh?usage.Now.GetValueOrDefault(c.Id)?.Coverage?.Domain:null));
            var evaluation=activeRules[Id];
            evaluation=evaluation.Offline(active?.App,fresh && usage.Revision==policy.Revision &&
                active?.Coverage?.Launch==FamilyPC.Protection.OfflineOnly);
            storageContext=evaluation.Current.Profile?.BlockStorage!=null || evaluation.View.Session!=null ||
                !selected.BlockStorage && selected.AllowStorageUntil>now?
                new(evaluation.View.Profile,evaluation.Current.Profile?.BlockStorage,selected.BlockStorage,
                    evaluation.View.Session!=null,selected.AllowStorageUntil>now):null;
            usb.Text=storageContext!=null
                ?(evaluation.Effective.StorageBlocked(now)?"USB blocked · edit":"USB allowed · edit")
                :(selected.StorageBlocked(now)?"Allow removable storage":"Block removable storage");
            var time=evaluation.Decision;
            var options=selected.Controls;
            webStatus.Text=options.Websites ? "Chrome and Edge  ·  " +
                (options.BlockIncognito ? "Chrome Incognito blocked" : "Incognito restriction off")
                : "Filtering is off. Saved sites stay here until you turn it on.";
            appStatus.Text=options.Activity && options.AppLimits
                ? "Foreground limits minimize windows. Use Windows application control for launch restrictions."
                : "App limits are off. Saved limits stay here until you turn them on.";
            bool limited=options.Activity && options.DailyLimit;
            extra15.Enabled=extra30.Enabled=limited;
            var activeApp=fresh && options.Activity && !string.IsNullOrEmpty(active?.App) ? "  ·  "+Ui.AppName(active.App) : "";
            var summary=options.Activity ? Ui.Minutes(usage.Seconds(Id,today))+" used today" : "Recording is off";
            var hours=options.Hours ? evaluation.Current.Rule.Day(today).Describe() : "Schedule off";
            var left=limited ? Ui.Minutes(time.Remaining)+" left" : "No daily limit";
            if(evaluation.View.Session!=null || evaluation.View.Pool?.Mode=="cap")left=Ui.Minutes(time.Remaining)+" left";
            if(evaluation.View.ExemptOnly)left="Offline activities only";
            if(evaluation.Current.Plan.Features.Profiles)summary=evaluation.View.Profile+"   ·   "+summary;
            if(evaluation.View.Next is {} arrival)state.Text+="   ·   Next is "+arrival.Name+" at "+device.LocalTime(arrival.At).ToString("t");
            var group=policy.Live?.Joint;
            var session=group!=null && group.Members.Contains(Id)?activeRules[group.Host].View.Group:null;
            if(session!=null)
            {
                left=Ui.Minutes(session.Remaining)+" together";
                summary=session.Personal?"Personal time for each child":"Joint allowance";
            }
            allowance.Set(people.Text + activeApp,left,summary+"   ·   "+hours,Reason(time.Reason),
                limited && session==null ? Math.Clamp(100*time.Remaining/Math.Max(1,time.Budget*60),0,100) : -1);
            static string Reason(string code)=>code switch
            {
                "available"=>"Available", "paused"=>"Paused","limit"=>"Limit reached", "schedule"=>"Outside hours",_=>"Waiting"
            };
            if (total>0) state.Text += $"   ·   {total} pending across the family";
            if (tabs.SelectedIndex==0)
                Ui.Rows(current,device.Children.Select(c=>
                {
                    int used=usage.Seconds(c.Id,today);
                    var decision=activeRules[c.Id].Decision;
                    var live=fresh?usage.Now.GetValueOrDefault(c.Id):null;
                    var settings=policy.Rules[c.Id].Controls;
                    string status=live?.State switch { "active"=>"Active","idle"=>"Idle","away"=>"Away","locked"=>"Locked",_=>"Unknown" };
                    return (c.Id,new[]{c.Name,status,settings.Activity && live?.App is string label?Ui.AppName(label):"—",
                        settings.Activity ? Ui.Minutes(used) : "Off",activeRules[c.Id].View.Limited(settings) ? Ui.Minutes(decision.Remaining):"Off",Reason(decision.Reason),
                        inbox.Count(x=>x.Child.Id==c.Id && x.Wish.Status=="pending").ToString()});
                }));
            if (tabs.SelectedIndex==2)
            {
                var measured=files.History.WebsiteSeconds(Id,today);
                Ui.Rows(sites,selected.Sites.Union(selected.BlockedSites??[]).Union(selected.DomainLimits.Keys).Union(measured.Keys)
                    .Order().Select(s=>(s,new[]{s,selected.Sites.Contains(s)?"Approved":selected.BlockedSites?.Contains(s)==true?"Blocked":"Default",
                        selected.DomainLimits.TryGetValue(s,out var cap)?cap+" min":"—",
                        Ui.Minutes(measured.Where(p=>Rule.MatchesDomain(p.Key,s)).Sum(p=>p.Value))})));
            }
            if (tabs.SelectedIndex==3)
            {
                var activity=files.History.Day(Id,today).Apps.ToDictionary(a=>a.App,a=>a.Seconds);
                var limits=selected.Apps??[];
                Ui.Rows(apps,limits.Keys.Union(activity.Keys).Union(selected.Network).Where(a=>a!="").Order().Select(a=>
                    (a,new[]{a,limits.TryGetValue(a,out int n)?n==0?"Blocked":n+" min":"Allowed",Ui.Minutes(activity.GetValueOrDefault(a)),selected.Network.Contains(a)?"Listed":"—"})));
            }
            if (tabs.SelectedIndex==4)
                Ui.Rows(history,files.History.Day(Id,DateOnly.FromDateTime(day.Value)).Apps.Select(a=>
                    (a.App,new[]{Ui.AppName(a.App),Ui.Minutes(a.Seconds)})));
            if (tabs.SelectedIndex==6)
            {
                var checks = new List<(string,string[])>();
                void Add(string name,string text) => checks.Add((name,[name,text]));
                if (fresh && usage.Health!=null)
                    foreach(var item in usage.Health.Where(p=>p.Value.StartsWith("Check ·",StringComparison.Ordinal)))
                        Add(item.Key,item.Value);
                foreach(var problem in problems)
                    Add(problem.Child+" · "+problem.Control,"Check · "+problem.Detail);
                Add("Dashboard","https://"+device.Host+":8443");
                Add("Worker",sync);
                Add("Browser rules",fresh ? active?.Web ?? "Unknown":"Stale");
                Add("Storage policy",fresh ? active?.Storage ?? "Unknown":"Stale");
                Add("App companion",!options.Activity ? "Activity tracking off" :
                    fresh && active?.Companion==true ? "Reporting":"No current connection");
                if(fresh && usage.Revision==revision && active?.Coverage is {} coverage)
                {
                    Add("Launch controls",coverage.Launch.State+" · "+coverage.Launch.Detail);
                    Add("Internet controls",coverage.Internet.State+" · "+coverage.Internet.Detail);
                    Add("Chrome activity",coverage.Chrome.State+" · "+coverage.Chrome.Detail);
                }
                Add("Last issue",active?.Warning??"None reported");
                Add("Database",files.PathOf("reports/family.db"));
                Add("Activity retention","Permanent on this PC");
                if (!fresh) Add("System checks","Waiting for a current worker report");
                else if (usage.Health!=null)
                    foreach(var item in usage.Health.Where(p=>!p.Value.StartsWith("Check ·",StringComparison.Ordinal)))
                        Add(item.Key,item.Value);
                Ui.Rows(health,checks);
            }
        }
        catch (Exception e) { state.Text="Cannot update status. "+e.Message; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) refresh.Dispose();
        base.Dispose(disposing);
    }
}
