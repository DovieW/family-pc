using FamilyPC;
using WinControl=System.Windows.Forms.Control;

namespace FamilyCompanion;

internal sealed partial class FamilyDesk
{
    private static readonly string[] Days=["Monday","Tuesday","Wednesday","Thursday","Friday","Saturday","Sunday"];
    private WinControl Schedule()
    {
        var table=Ui.List(("Day or dates",240),("Hours",170),("Profile",180),("Status",105));
        var names=Child.Profiles.ToDictionary(p=>p.Id,p=>p.Name);
        var order=Child.Schedule.Select((s,i)=>(s,i)).OrderBy(x=>x.s.Vacation?7:Array.IndexOf(Days,x.s.Weekday))
            .ThenBy(x=>x.s.From).ThenBy(x=>x.s.Start);
        Ui.Rows(table,order.Select(x=>(x.i.ToString(),new[]{x.s.Weekday??$"{x.s.From:d} – {x.s.To:d}",
            x.s.Start+" – "+x.s.End,names[x.s.Profile],On.Profiles && (x.s.Vacation?On.Vacation:On.Schedule)?"Active":"Off"})));
        Assignment Selected()=>Child.Schedule[int.Parse(Pick(table))];
        void Edit(){var s=Selected(); Open(EditSchedule(s.Vacation,s));}
        table.DoubleClick+=(_,_)=>Safe(Edit);
        return Ui.Stack(1,Ui.Text("Temporary choices take priority over vacations and weekly hours."),
            table,Ui.Row(Act("Weekly profile",()=>Open(EditSchedule(false)),true),Act("Vacation & dates",()=>Open(EditSchedule(true))),
                Act("Edit",Edit),Act("Remove",()=>
                {
                    var s=Selected();
                    if(Confirm("Remove this schedule entry?"))SaveChild(Child with {Schedule=Child.Schedule.Where(w=>w!=s).ToArray()});
                })));
    }
    internal FamilySheet EditSchedule(bool vacation,Assignment? item=null)
    {
        Guard.That(Child.Profiles.Length>0,"Create a profile first.");
        var sheet=new FamilySheet(vacation?"Vacation & dates":"Weekly schedule");
        var profile=sheet.Choose("Profile",Child.Profiles.Select(p=>p.Name),Array.FindIndex(Child.Profiles,p=>p.Id==item?.Profile));
        var from=item?.From??Today;
        var to=item?.To??Today;
        DateTimePicker? first=null,last=null;
        if(vacation)
        {
            first=sheet.Field("First day",new DateTimePicker{Value=from.ToDateTime(TimeOnly.MinValue),Width=300});
            last=sheet.Field("Last day, inclusive",new DateTimePicker{Value=to.ToDateTime(TimeOnly.MinValue),Width=300});
            sheet.Hint("Every participant uses their own profile with this name.");
        }
        var start=sheet.Entry("Start",item?.Start??(vacation?"00:00":"14:00"));
        var end=sheet.Entry("End",item?.End??(vacation?"24:00":"16:00"));
        sheet.Hint("Use 24-hour times. Split overnight windows at midnight.");
        var choices=vacation?device.Children.Select(c=>c.Id).ToArray():Days;
        var boxes=choices.ToDictionary(k=>k,k=>sheet.Check(vacation?NameOf(k):k,vacation?k==id:k==(item?.Weekday??"Monday")));
        if(vacation)boxes[id].Enabled=false;
        sheet.Commit=()=>
        {
            Guard.That(boxes.Values.Any(b=>b.Checked),"Choose at least one day.");
            var selected=Child.Profiles[profile.SelectedIndex];
            var children=new Dictionary<string,ChildPlan>(Plan.Children)
                {[id]=Child with {Schedule=Child.Schedule.Where(w=>w!=item).ToArray()}};
            foreach(var (key,box) in boxes)
            {
                if(!box.Checked)continue;
                var child=vacation?key:id;
                var plan=children.GetValueOrDefault(child)??ChildPlan.Empty;
                var match=plan.Profiles.SingleOrDefault(p=>p.Name.Equals(selected.Name,StringComparison.OrdinalIgnoreCase));
                Guard.That(match!=null && (child==id || plan.Features.Profiles && plan.Features.Vacation),
                    "Enable vacations and create a matching profile for "+NameOf(child)+".");
                var next=new Assignment(match!.Id,start.Text.Trim(),end.Text.Trim(),vacation?null:key,
                    vacation?DateOnly.FromDateTime(first!.Value):null,vacation?DateOnly.FromDateTime(last!.Value):null);
                children[child]=plan with {Schedule=[..plan.Schedule,next]};
            }
            SavePlan(Plan with {Children=children});
        };
        return sheet;
    }

