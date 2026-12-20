using FamilyCompanion;
using FamilyPC;
using System.Runtime.InteropServices;
using FormControl = System.Windows.Forms.Control;

internal static class Gallery
{
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    private delegate bool SameThreadWindow(IntPtr window,IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint id,SameThreadWindow visit,IntPtr data);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr dialog,System.Text.StringBuilder name,int capacity);
    [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr dialog,int id);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr dialog,out Rectangle bounds);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageW(IntPtr dialog,uint code,IntPtr param,IntPtr detail);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr dialog,uint code,IntPtr param,IntPtr detail);

    // Ask only this test thread's own modal message box to paint itself into
    // a bitmap. Never read pixels from a display. Always answer No or OK.
    private static void ExampleDialog(Form owner,string name,Action show,int answer=7)
    {
        Console.WriteLine("Starting "+name);
        owner.Activate();
        var thread=GetCurrentThreadId();
        var ticks=0;
        using var capture=new System.Windows.Forms.Timer { Interval=250 };
        bool completed=false;
        capture.Tick+=(_,_)=>{
            if(++ticks>24) throw new TimeoutException("No test dialog "+name);
            // Hosted CI may not give the test window foreground activation.
            IntPtr dialog=IntPtr.Zero;
            EnumThreadWindows(thread,(window,_)=>{
                var kind=new System.Text.StringBuilder(128);
                GetClassName(window,kind,kind.Capacity);
                if (kind.ToString()=="#32770" && (answer==1 || GetDlgItem(window,answer)!=IntPtr.Zero))
                {
                    dialog=window;
                    return false;
                }
                return true;
            },IntPtr.Zero);
            if(dialog==IntPtr.Zero) return;
            capture.Stop();
            try
            {
                if(!GetWindowRect(dialog,out var rect)) throw new Exception("No dialog bounds");
                // Win32 RECT contains left, top, right and bottom.
                using var bitmap=new Bitmap(rect.Width-rect.X,rect.Height-rect.Y);
                using(var g=Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    var dc=g.GetHdc();
                    try { SendMessageW(dialog,0x0317,dc,(IntPtr)0x001E); } // WM_PRINT
                    finally { g.ReleaseHdc(dc); }
                }
                bitmap.Save("screens/"+name+".png",System.Drawing.Imaging.ImageFormat.Png);
                completed=true;
            }
            finally
            {
                if(answer==1) PostMessageW(dialog,0x0010,IntPtr.Zero,IntPtr.Zero); // Close the notice.
                else PostMessageW(GetDlgItem(dialog,answer),0x00F5,IntPtr.Zero,IntPtr.Zero); // Choose No.
            }
        };
        capture.Start();
        show();
        if(!completed) throw new Exception("Expected a sample dialog for "+name);
        Console.WriteLine("Completed "+name);
    }
    private static IEnumerable<T> Find<T>(FormControl root) where T:FormControl
    {
        foreach(FormControl control in root.Controls)
        {
            if(control is T match) yield return match;
            foreach(var inner in Find<T>(control)) yield return inner;
        }
    }

    public static void Example(Files files)
    {
        var now=DateTimeOffset.UtcNow;
        var policy=files.LoadPolicy(files.LoadDevice());
        policy.Rules["mia"]=policy.Rules["mia"] with {
            Apps=new() {["mspaint"]=30,["chess"]=0},
            BlockedSites=["games.example","video.example"]
        };
        Files.Write(files.PolicyFile,policy);
        var history=files.History;
        history.Submit("mia","time",null,now.AddMinutes(-2));
        history.Submit("mia","app","chess",now.AddMinutes(-13));
        history.Submit("noah","install","Drawing Studio",now.AddMinutes(-38));
        history.Submit("noah","usb",null,now.AddMinutes(-41));
        history.Submit("noah","remind",history.Requests("noah").First(w=>w.Kind=="site").Id,now);
        var usage=files.LoadUsage() with { Updated=now, Health=new() {
            ["Family PC"]="v0.4.0", ["AC power"]="Sleep and hibernation disabled on AC",
            ["Automatic updates"]="Up to date",["Child dashboard"]="Set to start on child sign-in",
            ["Codex CLI"]="Check · Codex is not running",["Family PC worker"]="Running · Automatic",
            ["OpenSSH"]="Running · Automatic",["Free disk space"]="118 GB",
            ["Tailscale service"]="Running · Automatic",["Windows sign-in"]="Manual desktop sign-in"
        }};
        history.Save(usage,[],DateOnly.FromDateTime(now.Date));
    }

    public static void Take(AdminPanel parent,ChildPanel child,ChildView view,Action<Form,string> render)
    {
        var tabs=Find<Sections>(parent).Single();
        static Button ActionButton(FormControl root,string label)=>Find<Button>(root).Single(b=>b.Text.StartsWith(label,StringComparison.Ordinal));
        void Display(Form form,string file)
        {
            form.PerformLayout();
            form.Refresh();
            Application.DoEvents();
            render(form,file);
        }
        using (var editor=new OptionsEditor("Mia",new ChildOptions(IdleLockMinutes:10),ComputerOptions.Defaults,false))
        {
            editor.Show();
            Display(editor,"admin-options");
            editor.Close();
        }
        using (var pc=new OptionsEditor("Mia",ChildOptions.Defaults,ComputerOptions.Defaults,true))
        {
            pc.Show();
            Display(pc,"admin-pc");
            pc.Close();
        }
        using (var review=new PolicyReview(new Device("Family PC","demo.example.test","192.168.1.20","UTC",false,
            [new("mia","Mia","S-1-5-21-1-2-3-1001"),new("noah","Noah","S-1-5-21-1-2-3-1002")]),ReviewDemo(false),ReviewDemo(true)))
        {
            review.Show();
            Display(review,"admin-review");
            review.Close();
        }
        static Policy ReviewDemo(bool change)
        {
            var example=new Rule(new(90,"07:00","19:30"),new(120,"08:00","20:00"),["typing.com"]);
            var mia=change ? example with {
                Options=new ChildOptions(IdleLockMinutes:10,AskInstall:false),
                Apps=new(){["mspaint"]=30}, Sites=["typing.com","library.example"], BlockedSites=["games.example"] } : example;
            var noah=change ? example with { ShareMode="off", School=new(75,"08:00","18:00") } : example;
            return new Policy(change?16:15,new(){["mia"]=mia,["noah"]=noah},new(HardwareStatus:change));
        }
        string[] names=["today","requests","sites","apps","history","programs","health"];
        for(int i=0;i<names.Length;i++)
        {
            tabs.SelectedIndex=i;
            var page=tabs.Pages[i];
            if(i==5)
            {
                // No real inventory appears in a picture.
                var examples=Find<ListView>(page).Single();
                Ui.Rows(examples,[
                    ("art",["Drawing Studio","Example Education","3.1"]),
                    ("math",["Fraction Lab","Example Education","2.4"]),
                    ("reading",["Reading Club","Example Library","4.0"]),
                    ("typing",["Typing Practice","Example Learning","1.5"])
                ]);
            }
            if (i==6)
            {
                var status=Find<ListView>(page).Single();
                status.Items.Cast<ListViewItem>().Single(item=>item.Text=="Database").SubItems[1].Text=@"C:\ProgramData\FamilyPC\reports\family.db";
            }
            Display(parent,"admin-"+names[i]);
            if(i==0)
            {
                using var capture=new System.Windows.Forms.Timer {Interval=300};
                capture.Tick+=(_,_)=>{
                    if(Application.OpenForms.OfType<Form>().FirstOrDefault(f=>f.Text.StartsWith("Schedule ·")) is not {} editor) return;
                    capture.Stop();
                    editor.Refresh();
                    render(editor,"admin-schedule");
                    editor.DialogResult=DialogResult.Cancel;
                };
                capture.Start();
                ActionButton(page,"Edit schedule").PerformClick();
                using var modes=new SharingOptions("Mia","signin");
                modes.Show();
                Display(modes,"admin-visibility");
                modes.Close();
            }
            if(i==1)
            {
                var requests=Find<ListView>(page).Single();
                requests.Items[0].Selected=true;
                ExampleDialog(parent,"admin-approve",ActionButton(page,"Approve").PerformClick);
                requests.Items[0].Selected=true;
                ExampleDialog(parent,"admin-decline",ActionButton(page,"Decline").PerformClick);
                Find<ComboBox>(parent).Single(c=>c.AccessibleName=="Child").SelectedIndex=0;
            }
            if(i==2)
            {
                ExampleDialog(parent,"admin-browsing",ActionButton(page,"Approved sites only").PerformClick);
            }
            if(i==6)
            {
                // Reproduce the pairing dialog with a placeholder instead of issuing a code.
                ExampleDialog(parent,"admin-pair",()=>MessageBox.Show(parent,
                    "https://demo.example.test:8443\n\n0000  0000  0000\n\nOne use within ten minutes.","Pair a phone"),1);
            }
        }
        tabs.SelectedIndex=0;
        string[] picker=["15 more minutes","Website","App","Install","USB drive"];
        var field=Find<TextBox>(child).Single();
        void Choose(int index) => ActionButton(child,picker[index]).PerformClick();
        child.Display(view with { Requests=[..view.Requests,new("time","time","",DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddMinutes(-46),0,"approved")] });
        Display(child,"child-access");
        ActionButton(child,"My requests").PerformClick();
        Find<ChildList>(child).Single(x=>x.AccessibleName=="My requests").SelectedIndex=0;
        child.Feedback("One reminder sent. You can check back here for a reply.");
        Display(child,"child-requests");
        child.Feedback("");
        ActionButton(child,"My access").PerformClick();
        foreach(var (index,title,example) in new[]{(1,"site","science.example"),(2,"app","mspaint"),(3,"install","Drawing Studio"),(4,"storage","")})
        {
            Choose(index);
            field.Text=example;
            Display(child,"child-ask-"+title);
        }
        Choose(0);
        child.Display(view with { Enforce=true, Options=new ChildOptions(IdleLockMinutes:10,AskInstall:false,AskUsb:false)});
        Display(child,"child-options");
        child.Display(view with { Enforce=true, Options=new ChildOptions(Activity:false,Requests:false,Websites:false,BlockIncognito:false)});
        Display(child,"child-quiet");
        child.Display(view);
        var share=ActionButton(child,"Share for this sign-in");
        share.PerformClick();
        if(child.ShareReady)
        {
            var indicator=Application.OpenForms.OfType<SharePrompt>().Single();
            Display(child,"child-sharing");
            Display(indicator,"share-ready");
            using var visit=new CancellationTokenSource();
            var sharing=child.BeginVisit(visit) ?? throw new Exception("No active status");
            Display(sharing,"share-active");
            sharing.Finish(visit);
            share.PerformClick();
        }
        else Console.WriteLine("Sign-in permission unavailable in this hosted test session");
        child.SetSharing("off");
        Display(child,"child-off");
        child.Display(view with {Enforce=true, Reason="limit", Remaining=0, Restricted=["mspaint"]});
        Display(child,"child-limit");
        child.Display(view with {Enforce=true, StorageBlocked=false, WebMode="blocked", Approved=[]});
        Display(child,"child-allowed");
        child.SetSharing("signin");
    }
}
