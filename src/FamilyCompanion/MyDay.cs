using FamilyPC;
using System.Runtime.InteropServices;

namespace FamilyCompanion;

internal sealed partial class ChildPanel
{
    private readonly Button myDay=new SoftButton{Text="My day",Glyph="time",Primary=true};
    private readonly Button handoff=new SoftButton{Text="Switch user",Glyph="lock"};
    private readonly Label upcoming=Ui.Text("",10,true);
    private readonly Panel familyBar=new(){Dock=DockStyle.Fill,Margin=Padding.Empty};
    private MyFamily? family;
    private MyDay? dayBoard;
    internal event Action<string,string?,string?>? FamilySend;
    [DllImport("user32.dll",SetLastError=true)]
    private static extern bool LockWorkStation();

    private void FamilyBar()
    {
        var row=Grid(3,0);
        row.ColumnStyles[0].SizeType=row.ColumnStyles[1].SizeType=SizeType.AutoSize;
        upcoming.AutoSize=false;
        upcoming.AutoEllipsis=true;
        upcoming.Dock=DockStyle.Fill;
        upcoming.TextAlign=ContentAlignment.MiddleLeft;
        row.Controls.Add(myDay,0,0);
        row.Controls.Add(handoff,1,0);
        row.Controls.Add(upcoming,2,0);
        familyBar.Controls.Add(row);
        myDay.Click+=(_,_)=>OpenDay();
        handoff.Click+=(_,_)=>
        {
            if(family?.Features.SwitchUser!=true)return;
            sharing?.Close();
            if(!LockWorkStation())Feedback("Press Windows + L to switch user.");
        };
        main.RowStyles[3].SizeType=SizeType.Absolute;
        main.RowStyles[3].Height=0;
        familyBar.Visible=false;
        main.Controls.Add(familyBar,0,3);
    }
    private void OpenDay()
    {
        if(family==null || dayBoard!=null)return;
        using var day=new MyDay(family,(kind,value,why)=>FamilySend?.Invoke(kind,value,why));
        dayBoard=day;
        try{day.ShowDialog(this);}
        finally{dayBoard=null;}
    }
    private bool Allowed(string request)=>family==null?options.CanAsk(request):family.CanAsk.Contains(request);

    private void ShowFamily(MyFamily? next)
    {
        var old=family;
        family=next;
        var f=next?.Features;
        bool visible=f!=null && (f.Profiles || f.Budgets || f.Together || f.Shared || f.Wishlist || f.Messages || f.SwitchUser || f.Reasons);
        if(!visible)
        {
            main.RowStyles[3].Height=0;
            familyBar.Visible=false;
            dayBoard?.Close();
        }
        else
        {
            if(old?.Features!=f)
            {
                main.RowStyles[3].Height=Ui.Px(this,52);
                familyBar.Visible=true;
                handoff.Visible=f!.SwitchUser;
                MinimumSize=new(Ui.Px(this,790),Ui.Px(this,700));
                if(Height<Ui.Px(this,750))Height=Ui.Px(this,750);
                Width=Math.Max(Width,Ui.Px(this,935));
                if(old!=null)dayBoard?.Close();
            }
            var count=next!.Messages.Count(m=>m.Read==null);
            myDay.Text=count==0?"My day":"My day · "+count+" new";
            upcoming.Text=next.Time.Profile+(next.Time.Next is {} change?"    ·    Next is "+MyDay.Describe(change):"");
            dayBoard?.UpdateView(next);
        }
        if(old?.CanAsk.SequenceEqual(next?.CanAsk??[])!=true && (old!=null||next!=null))SetOptions(options);
    }

    private void SendStandard(string action,string value)
    {
        if(family?.Features.Explanations!=true){Send?.Invoke(action,value);return;}
        using var form=new FamilySheet("Tell your parent why","Send request",700,400);
        form.Hint("You can also leave this empty.");
        var reason=form.Entry("Why would you like this?",max:200);
        if(form.ShowDialog(this)==DialogResult.OK)FamilySend?.Invoke(action,value,reason.Text);
        else Feedback("Request canceled.");
    }
}

