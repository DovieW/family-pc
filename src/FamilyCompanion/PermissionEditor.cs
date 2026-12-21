using FamilyPC;

namespace FamilyCompanion;

internal sealed record StorageContext(string Profile,bool? Override,bool DefaultBlocked,bool Together,bool Timer);

internal sealed class PermissionEditor : Form
{
    private readonly ComboBox kind=Pick("Permission",245),duration=Pick("Allow for",195);
    private readonly TextBox target=new(){AccessibleName="Website or program",Width=264,MaxLength=253};
    private readonly TextBox note=new(){AccessibleName="Parent reply",PlaceholderText="Optional reply to this request",MaxLength=200,Dock=DockStyle.Top};
    private readonly NumericUpDown minutes=new(){Minimum=1,Maximum=1440,Value=45,Width=85,AccessibleName="Custom minutes"};
    private readonly Label explanation=Ui.Text("",10),why=Ui.Text("",9);
    private readonly string[] keys;
    private readonly Wish? request;
    private readonly StorageContext? storage;
    private string detail="";
    private readonly bool accept;
    private readonly CheckBox charge=new(){Text="Use personal time for each participant",AutoSize=true};
    private readonly List<string> choices=[];
    internal Change? Result {get;private set;}

    private static ComboBox Pick(string name,int width)=>new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=width,AccessibleName=name};
    internal static string Caption(string mode)=>mode switch
    {
        "site"=>"Website","app"=>"App access","internet"=>"Internet for a program","time"=>"Extra time",
        "profile"=>"Switch profile","category"=>"Activity minutes","together"=>"Together session",
        "hours"=>"Outside scheduled hours","usb"=>"USB drives","chromeRecovery"=>"Chrome recovery",
        "companionRecovery"=>"Dashboard recovery","install"=>"Program installation",_=>mode
    };

    public PermissionEditor(string name,int revision,Wish? wish=null,bool approve=true,string? preset=null,string value="",StorageContext? storage=null)
    {
        request=wish;
        this.storage=storage;
        accept=approve;
        Ui.Window(this,"Family PC · Permission",new(670,390));
        MinimumSize=new(625,400);
        string heading=storage!=null?"Removable storage · "+name:wish==null?"Give access to "+name:(approve?"Approve for ":"Decline for ")+name;
        keys=storage!=null?["usb"]:wish==null?["site","app","internet","hours","usb","chromeRecovery","companionRecovery"]:[wish.Kind];
        kind.Items.AddRange(keys.Select(Caption).ToArray());
        kind.Enabled=wish==null && storage==null;
        kind.SelectedIndexChanged+=(_,_)=>{target.Clear();Render();};
        duration.SelectedIndexChanged+=(_,_)=>ShowDuration();
        kind.SelectedIndex=Math.Max(0,Array.IndexOf(keys,preset));
        target.Text=wish?.Target??value;
        note.Visible=wish!=null;
        explanation.MaximumSize=new(590,0);
        why.MaximumSize=new(590,0);
        why.ForeColor=Ui.Muted;
        var cancel=Ui.Button("Cancel",()=>DialogResult=DialogResult.Cancel);
        var save=Ui.Button(wish==null?"Save access":approve?"Approve request":"Decline request",()=>
        {
            try {Result=Read(revision);DialogResult=DialogResult.OK;}
            catch(InvalidDataException error){why.ForeColor=Ui.Rust;why.Text=error.Message;}
        },true);
        CancelButton=cancel;AcceptButton=save;
        var body=Ui.Stack(7,Ui.Text(heading,17,true),explanation,Ui.Row(kind,target),Ui.Row(duration,minutes),
            charge,note,why,new Panel(),Ui.Row(save,cancel));
        body.Padding=new(22);
        Controls.Add(body);
    }

    private void ShowDuration()
    {
        if(duration.SelectedIndex<0)return;
        string selection=choices[duration.SelectedIndex];
        minutes.Visible=selection=="custom";
        why.Text=selection switch {
            "permanent" or "block"=>"This changes Everyday. Profile overrides still apply. Use a timer for a temporary exception.",
            "end"=>"The saved profile rule will apply immediately.",
            _=>detail
        };
    }

    private void Render()
    {
        string mode=keys[kind.SelectedIndex];
        bool recovery=mode.EndsWith("Recovery",StringComparison.Ordinal);
        target.Visible=request==null && mode is "site" or "app" or "internet";
        target.PlaceholderText=mode=="site"?"Website, like example.org":"Program name, like chrome";
        choices.Clear();duration.Items.Clear();
        void Add(string value,string title){choices.Add(value);duration.Items.Add(title);}
        if(storage==null || (storage.Override??storage.DefaultBlocked))
        {
            Add("15","15 minutes");Add("30","30 minutes");Add("60","1 hour");
            if(mode!="time")
            {
                Add("custom","Custom minutes");
                if(!recovery && mode is not ("category" or "together"))Add("today","Until midnight");
            }
        }
        if(storage!=null)
        {
            if(storage.Timer)Add("end","End temporary access");
            if(storage.DefaultBlocked)Add("permanent","Allow on Everyday");
            else Add("block","Block on Everyday");
        }
        else if(mode is "site" or "app" or "internet" or "usb")
            Add("permanent",mode=="site"?"Add to approved sites":"Always allow");
        minutes.Maximum=recovery?60:1440;
        duration.SelectedIndex=mode is "time" or "usb"?0:1;
        duration.Visible=accept && mode!="install";
        charge.Visible=accept && mode=="together";
        explanation.Text=request==null?"Choose one exception. Timed permissions expire automatically.":
            request.Description()+(request.Explanation==null?"":" · "+request.Explanation);
        if(storage!=null)
        {
            static string Allows(bool blocked)=>blocked?" blocks storage.":" allows storage.";
            explanation.Text="Everyday"+Allows(storage.DefaultBlocked)+
                (storage.Override is {} blocked?" "+storage.Profile+Allows(blocked):"")+
                (storage.Timer?" A timer is active.":"")+
                (storage.Together?" Everyone in Together must have access.":"");
        }
        detail=!accept?"Your reply will appear in My requests.":mode switch
        {
            "profile"=>"The normal schedule resumes automatically.",
            "category"=>"Extra activity minutes expire at midnight. Regular time stays the same.",
            "together"=>"Leave unchecked to use the joint allowance. Everyone’s restrictions apply.",
            "install"=>"An adult must still review and run the installer on the PC.",
            "internet"=>"Only a locally reviewed executable can receive internet access.",
            "app"=>"Internet access is a separate decision.",
            "hours"=>"Daily limits and manual pauses still apply.",
            "site"=>"Choose a timer to give extra website time. Approved sites still have daily limits.",
            "usb"=>"Windows may require reconnecting the drive.",
            "time"=>"Extra time expires at midnight on the PC.",
            _=>"Use only while repairing the connection. The usual check returns within an hour."
        };
        ShowDuration();
    }

    internal Change Read(int revision)
    {
        string selection=choices[duration.SelectedIndex];
        string mode=keys[kind.SelectedIndex];
        int? length=selection=="custom"?(int)minutes.Value:int.TryParse(selection,out var n)?n:null;
        string? period=length==null?selection:"minutes";
        if(request!=null)
            return new(revision,accept?"approve":"decline",RequestId:request.Id,Personal:charge.Checked,
                Minutes:accept?length:null,Duration:accept?period:null,Note:note.Text.Trim() is ""?null:note.Text.Trim());
        if(mode=="usb")return period switch {
            "permanent"=>new(revision,"usb",Paused:false),
            "block"=>new(revision,"usb",Paused:true),
            "end"=>new(revision,"revoke",Mode:"usb"),
            _=>new(revision,"usb",Minutes:length,Duration:period)
        };
        string key=Grant.Normalize(mode,mode is "app" or "internet" or "site"?target.Text:"");
        if(period=="permanent")return mode switch
        {
            "site"=>new(revision,"addSite",Site:key),
            "app"=>new(revision,"app",App:key),
            _=>new(revision,"internet",Paused:false,App:key)
        };
        return new(revision,"grant",Minutes:length,Mode:mode,Key:key,Duration:period);
    }
}
