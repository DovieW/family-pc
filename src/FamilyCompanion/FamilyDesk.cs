using FamilyPC;
using WinControl=System.Windows.Forms.Control;
using Controller=FamilyPC.Control;

namespace FamilyCompanion;

// Native, keyboard-accessible fields. Editors capture one policy revision and
// fail closed on a concurrent save instead of replacing a newer parent's edits.
internal sealed class FamilySheet : Form
{
    private readonly FlowLayoutPanel body=new(){Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,
        WrapContents=false,AutoScroll=true,BackColor=Color.White,Padding=new(12)};
    private readonly Label status=Ui.Text("",9);
    private readonly FlowLayoutPanel footer=Ui.Row();
    internal FamilySheet(string title,string action="Save",int width=750,int height=610)
    {
        Ui.Window(this,title,new(width,height));
        status.MaximumSize=new(width-75,0);
        status.ForeColor=Ui.Rust;
        var cancel=Ui.Button(action==""?"Close":"Cancel",()=>DialogResult=DialogResult.Cancel);
        CancelButton=cancel;
        if(action!="")
        {
            var save=Ui.Button(action,()=>Run(()=>{Commit?.Invoke();DialogResult=DialogResult.OK;}),true);
            footer.Controls.Add(save);
            AcceptButton=save;
        }
        footer.Controls.Add(cancel);
        Controls.Add(Ui.Stack(1,Ui.Text(title,16,true),body,status,footer));
    }
    internal Action? Commit;
    internal void Run(Action work)
    {
        try{work();}
        catch(StalePolicyException){status.Text="Settings changed. Close and reopen to review the current version.";}
        catch(Exception ex){status.Text=ex.Message;}
    }
    internal void ActionButton(string text,Action work)=>footer.Controls.Add(Ui.Button(text,()=>Run(work)));
    internal void Add(params WinControl[] items)=>body.Controls.AddRange(items);
    internal void Hint(string text,bool strong=false)
    {
        var label=Ui.Text(text,strong?12:9,strong);
        label.MaximumSize=new(ClientSize.Width-100,0);
        if(!strong)label.ForeColor=Ui.Muted;
        Add(label);
    }
    internal T Field<T>(string label,T control) where T:WinControl
    {
        control.AccessibleName=label;
        Add(Ui.Text(label,10,true),control);
        return control;
    }
    internal TextBox Entry(string label,string? value="",string hint="",int max=12000)=>
        Field(label,new TextBox{Text=value??"",Width=550,PlaceholderText=hint,MaxLength=max});
    internal NumericUpDown Minutes(string name,int value,int min=0)=>
        Field(name,new NumericUpDown{Minimum=min,Maximum=1440,Value=value,Width=125});
    internal CheckBox Check(string name,bool value=false)
    {
        var box=new CheckBox{Text=name,Checked=value,AutoSize=true,UseMnemonic=false,MaximumSize=new(540,0),
            Padding=new(4,3,4,3),AccessibleName=name};
        Add(box);
        return box;
    }
    internal ComboBox Choose(string label,IEnumerable<string> names,int selected=0)
    {
        var cb=new ComboBox{Width=400,DropDownStyle=ComboBoxStyle.DropDownList};
        cb.Items.AddRange(names.ToArray());
        if(cb.Items.Count!=0)cb.SelectedIndex=Math.Clamp(selected,0,cb.Items.Count-1);
        return Field(label,cb);
    }
}