internal sealed class MyDay : Form
{
    internal static string Describe(Transition change)
    {
        var local=change.At.LocalDateTime;
        var date=local.Date==DateTime.Today?"":" on "+local.ToString("d");
        return change.Name+date+" at "+local.ToString("t");
    }
    private readonly TimeBanner banner=new(){MinimumSize=new(140,138)};
    private readonly Sections tabs=new();
    private readonly ChildList budgets=new("My time budgets"),messages=new("Messages"),wishlist=new("Wish list");
    private readonly Label status=Ui.Text("",10,true);
    private readonly Label reason=Ui.Text("",10);
    private readonly Label togetherTitle=Ui.Text("",15,true),togetherDetail=Ui.Text("",10);
    private readonly Action compose;
    private readonly TextBox note=new(){PlaceholderText="Why do you need this? (optional)",Width=355,MaxLength=200,AccessibleName="Optional reason"};
    private readonly ComboBox profiles=new(){Width=215,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Choose a profile"};
    private readonly CheckedListBox siblings=new(){CheckOnClick=true,IntegralHeight=false,Dock=DockStyle.Fill,
        MinimumSize=new(230,65),BorderStyle=BorderStyle.None,ForeColor=Ui.Ink,Font=Ui.Face(12,true),AccessibleName="Who is joining?"};
    private readonly Label letterBody=Ui.Text("",11);
    private readonly Button askProfile,askMinutes,askTogether;
    private readonly Action<string,string?,string?> send;
    private MyFamily current;
    internal void SelectPage(int n)=>tabs.SelectedIndex=n;
    internal MyDay(MyFamily model,Action<string,string?,string?> dispatch)
    {
        current=model;
        send=dispatch;
        Ui.Window(this,"Family PC · My day",new(900,720));
        MinimumSize=new(750,650);
        var f=model.Features;
        var pages=new List<Panel>();
        profiles.Items.AddRange(model.Profiles.Select(v=>v.Name).ToArray());
        if(profiles.Items.Count>0)
            profiles.SelectedIndex=Math.Max(0,Array.FindIndex(model.Profiles,p=>p.Name!=model.Time.Profile));
        siblings.Items.AddRange(model.Siblings.Select(v=>v.Name).ToArray());
        askProfile=Ui.Button("Ask to switch",()=>
        {
            if(profiles.SelectedIndex>=0)Ask("profile",current.Profiles[profiles.SelectedIndex].Id);
        },true);
        askMinutes=Ui.Button("Ask for more",()=>
        {
            if(SelectedBudget() is {Remaining:not null} selected)Ask("category",selected.Id);
            else Feedback("Select a timed activity first.");
        },true);
        budgets.SelectedIndexChanged+=(_,_)=>UpdateRequest();
        askTogether=Ui.Button("Ask to use together",()=>
        {
            var ids=siblings.CheckedIndices.Cast<int>().Select(i=>current.Siblings[i].Id).ToArray();
            if(ids.Length==0){Feedback("Choose who will join you.");return;}
            Ask("together",string.Join(',',ids));
        },true);
        reason.MaximumSize=new(690,0);
        var profileRow=Ui.Row(profiles,askProfile);
        profileRow.Visible=f.Profiles && f.AskProfile;
        pages.Add(Ui.Page("My budgets",Ui.Stack(1,reason,budgets,Ui.Row(askMinutes,profileRow))));
        togetherTitle.MaximumSize=togetherDetail.MaximumSize=new(650,0);
        if(f.Together)pages.Add(Ui.Page("Together",Ui.Stack(2,togetherTitle,togetherDetail,siblings,Ui.Row(askTogether))));
        if(f.Messages)
        {
            letterBody.MaximumSize=new(660,0);
            void Display()
            {
                var letter=SelectedLetter();
                letterBody.Text=letter?.Body??"Select a message to read it.";
            }
            messages.SelectedIndexChanged+=(_,_)=>Display();
            pages.Add(Ui.Page("Messages",Ui.Stack(0,messages,letterBody,Ui.Row(Ui.Button("Mark as read",()=>
            {
                if(SelectedLetter() is {} letter)send("read",letter.Id.ToString(),null);
            },true)))));
        }
        if(f.Wishlist)
        {
            var type=new ComboBox{Width=126,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Wish type"};
            type.Items.AddRange(["Website","App","Game"]);type.SelectedIndex=0;
            var name=new TextBox{PlaceholderText="What would you like?",Width=220,MaxLength=253,AccessibleName="Wish name"};
            type.SelectedIndexChanged+=(_,_)=>name.MaxLength=type.SelectedIndex==0?253:60;
            pages.Add(Ui.Page("Wish list",Ui.Stack(1,Ui.Text("Save ideas for later. This won’t send a permission request."),wishlist,
                Ui.Row(type,Ui.Text("Name"),name,Ui.Button("Save wish",()=>
                {
                    if(string.IsNullOrWhiteSpace(name.Text)){Feedback("Add a name first.");return;}
                    send(new[]{"wish-site","wish-app","wish-game"}[type.SelectedIndex],name.Text.Trim(),null);
                },true),Ui.Button("Remove",()=>
                {
                    if(wishlist.SelectedItem is ChildRow row && row.Key!="empty")send("unwish",row.Key,null);
                })))));
        }
        tabs.AddPages([..pages]);
        var noteRow=Ui.Row(Ui.Text("Optional reason"),note);
        void Compose()
        {
            noteRow.Visible=f.Explanations && (tabs.SelectedIndex==0 && (f.AskCategory || f.AskProfile) ||
                tabs.SelectedIndex==1 && f.Together && f.AskTogether && current.Time.Session==null);
        }
        compose=Compose;
        tabs.SelectedIndexChanged+=(_,_)=>{status.Text="";Compose();};
        Compose();
        var close=Ui.Button("Back to My Time",Close);
        CancelButton=close;
        status.MaximumSize=new(660,0);
        Controls.Add(Ui.Stack(1,banner,tabs,Ui.Row(close,noteRow),status));
        UpdateView(model);
    }

    private CategoryTime? SelectedBudget()=>budgets.SelectedItem is ChildRow row?
        current.Time.Categories.FirstOrDefault(c=>c.Id==row.Key):null;
    private void UpdateRequest()
    {
        askMinutes.Enabled=current.CanAsk.Contains("category") && SelectedBudget()?.Remaining!=null;
    }
    private Letter? SelectedLetter()=>current.Messages.FirstOrDefault(l=>l.Id.ToString()==(messages.SelectedItem as ChildRow)?.Key);
    internal void Feedback(string message)
    {
        status.Text=message;
        if(message==History.RequestSent)note.Clear();
    }
    private void Ask(string kind,string value)
    {
        if(!current.CanAsk.Contains(kind)){Feedback("This request is turned off.");return;}
        send(kind,value,note.Text);
    }
    internal void UpdateView(MyFamily model)
    {
        if(!model.Profiles.SequenceEqual(current.Profiles) || !model.Siblings.SequenceEqual(current.Siblings))
        {Close();return;}
        current=model;
        var t=model.Time;
        var next=t.Next==null?"Your current profile":"Next · "+Describe(t.Next);
        var watching=t.Group;
        if(watching!=null)next=Ui.Minutes(watching.Remaining)+" left together · "+
            (watching.Personal?"Each person’s time":"Joint allowance");
        banner.Set("My day",t.Profile,next,t.Session==null?t.Source:"Together",-1);
        reason.Text=model.Features.Reasons?t.Explanation:"Daily totals follow you across profiles.";
        var rows=t.Categories.Select(c=>new ChildRow(c.Id,"time",c.Name,
            Ui.Minutes(c.Used)+" used"+(c.Exempt?" · Exempt from regular time":""),
            c.Remaining==null?"Unlimited":c.Minutes==0?"Blocked":Ui.Minutes(c.Remaining.Value)+" left",c.Remaining==0)).ToList();
        if(t.Pool is {} pool)rows.Add(new("group:pool","time",pool.Name,Ui.Minutes(pool.Reserved)+" reserved · "+Ui.Minutes(pool.Flexible)+" flexible",
            Ui.Minutes(pool.Remaining)+" left"));
        if(t.Together is {} joint)rows.Add(new("group:joint","message",joint.Name,"Time to use together",Ui.Minutes(joint.Remaining)+" left"));
        if(rows.Count==0)rows.Add(new("empty","time","Regular time","Check My Time for today’s hours.",""));
        budgets.ShowRows(rows);
        if(budgets.SelectedIndex<0 && model.CanAsk.Contains("category"))
            budgets.SelectedIndex=Array.FindIndex(t.Categories,c=>c.Remaining!=null);
        askProfile.Enabled=model.CanAsk.Contains("profile") && profiles.Items.Count>0;
        if(model.Features.Together)
        {
            if(watching!=null)
            {
                var names=model.Siblings.Where(s=>watching.Members.Contains(s.Id)).Select(s=>s.Name);
                togetherTitle.Text="Watching with "+string.Join(", ",names);
                togetherDetail.Text=(watching.Personal?"Everyone uses their own time.":"You’re sharing one allowance.")+
                    " Everyone’s rules apply. Save your work before Together ends.";
            }
            else
            {
                togetherTitle.Text="Who’s watching with you?";
                togetherDetail.Text=model.Siblings.Length>0?
                    "Choose one or more names. A parent chooses how to count time. Everyone’s rules apply.":
                    "Ask a parent to add a sibling to your group.";
            }
            if(watching!=null || !siblings.Enabled)
                for(int i=0;i<model.Siblings.Length;i++)
                {
                    bool included=watching?.Members.Contains(model.Siblings[i].Id)==true;
                    if(siblings.GetItemChecked(i)!=included)siblings.SetItemChecked(i,included);
                }
            siblings.Enabled=watching==null;
            askTogether.Visible=model.Features.AskTogether && t.Session==null;
            askTogether.Enabled=model.CanAsk.Contains("together") && siblings.Items.Count>0 && t.Session==null;
            compose();
        }
        askMinutes.Visible=model.Features.AskCategory && model.Features.Budgets;
        UpdateRequest();
        messages.ShowRows(model.Messages.Length==0?[new("empty","message","No messages yet","New notes will appear here.","")]:
            model.Messages.Select(m=>new ChildRow(m.Id.ToString(),"message",m.Author,m.Body,m.Read==null?"New":"Read")));
        wishlist.ShowRows(model.Wishlist.Length==0?[new("empty","app","My wish list","Save a new idea below.","")]:
            model.Wishlist.Select(w=>new ChildRow(w.Id.ToString(),w.Kind=="site"?"site":"app",w.Name,w.Kind,"Saved")));
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing)
        {
            if(messages.Parent==null)messages.Dispose();
            if(wishlist.Parent==null)wishlist.Dispose();
            if(letterBody.Parent==null)letterBody.Dispose();
            if(siblings.Parent==null)siblings.Dispose();
            if(togetherTitle.Parent==null)togetherTitle.Dispose();
            if(togetherDetail.Parent==null)togetherDetail.Dispose();
            if(askTogether?.Parent==null)askTogether?.Dispose();
        }
        base.Dispose(disposing);
    }
}
