using System.Text.Json;
using System.Text.Json.Nodes;
using FamilyCompanion;
using FamilyPC;
using WindowControl=System.Windows.Forms.Control;

internal static class ViewsChecks
{
    private static IEnumerable<T> Find<T>(WindowControl root) where T:WindowControl =>
        root.Controls.Cast<WindowControl>().SelectMany(c=>new[]{c}.Concat(Find<WindowControl>(c))).OfType<T>();

    private static void Expect(bool value,string name)
    {
        if(!value)throw new InvalidOperationException(name);
    }
    private static void Show(Form form)
    {
        form.Show();Application.DoEvents();
    }
    private static void Hit(Form form,string starts)
    {
        var button=Find<Button>(form).First(b=>b.Visible && b.Text.StartsWith(starts,StringComparison.Ordinal));
        Expect(button.Enabled,starts+" disabled");
        button.PerformClick();
        Application.DoEvents();
    }

    private static void CheckFamilySwitches(Files parent)
    {
        var files=new Files(Directory.CreateDirectory(parent.PathOf("family-switches")).FullName);
        Demo.Create(files,true);
        var device=files.LoadDevice();
        JsonNode Read()=>JsonSerializer.SerializeToNode(files.LoadPolicy(device).Plan,Files.Json)!;
        static JsonNode Flags(JsonNode plan)=>plan["children"]!["mia"]!["features"]!;
        var labels=new Dictionary<string,string>
        {
            ["profiles"]="Named profiles",["schedule"]="Weekly schedule",["vacation"]="Vacation dates",
            ["budgets"]="Category budgets",["exemptions"]="Exemptions",["shared"]="Shared cap or extra time",
            ["together"]="Together sessions",["messages"]="Parent messages",["wishlist"]="Wish list",
            ["switchUser"]="Switch user",["timeline"]="Detailed timeline",["digest"]="Weekly digest",
            ["askProfile"]="Request profiles",["askCategory"]="Request activity time",
            ["askTogether"]="Request together sessions",["explanations"]="Request explanations",
            ["simulator"]="Rule simulator",["reasons"]="Explain restrictions",["undo"]="Save settings for undo · All children"
        };
        var start=Read();
        var expected=start.DeepClone();
        using var desk=new FamilyDesk(files,"mia");
        Show(desk);
        desk.ShowPage(10);
        foreach(var disabled in labels.Keys.Prepend("all").Append("none"))
        {
            var boxes=Find<CheckBox>(desk).ToDictionary(box=>box.Text);
            Expect(boxes.Count==labels.Count,"all family settings in the Windows editor");
            foreach(var (key,text) in labels)
            {
                var section=key=="undo"?expected:Flags(expected);
                Expect(boxes[text].Checked==section[key]!.GetValue<bool>(),"reload feature "+key);
                boxes[text].Checked=disabled!="all" && disabled!=key;
                section[key]=boxes[text].Checked;
            }
            Hit(desk,"Save features");
            Expect(JsonNode.DeepEquals(Read(),expected),"only selected switches changed with "+disabled+" disabled");
        }
        Expect(JsonNode.DeepEquals(start,Read()),"disabling and re-enabling preserves definitions and siblings");
        Console.WriteLine("PASS 19 native family switches, including all off, independent changes and re-enabling");
    }

