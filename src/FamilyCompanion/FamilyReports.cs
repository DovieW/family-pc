using FamilyPC;
using WinControl=System.Windows.Forms.Control;

namespace FamilyCompanion;

internal sealed partial class FamilyDesk
{
    private WinControl Access()
    {
        if(!On.Simulator && !On.Reasons)return Disabled("Access review");
        var events=On.Reasons?files.History.Timeline(id,device.Zone(),size:100,blockedOnly:true).Items:[];
        var table=Ui.List(("When",154),("Type",88),("Activity",204),("Reason at the time",300));
        Ui.Rows(table,events.Select(e=>(e.Id.ToString(),new[]{device.LocalTime(e.At).ToString("g"),e.Kind,e.Target,e.Note??"Check current rules"})));
        FamilyEvent PickEvent()=>events.Single(e=>e.Id.ToString()==Pick(table));
        var actions=Ui.Row();
        if(On.Simulator)actions.Controls.Add(Act("Simulate rules",()=>Open(Simulator()),true));
        if(On.Reasons)
        {
            actions.Controls.Add(Act("Check selected",()=>
            {
                var item=PickEvent();
                if(On.Simulator)Open(Simulator(target:item));
                else MessageBox.Show(this,item.Note??"No historical reason. Turn on the simulator to check the current rule.");
            }));
            actions.Controls.Add(Act("Give access",()=>
            {
                var entry=PickEvent();
                using var permission=new PermissionEditor(NameOf(id),policy.Revision,preset:entry.Kind,value:entry.Target);
                if(permission.ShowDialog(this)==DialogResult.OK && permission.Result!=null)Save(permission.Result);
            }));
            actions.Controls.Add(Act("Category limits",()=>ShowPage(2)));
        }
        if(!On.Reasons)return Ui.Stack(1,Ui.Text("Review a possible rule without saving."),new Panel(),actions);
        return Ui.Stack(1,Ui.Text(time.Explanation),table,actions);
    }