internal sealed partial class FamilyDesk : Form
{
    private readonly Files files;
    private readonly Device device;
    private readonly Controller control;
    private readonly string id;
    private readonly Pairings phones;
    private readonly Panel stage=new Paper{Dock=DockStyle.Fill,Padding=new(12)};
    private readonly Label error=Ui.Text("",9);
    private readonly Label caption=Ui.Text("",18,true);
    private readonly Label detail=Ui.Text("",10);
    private readonly List<SoftButton> navigation=[];
    private Policy policy=null!;
    private TimeView time=null!;
    private FamilyPlan Plan=>policy.Plan;
    private ChildPlan Child=>Plan.For(id);
    private Features On=>Child.Features;
    private DateOnly Today=>DateOnly.FromDateTime(device.LocalTime(DateTimeOffset.UtcNow));
    private int page;
    internal static readonly string[] Labels=["Profiles","Schedule","Budgets","Shared time","Access","Messages","Weekly digest","Timeline","Changes","Parents","Features"];
    internal FamilyDesk(Files store,string child)
    {
        files=store;device=files.LoadDevice();id=child;
        phones=new(files,TimeProvider.System);
        control=new(device,files,TimeProvider.System,false);
        Ui.Window(this,"Family PC · Family tools",new(1080,730));
        MinimumSize=new(910,650);
        var left=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        for(int i=0;i<Labels.Length;i++)
        {
            var active=i;
            var b=new SoftButton{Text=Labels[i],Width=157,Height=42,Subtle=true,AutoSize=false,AccessibleName=Labels[i]};
            b.Click+=(_,_)=>ShowPage(active);
            navigation.Add(b);
            left.Controls.Add(b);
        }
        var layout=new TableLayoutPanel{ColumnCount=2,RowCount=1,Dock=DockStyle.Fill};
        layout.ColumnStyles.Add(new(SizeType.Absolute,185));
        layout.ColumnStyles.Add(new(SizeType.Percent,100));
        layout.Controls.Add(left,0,0);layout.Controls.Add(stage,1,0);
        detail.ForeColor=Ui.Muted;
        error.ForeColor=Ui.Rust;error.MaximumSize=new(820,0);
        var close=Ui.Button("Close",Close);
        CancelButton=close;
        Controls.Add(Ui.Stack(2,caption,detail,layout,Ui.Row(close,Ui.Button("Refresh",()=>ShowPage(page)),error)));
        ShowPage(0);
    }

    internal void ShowPage(int index)
    {
        Safe(()=>
        {
            policy=files.LoadPolicy(device);
            time=control.Detail(id).Time;
            page=index;
            error.Text="";
            for(int i=0;i<navigation.Count;i++)navigation[i].Active=i==index;
            caption.Text=NameOf(id)+"   /   "+Labels[index];
            detail.Text=time.Profile+(time.Source==time.Profile?"":"   ·   "+time.Source)+(time.Next==null?"":"   ·   Next is "+time.Next.Name+" at "+device.LocalTime(time.Next.At).ToString("g"))+
                (device.Enforce?"":"   ·   Preview");
            var next=index switch
            {
                0=>Profiles(),1=>Schedule(),2=>Categories(),3=>Groups(),4=>Access(),5=>Messages(),
                6=>Digest(),7=>Timeline(),8=>Changes(),9=>Parents(),_=>Switches()
            };
            stage.SuspendLayout();
            while(stage.Controls.Count>0)stage.Controls[0].Dispose();
            next.BackColor=Color.White;
            stage.Controls.Add(next);
            stage.ResumeLayout(true);
        });
    }