    private static void FamilyViews(Files parent,Device device,Policy policy,Action<Form,string> capture)
    {
        var files=new Files(Directory.CreateDirectory(parent.PathOf("new-family")).FullName);
        Demo.Create(files,true);
        var control=new FamilyPC.Control(device,files,new DemoTime(),true);
        control.Apply("mia",new(1,"blockSite",Site:"new.example"),"Alex");
        var parents=new Pairings(files,TimeProvider.System);
        parents.CreateParent("Alex");parents.CreateParent("Jamie");
        var plan=policy.Plan.For("mia");
        using(var desk=new FamilyDesk(files,"mia"))
        {
            Show(desk);
            for(int i=0;i<FamilyDesk.Labels.Length;i++)
            {
                desk.ShowPage(i);
                Application.DoEvents();
                Expect(Find<Label>(desk).Any(l=>l.Visible && l.Text.EndsWith("/   "+FamilyDesk.Labels[i])),"family tool "+i);
                capture(desk,"desk-"+i);
            }
            void Shot(FamilySheet sheet,string key)
            {
                using(sheet)
                {
                    Show(sheet);
                    capture(sheet,"editor-"+key);
                }
            }
            // The editors bind object references inside the current revision.
            Shot(desk.EditProfile(),"profile");
            Shot(desk.EditSchedule(false),"week");
            Shot(desk.EditSchedule(true),"vacation");
            Shot(desk.EditCategory(),"category");
            Shot(desk.EditGroup(),"pool");
            Shot(desk.StartTogether(),"joint");
            Shot(desk.Simulator(),"simulation");
            Shot(desk.Review(files.History.Edits().First().Id),"restore");
            desk.ShowPage(10);
            Hit(desk,"Save features");
            Expect(files.LoadPolicy(device).Revision==3,"save family features with revision guard");
        }
        var detail=control.Detail("mia");
        var model=new MyFamily(detail.Time,plan.Features,plan.Profiles.Select(p=>new Choice(p.Id,p.Name)).ToArray(),
            [new("noah","Noah")],detail.Letters,detail.Wishes,ChildPlan.Requests);
        var later=new DateTimeOffset(DateTime.Today.AddDays(21).AddHours(14));
        var nextDate=later.LocalDateTime.ToString("d");
        var afterTrip=model with {Time=model.Time with {Next=new(later,"Homework")}};
        Expect(Ui.When(later).Contains(nextDate),"a grant ending another day shows its date");
        string? sent=null;
        using(var day=new MyDay(model,(kind,value,why)=>sent=kind))
        {
            Show(day);
            day.UpdateView(afterTrip);
            Expect(Find<TimeBanner>(day).Any(b=>b.AccessibleName?.Contains(nextDate)==true),
                "My day shows the date of the next profile after vacation");
            day.UpdateView(model);
            for(int n=0;n<4;n++)
            {
                day.SelectPage(n);
                Application.DoEvents();
                capture(day,"my-day-"+n);
            }
            day.SelectPage(0);
            var choices=Find<ChildList>(day).Single(l=>l.AccessibleName=="My time budgets");
            choices.SelectedIndex=0;
            Expect(!Find<Button>(day).Single(b=>b.Text=="Ask for more").Enabled,"no child request for unlimited activities");
            choices.SelectedIndex=1;
            Hit(day,"Ask for more");
            Expect(sent=="category","native category request");
            Hit(day,"Ask to switch");
            Expect(sent=="profile","native profile request");
            day.SelectPage(1);
            var siblings=Find<CheckedListBox>(day).Single();
            Expect(siblings.Visible && siblings.Items.Count==1 && siblings.ClientSize.Height>=siblings.ItemHeight &&
                siblings.GetItemRectangle(0).IntersectsWith(siblings.ClientRectangle),"sibling choice visible");
            siblings.SetItemChecked(0,true);
            Hit(day,"Ask to use together");
            Expect(sent=="together","native joint request");
            control.Apply("noah",new(3,"pause",Paused:false));
            control.Apply("mia",new(4,"joint",Minutes:15,Members:["noah"],Personal:true));
            var approved=model with {Time=control.Detail("mia").Time,CanAsk=model.CanAsk.Except(["together"]).ToArray()};
            day.UpdateView(approved);
            Application.DoEvents();
            Expect(!siblings.Enabled && siblings.CheckedItems.Count==1 &&
                Find<Label>(day).Any(l=>l.Visible && l.Text=="Watching with Noah") &&
                !Find<Button>(day).Any(b=>b.Visible && b.Text=="Ask to use together"),"show approved Together participants");
            capture(day,"my-day-active");
            control.Apply("mia",new(5,"endJoint",Key:approved.Time.Session));
            day.UpdateView(model);
            Application.DoEvents();
            Expect(siblings.Enabled && siblings.CheckedItems.Count==0,"clear participants after Together ends");
        }
        using(var panel=new ChildPanel())
        {
            Show(panel);
            var childView=new ChildView("Mia",false,"available",4080,"07:00","19:30","approved",["typing.com"],[],
                [],true,[],files.History.Requests("mia"),90,Family:model);
            panel.Display(childView);
            Application.DoEvents();
            capture(panel,"child-family");
            panel.Width=panel.MinimumSize.Width;
            var longNames=afterTrip.Time with {Profile=new string('A',40),Next=new(later,new string('B',40))};
            panel.Display(childView with {Family=afterTrip with {Time=longNames}});
            Application.DoEvents();
            var next=Find<Label>(panel).Single(l=>l.Text.Contains("Next is"));
            Expect(next.Visible && next.Text.Contains(nextDate) && next.AutoEllipsis &&
                next.Width>100 && next.Parent!.ClientRectangle.Contains(next.Bounds),
                "long profile names stay within the child toolbar with the future date available");
            Console.WriteLine("PASS child profile dates and compact toolbar");
        }
        using var answer=new PermissionEditor("Mia",1,new Wish("req","together","Noah",DateTimeOffset.Now,DateTimeOffset.Now,0,"pending",Explanation:"Movie night"));
        Show(answer);
        Find<CheckBox>(answer).Single().Checked=true;
        Expect(answer.Read(1).Personal==true,"personal joint approval in Windows");
        capture(answer,"reply-together");
    }