    internal FamilySheet Simulator(FamilyPlan? draft=null,string? forced=null,FamilyEvent? target=null)
    {
        var plan=(draft??Plan).For(id);
        var sheet=new FamilySheet("Rule simulator","");
        var now=device.LocalTime(DateTimeOffset.UtcNow);
        var profiles=plan.Features.Profiles?plan.Profiles:[];
        var pick=sheet.Choose("Profile",new[]{"Follow schedule"}.Concat(profiles.Select(p=>p.Name)),
            Array.FindIndex(profiles,p=>p.Id==forced)+1);
        var date=sheet.Field("PC date and time",new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="yyyy-MM-dd HH:mm",Value=now,Width=320});
        var access=sheet.Choose("Check access",["Time, program or website","Internet for a program","USB storage"]);
        var app=sheet.Entry("Program",target?.Kind=="app"?target.Target:"","paint");
        var site=sheet.Entry("Chrome website",target?.Kind=="site"?target.Target:"","typing.com");
        access.SelectedIndexChanged+=(_,_)=>
        {
            app.Enabled=access.SelectedIndex!=2;
            site.Enabled=access.SelectedIndex==0;
        };
        sheet.Hint("Optional usage in minutes. Leave blank for recorded totals.",true);
        var regular=sheet.Entry("Regular time");
        var pool=sheet.Entry("Shared pool used by this child");
        var program=sheet.Entry("Program minutes");
        var web=sheet.Entry("Website minutes");
        var fields=plan.Categories.ToDictionary(c=>c.Id,c=>sheet.Entry(c.Name));
        sheet.ActionButton("Test rules",()=>
        {
            var input=new Scenario(DateOnly.FromDateTime(date.Value),date.Value.ToString("HH:mm",System.Globalization.CultureInfo.InvariantCulture),
                app.Text,site.Text,Optional(regular.Text),fields.Where(k=>k.Value.Text.Trim()!="").ToDictionary(k=>k.Key,k=>Optional(k.Value.Text)!.Value),
                draft,Optional(program.Text),Optional(web.Text),Optional(pool.Text),Profile:pick.SelectedIndex>0?profiles[pick.SelectedIndex-1].Id:null,
                Access:access.SelectedIndex switch {1=>"internet",2=>"usb",_=>"activity"});
            var result=control.Simulate(id,input);
            MessageBox.Show(sheet,(result.View.Allowed?"Allowed":"Restricted")+" · "+result.View.Profile+" · "+
                (result.Limited?Ui.Minutes(result.Decision.Remaining)+" left":"No daily time limit")+"\n\n"+result.View.Explanation+"\n\n"+string.Join("\n",result.Notes),"Review decision",MessageBoxButtons.OK,MessageBoxIcon.Information);
        });
        return sheet;
    }

    private WinControl Messages()
    {
        if(!On.Messages && !On.Wishlist)return Disabled("Messages and wish list");
        var letters=On.Messages?files.History.Letters(id):[];
        var wishes=On.Wishlist?files.History.Wishes(id):[];
        var table=Ui.List(("When",165),("From",115),("Message or wish",320),("Read",148));
        Ui.Rows(table,letters.Select(l=>("m"+l.Id,new[]{Stamp(l.At),l.Author,l.Body,l.Read is {} at?Stamp(at):"Unread"}))
            .Concat(wishes.Select(w=>("w"+w.Id,new[]{Stamp(w.At),"Wish · "+w.Kind,w.Name,"Saved"}))));
        var title=Ui.Text("Messages and saved ideas for "+NameOf(id),12,true);
        if(!On.Messages)return Ui.Stack(1,title,table,Ui.Text("Messages are off."));
        var body=new TextBox{Width=440,MaxLength=400,AccessibleName="Message",PlaceholderText="A note for "+NameOf(id)};
        var send=Act("Send message",()=>{control.Message(id,body.Text);ShowPage(page);},true);
        return Ui.Stack(1,title,table,Ui.Row(body,send));
    }

    private WinControl Digest()
    {
        if(!On.Digest)return Disabled("Weekly digest");
        var end=new DateTimePicker{Format=DateTimePickerFormat.Short,Value=Today.ToDateTime(TimeOnly.MinValue),AccessibleName="Last day"};
        var table=Ui.List(("Activity",235),("Time",126),("Kind",155),("First seen",174));
        var summary=Ui.Text("",11,true);
        var highlights=Ui.Text("",9);
        highlights.MaximumSize=new(660,0);
        var assignments=new Dictionary<string,(string Name,bool Web)>();
        void RefreshWeek()
        {
            var report=files.History.Digest(id,DateOnly.FromDateTime(end.Value),device.Zone());
            summary.Text=Ui.Minutes(report.Seconds)+" this week   ·   "+Ui.Minutes(report.Previous)+" preceding   ·   "+
                report.Requests+" requests   ·   "+report.Blocked+" blocks";
            highlights.Text=(report.Hosted>0?Ui.Minutes(report.Hosted)+" of this time hosted Together.   ":"")+
                (report.Joined>0?"Also joined a sibling for "+Ui.Minutes(report.Joined)+".   ":"")+
                (report.Seconds>0?$"Busiest hour · {Array.IndexOf(report.Hours,report.Hours.Max()):00}:00   ":"")+
                string.Join("   ",report.Highlights.Take(3));
            assignments.Clear();
            var rows=report.Apps.Select(a=>(Item:a,Site:false)).Concat(report.Sites.Select(a=>(Item:a,Site:true)));
            Ui.Rows(table,rows.Select(item=>
            {
                string key=(item.Site?"site":"app")+item.Item.App;
                assignments[key]=(item.Item.App,item.Site);
                return (key,new[]{item.Site?item.Item.App:Ui.AppName(item.Item.App),Ui.Minutes(item.Item.Seconds),
                    item.Site?"Website":"Program",(item.Site?report.NewSites:report.NewApps).Contains(item.Item.App)?"New this week":"—"});
            }));
        }
        RefreshWeek();
        return Ui.Stack(2,Ui.Row(Ui.Text("Week ending"),end,Act("Review",RefreshWeek,true)),summary,table,highlights,
            Ui.Row(Act("Assign category",()=>{var entry=assignments[Pick(table)];Assign(entry.Name,entry.Web);})));
    }
    private void Assign(string key,bool site)
    {
        var categories=Child.Categories.Where(c=>c.Id!="other").ToArray();
        Guard.That(categories.Length>0,"Create a category first.");
        var sheet=new FamilySheet("Assign activity");
        var selected=sheet.Choose(key,categories.Select(c=>c.Name));
        sheet.Hint("This classification applies to future activity only.");
        sheet.Commit=()=>
        {
            string[] Edit(Category c,string[] items)=>c==categories[selected.SelectedIndex]?
                items.Append(key).Distinct().ToArray():items.Where(k=>k!=key).ToArray();
            SaveChild(Child with {Categories=Child.Categories.Select(c=>site?
                c with {Sites=Edit(c,c.Sites)}:c with {Apps=Edit(c,c.Apps)}).ToArray()});
        };
        Open(sheet);
    }

    private WinControl Timeline()
    {
        if(!On.Timeline)return Disabled("Timeline");
        var date=new DateTimePicker{Format=DateTimePickerFormat.Short,Value=Today.ToDateTime(TimeOnly.MinValue),AccessibleName="Activity date"};
        var search=new TextBox{Width=225,AccessibleName="Find activity",PlaceholderText="Filter loaded entries"};
        var table=Ui.List(("Time",94),("Activity",192),("Duration",95),("Profile or event",150),("Details",250));
        var records=new List<(string Key,long At,string[] Row)>();
        var spans=new Dictionary<string,ActivitySpan>();
        long? nextEvent=null,nextSpan=null;
        var more=new SoftButton{Text="Earlier"};
        more.Click+=(_,_)=>Safe(()=>Read(true));
        void Filter()=>Ui.Rows(table,records.Where(r=>r.Row.Any(value=>value.Contains(search.Text,StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r=>r.At).Select(r=>(r.Key,r.Row)));
        void Read(bool append=false)
        {
            var day=DateOnly.FromDateTime(date.Value);
            if(!append){records.Clear();spans.Clear();nextEvent=null;nextSpan=null;}
            if(!append || nextSpan!=null)
            {
                var rows=files.History.Spans(id,day,nextSpan);
                foreach(var r in rows)
                {
                    string key="s"+r.Id;
                    spans[key]=r;
                    records.Add((key,r.At,[device.LocalTime(DateTimeOffset.FromUnixTimeSeconds(r.At)).ToString("T"),
                        r.Site??Ui.AppName(r.App),Ui.Minutes(r.Seconds),r.Profile,r.Category+" "+string.Join(", ",r.Members.Select(NameOf))]));
                }
                nextSpan=rows.Length==100?rows[^1].Id:null;
            }
            if(!append || nextEvent!=null)
            {
                var events=files.History.Timeline(id,device.Zone(),day,day,nextEvent);
                foreach(var e in events.Items)records.Add(("e"+e.Id,e.At.ToUnixTimeSeconds(),
                    [device.LocalTime(e.At).ToString("T"),e.Target,"—",e.Event,e.Note??e.Kind]));
                nextEvent=events.Before;
            }
            more.Enabled=nextEvent!=null || nextSpan!=null;
            Filter();
        }
        date.ValueChanged+=(_,_)=>Safe(()=>Read());
        search.TextChanged+=(_,_)=>Filter();
        Read();
        return Ui.Stack(1,Ui.Row(date,search,more),table,Ui.Row(Act("Assign category",()=>
        {
            if(spans.TryGetValue(Pick(table),out var span))Assign(span.Site??span.App,span.Site!=null);
            else error.Text="Choose an activity interval.";
        }),Ui.Text("Earlier history may have hourly totals only.",9)));
    }

    private WinControl Changes()
    {
        var table=Ui.List(("Date",155),("Parent",160),("Action",130),("Child",120),("Revision",80),("Restore",85));
        var rows=new List<Edit>();
        void LoadMore()
        {
            rows.AddRange(files.History.Edits(rows.LastOrDefault()?.Id));
            Ui.Rows(table,rows.Select(e=>(e.Id.ToString(),new[]{Stamp(e.At),e.Actor,e.Action,NameOf(e.Child),e.Revision.ToString(),e.Restorable?"Yes":"—"})));
        }
        LoadMore();
        var review=Act("Review & restore",()=>Open(Review(long.Parse(Pick(table)))),true);
        review.Enabled=Plan.Undo;
        return Ui.Stack(1,Ui.Text("Review settings before an edit. Restoring preserves activity, replies and pauses."),table,Ui.Row(review,Act("Earlier",LoadMore)));
    }
    internal FamilySheet Review(long key)
    {
        var edit=files.History.ReviewEdit(key,policy).Preview;
        var sheet=new FamilySheet("Review restore","Restore selected settings");
        sheet.Hint("This creates a new revision. Leave unrelated changes unchecked.");
        var boxes=edit.Changes.Select(d=>
        {
            var box=sheet.Check(d.Path,true);
            sheet.Hint(d.Before+" → "+d.After);
            return (d.Path,box);
        }).ToArray();
        if(boxes.Length==0)sheet.Hint("Already matches the current settings.");
        sheet.Commit=()=>Save(new(policy.Revision,"restore",Edit:key,Paths:boxes.Where(v=>v.box.Checked).Select(v=>v.Path).ToArray()));
        return sheet;
    }

    private WinControl Parents()
    {
        var parents=phones.Parents();
        var list=Ui.List(("Parent",205),("Devices",148));
        var table=Ui.List(("Device",119),("Assigned parent",160),("Paired",168),("Expires",168));
        var devices=phones.Active();
        Ui.Rows(list,parents.Select(p=>(p.Key,new[]{p.Value,devices.Count(d=>d.Parent==p.Key).ToString()})));
        Ui.Rows(table,devices.Select((p,i)=>(p.Id,new[]{"Phone "+(i+1),phones.Name(p)??"Unassigned",device.LocalTime(p.Paired).ToString("g"),device.LocalTime(p.Expires).ToString("g")})));
        var text=new TextBox{AccessibleName="Parent name",Width=165,MaxLength=40,PlaceholderText="Parent name"};
        var panel=new TableLayoutPanel{RowCount=2,ColumnCount=1,Dock=DockStyle.Fill};
        panel.RowStyles.Add(new(SizeType.Percent,42));panel.RowStyles.Add(new(SizeType.Percent,58));
        panel.Controls.Add(list);panel.Controls.Add(table);
        return Ui.Stack(1,Ui.Row(text,Act("Add parent",()=>{phones.CreateParent(text.Text.Trim());ShowPage(page);},true),
            Act("Pair phone",()=>
            {
                var key=Pick(list);
                var code=phones.Issue(key);
                MessageBox.Show(this,$"https://{device.Host}:8443\n\n{code[..4]}  {code[4..8]}  {code[8..]}\n\nOne use within ten minutes.",parents[key]);
            }),Act("Remove parent",()=>
            {
                var key=Pick(list);
                if(Confirm("Remove "+parents[key]+" and revoke their devices?")){phones.RemoveParent(key);ShowPage(page);}
            })),panel,Ui.Row(Act("Assign selected phone",()=>
            {
                var key=Pick(list);var phone=Pick(table);
                if(Confirm("Assign this phone to "+parents[key]+"?")){phones.Assign(phone,key);ShowPage(page);}
            }),Act("Revoke phone",()=>
            {
                var phone=Pick(table);
                if(Confirm("Remove access for this phone?")){phones.Revoke(phone);ShowPage(page);}
            })),Ui.Text("Every parent has full family controls. Manage pairing here on Windows.",9));
    }
}