    private WinControl Categories()
    {
        var list=Ui.List(("Category",160),("Limit",110),("Used",90),("Left",90),("Regular time",115),("Programs and sites",255));
        Ui.Rows(list,Child.Categories.Select(c=>
        {
            var active=time.Categories.FirstOrDefault(t=>t.Id==c.Id);
            return (c.Id,new[]{c.Name,Length(active?.Minutes??c.Minutes),active==null?"Off":Ui.Minutes(active.Used),
                active?.Remaining is int n?Ui.Minutes(n):"—",active?.Exempt==true?"Exempt":"Counts",string.Join(", ",c.Apps.Concat(c.Sites))});
        }));
        Category Selected()=>Child.Categories.Single(c=>c.Id==Pick(list));
        var more=new NumericUpDown{Minimum=1,Maximum=1440,Value=15,Width=80,AccessibleName="Extra category minutes"};
        var credit=Act("Add minutes today",()=>Save(new(policy.Revision,"credit",Key:Selected().Id,Minutes:(int)more.Value)));
        credit.Enabled=more.Enabled=false;
        list.SelectedIndexChanged+=(_,_)=>credit.Enabled=more.Enabled=
            time.Categories.Any(c=>c.Id==Ui.Selected(list) && c.Remaining!=null);
        list.DoubleClick+=(_,_)=>Safe(()=>Open(EditCategory(Selected())));
        return Ui.Stack(1,Ui.Text(On.Budgets?"Time follows the child across profiles.":"Category budgets are off. Enable them in Features."),
            list,Ui.Row(Act("New category",()=>Open(EditCategory()),true),Act("Edit",()=>Open(EditCategory(Selected()))),
                Act("Delete",()=>
                {
                    var item=Selected();
                    if(!Confirm("Delete "+item.Name+" and its profile limits?"))return;
                    var profiles=Child.Profiles.Select(p=>p with {Limits=p.Limits?.Where(k=>k.Key!=item.Id).ToDictionary()}).ToArray();
                    SaveChild(Child with {Profiles=profiles,Categories=Child.Categories.Where(c=>c!=item).ToArray()});
                }),more,credit));
    }
    internal FamilySheet EditCategory(Category? c=null)
    {
        var sheet=new FamilySheet("Activity category");
        var name=sheet.Entry("Name",c?.Name,"Schoolwork",40);
        var minutes=sheet.Minutes("Minutes per day · −1 unlimited or 0 blocked",c?.Minutes??30,-1);
        var apps=sheet.Entry("Programs",string.Join(", ",c?.Apps??[]),"winword, paint");
        var sites=sheet.Entry("Domains",string.Join(", ",c?.Sites??[]),"library.example, typing.com");
        var exempt=sheet.Check("Exempt from regular time",c?.Exempt==true);
        var other=sheet.Check("Catch all other activity · Leave programs and sites blank",c?.Id=="other");
        other.Enabled=c==null;
        sheet.Hint("Website budgets need Chrome reports, site filtering and website history. Program limits require app control. "+
            "Exempt-only use after cutoff requires verified restrictions. Otherwise Windows locks.");
        sheet.Commit=()=>
        {
            var item=new Category(c?.Id??(other.Checked?"other":Key()),name.Text.Trim(),(int)minutes.Value,Csv(apps.Text),Csv(sites.Text),exempt.Checked);
            SaveChild(Child with {Categories=Replace(Child.Categories,c,item)});
        };
        return sheet;
    }

