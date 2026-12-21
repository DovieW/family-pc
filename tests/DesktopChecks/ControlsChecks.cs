using FamilyCompanion;
using FamilyPC;
using WindowControl = System.Windows.Forms.Control;

internal static class ControlsChecks
{
    static IEnumerable<T> Find<T>(WindowControl root) where T:WindowControl
    {
        foreach (WindowControl child in root.Controls)
        {
            if (child is T match) yield return match;
            foreach (var inner in Find<T>(child)) yield return inner;
        }
    }

    private static void Check(bool ok,string label)
    {
        if (!ok) throw new Exception("Controls: " + label);
    }

    public static void Run(ChildView view,Files files)
    {
        var device=files.LoadDevice();
        var policy=files.LoadPolicy(device);
        using (var review=new PolicyReview(device,policy,policy))
        {
            review.Show();
            Application.DoEvents();
            Check(!Find<Button>(review).Single(b=>b.Text=="Apply changes").Enabled,"unchanged settings cannot be applied");
            review.Close();
        }
        using (var review=new PolicyReview(device,policy,policy with {Computer=new(HardwareStatus:true)}))
        {
            review.Show();
            Application.DoEvents();
            Check(Find<Button>(review).Single(b=>b.Text=="Apply changes").Enabled &&
                Find<ListView>(review).Single().Items.Count==1 && review.DialogResult==DialogResult.None,
                "settings review shows changed rows without applying anything");
            review.Close();
        }
        using (var sharing=new SharingOptions("Demo","signin"))
        {
            sharing.Show();
            Application.DoEvents();
            var choices=Find<RadioButton>(sharing).ToDictionary(r=>r.Text);
            Check(choices.Count==3 && choices["Once per sign-in"].Checked,"sharing loads current preference");
            choices["Off"].Checked=true;
            Check(sharing.SelectedMode=="off" && choices.Values.Count(r=>r.Checked)==1,"direct sharing off choice");
            choices["Ask every time"].Checked=true;
            Check(sharing.SelectedMode=="ask","choose per-visit permission");
            sharing.Close();
        }
        using (var editor=new OptionsEditor("Demo",new ChildOptions(IdleLockMinutes:12),new(),false))
        {
            editor.Show();
            Application.DoEvents();
            var boxes=Find<CheckBox>(editor).ToDictionary(b=>b.Text);
            Check(boxes.Keys.ToHashSet().SetEquals(OptionsCatalog.Child.SelectMany(g=>g.Items).Select(i=>i.Title).Append("Idle lock")),"all child controls are available");
            var minutes=Find<NumericUpDown>(editor).Single(n=>n.AccessibleName=="Minutes away");
            Check(minutes.Value==12 && minutes.Enabled,"loaded idle minutes");
            boxes["Record activity"].Checked=false;
            boxes["Filter websites"].Checked=false;
            Check(!boxes["Daily allowance"].Enabled && !boxes["Time warning"].Enabled &&
                !boxes["App limits"].Enabled && !boxes["Extra time"].Enabled && !boxes["Website access"].Enabled &&
                !boxes["App access"].Enabled && boxes["Install a program"].Enabled,"time, app and site dependencies");
            boxes["Allow requests"].Checked=false;
            Check(!boxes["Chrome popup"].Enabled && !boxes["Use a USB drive"].Enabled,"request dependencies");
            boxes["Idle lock"].Checked=false;
            Check(!minutes.Enabled && editor.Read(7)==new Change(7,"options",Options:new ChildOptions(
                Activity:false,Websites:false,Requests:false,SavedIdleMinutes:12)),"disable without erasing other settings");
            editor.Size=editor.MinimumSize;
            Application.DoEvents();
            var save=Find<Button>(editor).Single(b=>b.Text=="Save controls");
            Check(save.Visible && editor.ClientRectangle.Contains(editor.PointToClient(save.PointToScreen(Point.Empty))),
                "Save works in a small window");
            Check(Find<TableLayoutPanel>(editor).Any(t=>t.AutoScroll && t.VerticalScroll.Visible),
                "small windows can scroll to the last switch");
            foreach(string key in new[]{"Allow requests","Filter websites","Record activity","Idle lock"}) boxes[key].Checked=true;
            minutes.Value=240;
            boxes["Approved internet apps"].Checked=true;
            boxes["Website history"].Checked=true;
            Find<ComboBox>(editor).Single().SelectedIndex=1;
            Find<NumericUpDown>(editor).Single(n=>n.AccessibleName=="Warning minutes").Value=8;
            Find<NumericUpDown>(editor).Single(n=>n.AccessibleName=="Inactivity minutes").Value=6;
            Check(boxes.Values.All(b=>b.Enabled) && editor.Read(8).Options==new ChildOptions(IdleLockMinutes:240,
                SavedIdleMinutes:240,Accounting:"input",WarningMinutes:8,InactiveMinutes:6,InternetControl:true,WebHistory:true),
                "re-enable and keep saved choices");
            editor.Close();
        }
        using (var editor=new OptionsEditor("Demo",new(),new(),true))
        {
            editor.Show();
            Application.DoEvents();
            var boxes=Find<OptionSwitch>(editor).ToDictionary(b=>b.Text);
            Check(boxes.Keys.ToHashSet().SetEquals(OptionsCatalog.Computer.SelectMany(g=>g.Items).Select(i=>i.Title)) && !boxes["Camera and sensor status"].Checked,"hardware status opt-in");
            boxes["Camera and sensor status"].Checked=true;
            boxes["SSH"].Checked=false;
            boxes["Automatic updates"].Checked=false;
            Check(editor.Read(9)==new Change(9,"computer",Computer:new ComputerOptions(
                HardwareStatus:true,OpenSsh:false,AutomaticUpdates:false)),"separate computer options");
            editor.Close();
        }
        using var child=new ChildPanel(chromeRequests:true);
        child.Show();
        child.Size=child.MinimumSize;
        child.SetSharing("signin");
        int sent=0;
        child.Send+=(_,_)=>sent++;
        var now=DateTimeOffset.UtcNow;
        Wish request=new(Guid.NewGuid().ToString("N"),"site","books.example",now,now,0,"pending");
        var example=view with { Requests=[request] };
        child.Display(example with { Options=new ChildOptions(Activity:false,Requests:false,Websites:false) });
        Application.DoEvents();
        Button Button(string name)=>Find<Button>(child).Single(b=>b.Text.StartsWith(name,StringComparison.Ordinal));
        foreach(string name in new[]{"Send request","Website","App","Install","USB drive","15 more minutes"})
        {
            Check(!Button(name).Enabled,"child action disabled: "+name);
            Button(name).PerformClick();
        }
        Check(sent==0 && Find<Label>(child).Any(l=>l.Text.StartsWith("Activity tracking is off.")),"no sends when disabled");
        child.Display(example);
        Button("My requests").PerformClick();
        var inbox=Find<ChildList>(child).Single(list=>list.AccessibleName=="My requests");
        inbox.SelectedIndex=0;
        var remind=Button("Remind a parent");
        Check(!remind.Enabled,"fresh request reminder cooldown");
        child.Display(example with { Requests=[request with { Updated=now.AddMinutes(-16) }] });
        Check(remind.Enabled && inbox.SelectedIndex==0,"selection kept after cooldown");
        remind.PerformClick();
        Check(sent==1,"a ready reminder sends once");
        child.Display(example with { Options=new ChildOptions(Reminders:false) });
        Check(!remind.Enabled,"reminders can be disabled separately");
        Button("Website").PerformClick();
        var target=Find<TextBox>(child).Single(t=>t.AccessibleName=="Site or program name");
        target.Text="BOOKS.example";
        Button("View pending").PerformClick();
        Check(sent==1 && inbox.SelectedIndex==0,"a duplicate request opens the existing request without resending");
        child.Display(example with {Requests=[request with {Status="approved"}]});
        Check(Button("Send request").Enabled,"a new request becomes available after a decision");
        Console.WriteLine("PASS Windows controls, narrow layout, saved settings, child actions and reminder cooldown");
    }
}