    private void Safe(Action work)
    {
        try {work();}
        catch(StalePolicyException){ShowPage(page);error.Text="Another parent made a change. Review the current settings.";}
        catch(Exception ex){error.Text=ex.Message;}
    }
    private string NameOf(string key)=>device.Children.FirstOrDefault(c=>c.Id==key)?.Name??key;
    private Button Act(string text,Action work,bool primary=false)=>Ui.Button(text,()=>Safe(work),primary);
    private static string Pick(ListView table)=>Ui.Selected(table)??throw new InvalidDataException("Select an item first.");
    private bool Confirm(string text)=>MessageBox.Show(this,text,"Family PC",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes;
    private void Save(Change change,string? target=null)
    {
        control.Apply(target??id,change);
        ShowPage(page);
    }
    private void SavePlan(FamilyPlan plan)=>Save(new(policy.Revision,"family",Family:plan));
    private FamilyPlan WithChild(ChildPlan child)=>Plan with {Children=new(Plan.Children){[id]=child}};
    private void SaveChild(ChildPlan next)=>SavePlan(WithChild(next));
    private static string Key()=>Guid.NewGuid().ToString("N");
    private static string[] Csv(string text)=>text.Split([',','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
        .Select(v=>v.ToLowerInvariant()).ToArray();
    private static int? Optional(string text,int min=0)=>string.IsNullOrWhiteSpace(text)?null:
        int.TryParse(text,out int m) && m>=min && m<=1440?m:throw new InvalidDataException($"Use {min} to 1,440 minutes.");
    private static Dictionary<string,int> Values(string text)
    {
        var result=new Dictionary<string,int>();
        foreach(var raw in Csv(text))
        {
            var kv=raw.Split('=',StringSplitOptions.TrimEntries);
            Guard.That(kv.Length==2 && int.TryParse(kv[1],out _),"Enter name=minutes, separated by commas.");
            result.Add(kv[0],int.Parse(kv[1]));
        }
        return result;
    }
    private static string Written(Dictionary<string,int>? values)=>string.Join(", ",(values??[]).Select(k=>k.Key+"="+k.Value));
    private static string Length(int minutes)=>minutes switch {<0=>"Unlimited",0=>"Blocked",_=>minutes+" min"};
    private static T[] Replace<T>(T[] all,T? old,T next) where T:class=>
        old==null?[..all,next]:all.Select(v=>ReferenceEquals(v,old)?next:v).ToArray();
    private WinControl Disabled(string label)=>Ui.Stack(1,Ui.Text(label+" is off.",15,true),new Panel(),Act("Family features",()=>ShowPage(10),true));
    private string Stamp(long seconds)=>device.LocalTime(DateTimeOffset.FromUnixTimeSeconds(seconds)).ToString("g");
    private void Open(FamilySheet dialog){using(dialog)dialog.ShowDialog(this);}

    private WinControl Profiles()
    {
        var table=Ui.List(("Profile",180),("Daily time",130),("Hours",192),("Status",180));
        Ui.Rows(table,Child.Profiles.Select(p=>(p.Id,new[]{p.Name,p.Minutes is int m?Length(m):"Everyday",
            p.Windows==null?"Everyday":new DayPlan(0,p.Windows).Describe(),time.Profile==p.Name?"Active · "+time.Source:"Saved"})));
        Profile Selected()=>Child.Profiles.Single(p=>p.Id==Pick(table));
        var minutes=new NumericUpDown{Minimum=1,Maximum=1440,Value=30,Width=80,AccessibleName="Temporary minutes"};
        table.DoubleClick+=(_,_)=>Safe(()=>Open(EditProfile(Selected())));
        return Ui.Stack(1,Ui.Text(On.Profiles?"Unchecked settings follow Everyday.":"Profiles are off. Edit here and enable in Features."),
            table,Ui.Row(Act("New profile",()=>Open(EditProfile()),true),Act("Edit",()=>Open(EditProfile(Selected()))),
                Act("Duplicate",()=>Open(EditProfile(Selected(),true))),Act("Delete",()=>
                {
                    var p=Selected();
                    if(Confirm("Delete "+p.Name+" and its schedule?"))
                        SaveChild(Child with {Profiles=Child.Profiles.Where(v=>v!=p).ToArray(),Schedule=Child.Schedule.Where(s=>s.Profile!=p.Id).ToArray()});
                })),
            Ui.Row(minutes,Act("Activate for minutes",()=>Save(new(policy.Revision,"activate",Minutes:(int)minutes.Value,Key:Selected().Id))),
                Act("Until midnight",()=>Save(new(policy.Revision,"activate",Duration:"today",Key:Selected().Id))),
                Act("Resume schedule",()=>Save(new(policy.Revision,"activate",Key:"")))));
    }

    internal FamilySheet EditProfile(Profile? original=null,bool copy=false)
    {
        var editor=new FamilySheet(original==null?"New profile":"Edit profile");
        var key=copy||original==null?Key():original.Id;
        var name=editor.Entry("Profile name",original?.Name+(copy?" copy":""),"Homework",40);
        editor.Hint("Blank minutes follow Everyday. A checked list replaces the corresponding Everyday list.");
        var minutes=editor.Entry("Daily minutes",original?.Minutes?.ToString(),"Everyday");
        var web=editor.Choose("Website policy",["Everyday","Approved only","Allow except blocked"],
            original?.WebMode switch {"approved"=>1,"blocked"=>2,_=>0});
        ComboBox Flag(string label,bool? flag)=>editor.Choose(label,["Everyday","On","Off"],flag==null?0:flag.Value?1:2);
        bool? Read(ComboBox flag)=>flag.SelectedIndex switch {1=>true,2=>false,_=>null};
        var usb=Flag("Block USB drives",original?.BlockStorage);
        var ask=Flag("Requests",original?.Requests);
        Func<string?> Override(string label,string? value,string hint)
        {
            var box=editor.Check("Override "+label,value!=null);
            var text=new TextBox{Text=value??"",PlaceholderText=hint,Width=560,AccessibleName=label,Enabled=box.Checked};
            box.CheckedChanged+=(_,_)=>text.Enabled=box.Checked;
            editor.Add(text);
            return ()=>box.Checked?text.Text:null;
        }
        var hours=Override("hours",original?.Windows==null?null:string.Join(", ",original.Windows.Select(w=>w.Start+"-"+w.End)),"14:00-16:00, 17:30-19:00");
        Func<string[]?> List(string label,string[]? values,string example)
        {
            var text=Override(label,values==null?null:string.Join(", ",values),example);
            return ()=>text() is {} s?Csv(s):null;
        }
        var approved=List("approved sites",original?.Sites,"typing.com, library.example");
        var blocked=List("blocked sites",original?.BlockedSites,"games.example");
        var internet=List("internet applications",original?.InternetApps,"chrome, learn");
        var kinds=List("request types",original?.RequestKinds,string.Join(", ",ChildPlan.Requests));
        var apps=Override("app limits",original?.Apps==null?null:Written(original.Apps),"paint=20, game=0");
        var sites=Override("site limits",original?.SiteLimits==null?null:Written(original.SiteLimits),"typing.com=25");
        editor.Hint("Category minutes · Leave blank to inherit, −1 for unlimited or 0 to block.",true);
        var categories=Child.Categories.ToDictionary(c=>c.Id,c=>editor.Entry(c.Name,original?.Limits?.TryGetValue(c.Id,out int n)==true?n.ToString():"",Length(c.Minutes)));
        FamilyPlan Draft()
        {
            var windows=hours() is {} value?Csv(value).Select(item=>
            {
                var parts=item.Split('-',StringSplitOptions.TrimEntries);
                Guard.That(parts.Length==2,"Use hours like 14:00-16:00.");
                return new TimeWindow(parts[0],parts[1]);
            }).ToArray():null;
            var profile=new Profile(key,name.Text.Trim(),Optional(minutes.Text),windows,
                web.SelectedIndex switch{1=>"approved",2=>"blocked",_=>null},approved(),blocked(),apps() is {} a?Values(a):null,
                internet(),Read(usb),Read(ask),categories.Where(v=>v.Value.Text.Trim()!="").ToDictionary(v=>v.Key,v=>Optional(v.Value.Text,-1)!.Value),
                sites() is {} s?Values(s):null,kinds());
            return WithChild(Child with {Profiles=Replace(Child.Profiles,copy?null:original,profile)});
        }
        if(On.Simulator)editor.ActionButton("Test draft",()=>{using var dialog=Simulator(Draft(),key);dialog.ShowDialog(editor);});
        editor.Commit=()=>SavePlan(Draft());
        return editor;
    }
}