    private WinControl Groups()
    {
        var table=Ui.List(("Group",140),("Mode",150),("Minutes",85),("Available",100),("Reserved",95),("Members",200));
        Ui.Rows(table,Plan.Pools.Select(p=>
        {
            var remaining=p.Mode=="together"?time.Together:time.Pool;
            if(remaining?.Id!=p.Id)remaining=null;
            return (p.Id,new[]{p.Name,p.Mode switch {"cap"=>"Shared cap","extra"=>"Extra minutes",_=>"Together"},
                p.Minutes.ToString(),remaining!=null?Ui.Minutes(remaining.Remaining):p.Enabled?"—":"Off",
                remaining==null?"—":Ui.Minutes(remaining.Reserved),string.Join(", ",p.Members.Keys.Select(NameOf))});
        }));
        SharedPool Selected()=>Plan.Pools.Single(p=>p.Id==Pick(table));
        var joint=policy.Live?.Joint;
        string detail="One cap or extra pool and one together group per child. Enable each mode in Features.";
        if(joint!=null)
        {
            var group=(joint.Host==id?time:control.Detail(joint.Host).Time).Group;
            detail=NameOf(joint.Host)+" hosts · "+string.Join(", ",joint.Members.Select(NameOf))+" · "+
                (joint.Personal?"Personal time for each child":"Joint allowance")+" · "+
                (group==null?"Ending":Ui.Minutes(group.Remaining)+" left")+
                " · Approved until "+device.LocalTime(joint.Until).ToString("t");
        }
        if(time.Together is {} stats && (stats.Hosted!=0 || stats.Joined!=0))
            detail+=Environment.NewLine+"Today · Hosted "+Ui.Minutes(stats.Hosted)+" · Joined "+Ui.Minutes(stats.Joined);
        var description=Ui.Text(detail);
        description.MaximumSize=new(670,0);
        return Ui.Stack(1,description,table,Ui.Row(Act("New group",()=>Open(EditGroup()),true),
            Act("Edit",()=>Open(EditGroup(Selected()))),Act("Delete",()=>
            {
                var p=Selected();
                if(Confirm("End group "+p.Name+"?"))SavePlan(Plan with {Pools=Plan.Pools.Where(v=>v!=p).ToArray()});
            }),joint==null?Act("Start together",()=>Open(StartTogether())):
                Act("End together",()=>Save(new(policy.Revision,"endJoint",Key:joint.Id),joint.Host))));
    }
    internal FamilySheet EditGroup(SharedPool? pool=null)
    {
        var sheet=new FamilySheet("Shared time group");
        var name=sheet.Entry("Group name",pool?.Name,"Family time",40);
        string[] modes=["cap","extra","together"];
        var selection=sheet.Choose("Mode",["Shared daily cap","Shared extra time","Together session"],Array.IndexOf(modes,pool?.Mode));
        var minutes=sheet.Minutes("Group minutes",pool?.Minutes??120);
        var enabled=sheet.Check("Enabled",pool?.Enabled??true);
        sheet.Hint("Cap reservations are used first. Reduce a reservation to release spare minutes.");
        var items=device.Children.Select(c=>
        {
            var member=sheet.Check(c.Name,pool?.Members.ContainsKey(c.Id)??true);
            var reserve=sheet.Minutes("Reserved for "+c.Name,pool?.Members.GetValueOrDefault(c.Id)??0);
            void Sync()=>reserve.Enabled=member.Checked && selection.SelectedIndex==0;
            selection.SelectedIndexChanged+=(_,_)=>Sync();
            member.CheckedChanged+=(_,_)=>Sync();Sync();
            return (c.Id,member,reserve);
        }).ToArray();
        sheet.Commit=()=>
        {
            var members=items.Where(m=>m.member.Checked).ToDictionary(m=>m.Id,m=>m.reserve.Enabled?(int)m.reserve.Value:0);
            var next=new SharedPool(pool?.Id??Key(),name.Text.Trim(),modes[selection.SelectedIndex],(int)minutes.Value,members,enabled.Checked);
            SavePlan(Plan with {Pools=Replace(Plan.Pools,pool,next)});
        };
        return sheet;
    }
    internal FamilySheet StartTogether()
    {
        var pool=Plan.Pool(id,true)??throw new InvalidDataException("Create a together group for this child first.");
        var sheet=new FamilySheet("Start together","Approve session");
        sheet.Hint(NameOf(id)+" hosts. Everyone’s access restrictions apply.",true);
        var others=pool.Members.Keys.Where(k=>k!=id && BudgetEngine.CanJoin(policy,id,k)).ToDictionary(k=>k,k=>sheet.Check(NameOf(k),true));
        if(others.Count==0)sheet.Hint("No eligible siblings. Check activity, group membership and website history.");
        var mins=sheet.Minutes("Duration in minutes",30,1);
        var personal=sheet.Check("Use personal time for each participant");
        sheet.Hint("Leave unchecked to charge only the joint allowance.");
        sheet.Commit=()=>Save(new(policy.Revision,"joint",Members:others.Where(k=>k.Value.Checked).Select(k=>k.Key).ToArray(),
            Minutes:(int)mins.Value,Personal:personal.Checked));
        return sheet;
    }
    private WinControl Switches()
    {
        string[] labels=["Named profiles","Weekly schedule","Vacation dates","Category budgets","Exemptions","Shared cap or extra time",
            "Together sessions","Parent messages","Wish list","Switch user","Detailed timeline","Weekly digest","Request profiles",
            "Request activity time","Request together sessions","Request explanations","Rule simulator","Explain restrictions"];
        bool[] saved=[On.Profiles,On.Schedule,On.Vacation,On.Budgets,On.Exemptions,On.Shared,On.Together,On.Messages,On.Wishlist,
            On.SwitchUser,On.Timeline,On.Digest,On.AskProfile,On.AskCategory,On.AskTogether,On.Explanations,On.Simulator,On.Reasons];
        var list=new TableLayoutPanel{ColumnCount=2,AutoScroll=true,Dock=DockStyle.Fill,BackColor=Color.White};
        list.ColumnStyles.Add(new(SizeType.Percent,50));list.ColumnStyles.Add(new(SizeType.Percent,50));
        var boxes=labels.Select((name,i)=>new CheckBox{Text=name,AutoSize=true,Checked=saved[i],Margin=new Padding(8,10,5,10)}).ToArray();
        list.Controls.AddRange(boxes);
        var undo=new CheckBox{Text="Save settings for undo · All children",Checked=Plan.Undo,AutoSize=true};
        bool Read(int index)=>boxes[index].Checked;
        return Ui.Stack(1,Ui.Text("Disabled tools keep their settings. Activity already recorded stays on the PC."),list,
            Ui.Row(undo,Act("Save features",()=>
            {
                var flags=new Features(Read(0),Read(1),Read(2),Read(3),Read(4),Read(5),Read(6),Read(7),Read(8),Read(9),
                    Read(10),Read(11),Read(12),Read(13),Read(14),Read(15),Read(16),Read(17));
                SavePlan(WithChild(Child with {Features=flags}) with {Undo=undo.Checked});
            },true)));
    }
}