    public static void Run(Files root,Action<Form,string> capture)
    {
        var files=new Files(Directory.CreateDirectory(root.PathOf("sample")).FullName);
        Demo.Create(files,true);
        var device=files.LoadDevice();
        var policy=files.LoadPolicy(device);
        var child=device.Children[0];
        var rule=policy.Rules[child.Id];
        var now=DateTimeOffset.UtcNow;
        var today=DateOnly.FromDateTime(now.DateTime);
        policy.Rules[child.Id]=rule=rule with {Grants=[new("site","library.example",now.AddMinutes(25))]};
        Files.Write(files.PolicyFile,policy);
        var usage=files.LoadUsage() with {Updated=now};
        files.History.Save(usage,[],today);
        using(var parent=new AdminPanel(files))
        {
            Show(parent);
            var tabs=Find<Sections>(parent).Single();
            string[] names=["today","requests","websites","apps","history","programs","health"];
            for(int i=0;i<names.Length;i++)
            {
                tabs.SelectedIndex=i;
                Application.DoEvents();
                capture(parent,"admin-"+names[i]);
                if(i==5)Expect(Find<ListView>(parent).Any(v=>v.Visible && v.Items.Count>=5),"program inventory");
            }
            tabs.SelectedIndex=0;
            void Preview(string action,string shot)
            {
                bool taken=false;
                parent.BeginInvoke(()=>
                {
                    var modal=Application.OpenForms.Cast<Form>().Single(f=>f.Modal);
                    modal.PerformLayout();
                    modal.Refresh();
                    capture(modal,shot);
                    taken=true;
                    modal.DialogResult=DialogResult.Cancel;
                });
                Hit(parent,action);
                Expect(taken,action+" dialog");
            }
            Preview("Temporary access","current-access");
            Preview("Protection","protection");
            Preview("Live View","sharing");
            Preview("Default hours","hours");
            Preview("Give access","grant");
            parent.Size=parent.MinimumSize;
            Application.DoEvents();
            capture(parent,"admin-compact");
        }
        FamilyViews(files,device,policy,capture);
        CheckFamilySwitches(files);
        using(var calendar=new CalendarEditor(child.Name,rule,1,today))
        {
            Show(calendar);
            Find<ComboBox>(calendar).Single(c=>c.AccessibleName=="Day").SelectedIndex=5;
            Application.DoEvents();
            capture(calendar,"weekly-hours");
            Hit(calendar,"Save day");
            Expect(calendar.Result is {Key:"Saturday",Day.Windows.Length:2},"split schedule round trip");
        }
        using(var reply=new PermissionEditor(child.Name,2,new Wish("1","site","space.example",now,now,0,"pending")))
        {
            Show(reply);
            Expect(reply.Read(2).Minutes==30,"default site duration");
            Expect(Find<ComboBox>(reply).Any(c=>c.Items.Contains("Add to approved sites")) &&
                Find<Label>(reply).Any(l=>l.Text.Contains("Approved sites still have daily limits.")),
                "site approvals explain that saved limits still apply");
            Find<ComboBox>(reply).Single(c=>c.AccessibleName=="Allow for").SelectedIndex=3;
            Find<NumericUpDown>(reply).Single().Value=45;
            Find<TextBox>(reply).Single(t=>t.AccessibleName=="Parent reply").Text="Enjoy the space exhibit";
            Application.DoEvents();
            capture(reply,"reply");
            Expect(reply.Read(2) is {Action:"approve",Minutes:45,Duration:"minutes",Note:"Enjoy the space exhibit"},"custom approval and note");
        }
        using(var storage=new PermissionEditor(child.Name,2,storage:new("Homework",true,false,true,true)))
        {
            Show(storage);
            var choice=Find<ComboBox>(storage).Single(c=>c.AccessibleName=="Allow for");
            Expect(Find<Label>(storage).Any(l=>l.Text.Contains("Homework blocks storage.") && l.Text.Contains("Together")) &&
                storage.Read(2) is {Action:"usb",Minutes:15},"USB clearly separates profile rules and group restrictions");
            choice.SelectedItem="End temporary access";
            Application.DoEvents();
            capture(storage,"profile-storage");
            Expect(storage.Read(2) is {Action:"revoke",Mode:"usb",Paused:null},"ending an exception leaves Everyday unchanged");
            choice.SelectedItem="Block on Everyday";
            Expect(storage.Read(2) is {Action:"usb",Paused:true},"changing Everyday is a distinct USB action");
        }
        using(var storage=new PermissionEditor(child.Name,2,storage:new("Reading",false,true,false,false)))
        {
            Show(storage);
            Expect(storage.Read(2) is {Action:"usb",Paused:false} &&
                Find<ComboBox>(storage).Single(c=>c.AccessibleName=="Allow for").Items.Count==1,
                "an explicit profile allowance needs no timer and can still edit Everyday");
        }
        using(var grant=new PermissionEditor(child.Name,2,preset:"chromeRecovery"))
        {
            Show(grant);
            capture(grant,"recovery");
            Expect(grant.Read(2) is {Action:"grant",Mode:"chromeRecovery",Minutes:30},"recovery override");
            Expect(Find<ComboBox>(grant).Single(c=>c.AccessibleName=="Allow for").Items.Count==4,"recovery offers no permanent choice");
        }
        using(var policyReview=new PolicyReview(device,policy,policy with {Computer=new(HardwareStatus:true,OpenSsh:false)}))
        {
            Show(policyReview);capture(policyReview,"policy-review");
        }
        using(var review=new ProgramReview(files))
        {
            Show(review);capture(review,"local-programs");
            Find<Sections>(review).Single().SelectedIndex=1;Application.DoEvents();
            Expect(!Find<Button>(review).Single(b=>b.Text=="Generate plan").Enabled,"no system action from fixture");
            capture(review,"launch-review");
        }
        using(var report=new ActivityExplorer(files,device,child,today))
        {
            Show(report);
            string[] names=["compare","visits","replies","events","pc-events","program-changes"];
            for(int i=0;i<names.Length;i++)
            {
                Find<ComboBox>(report).Single().SelectedIndex=i;
                var deadline=DateTime.UtcNow.AddSeconds(4);
                var list=Find<ListView>(report).Single();
                while(!report.Ready && DateTime.UtcNow<deadline){Application.DoEvents();Thread.Yield();}
                Application.DoEvents();
                Expect(report.Ready && list.Items.Count>0,names[i]+" report · "+string.Join(" / ",Find<Label>(report).Select(l=>l.Text)));
                Console.WriteLine("Loaded "+names[i]+" · "+list.Items.Count+" rows");
                var first=list.Items[0]??throw new Exception("No first entry for "+names[i]);
                first.Selected=true;
                Application.DoEvents();capture(report,"report-"+names[i]);
            }
        }
        using var kids=new ChildPanel(true);
        kids.SetSharing("signin");
        var requests=new Wish[]{new("time","time","",now,now,0,"pending"),
            new("site","site","library.example",now,now,0,"approved","Enjoy the space exhibit")};
        var view=new ChildView(child.Name,false,"available",2700,"07:00","19:30",rule.WebMode,rule.Sites,[],rule.Apps!,
            true,["blocks"],requests,90,rule.Controls,Grants:[new("site","library.example",now.AddMinutes(23))],
            InternetApps:rule.Network,SiteLimits:rule.DomainLimits,AppSeconds:new(){{"mspaint",300}},SiteSeconds:new(){{"typing.com",900}});
        Show(kids);
        kids.Display(view);
        Application.DoEvents();capture(kids,"my-time");
        Hit(kids,"View pending");
        Expect(Find<ChildList>(kids).Single(l=>l.AccessibleName=="My requests").SelectedIndex==0,"pending time request");
        capture(kids,"pending-time");
        Hit(kids,"Internet for an app");
        capture(kids,"ask-internet");
        string? sent=null;
        kids.Send+=(kind,_)=>sent=kind;
        Find<TextBox>(kids).Single(t=>t.AccessibleName=="Site or program name").Text="learn";
        Hit(kids,"Send request");
        Expect(sent=="internet","child can request network permission without installing");
        capture(kids,"my-requests");
        Hit(kids,"History");
        Expect(kids.Before==long.MaxValue,"initial page cursor");
        kids.Display(view with {Archive=new([new(60,child.Id,"approved","site","library.example",now,"Enjoy the space exhibit")],60)});
        Application.DoEvents();capture(kids,"my-history");
        Hit(kids,"Older");Expect(kids.Before==60,"older history cursor");
        Hit(kids,"Newer");Expect(kids.Before==long.MaxValue,"newer history cursor");
        Hit(kids,"My access");
        Expect(kids.Before==null,"close archive without losing the live dashboard");
        Console.WriteLine("PASS calendar, parent replies, timed recovery, inventory, six reports and child history");
    }
}
