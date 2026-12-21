using FamilyPC;
using System.Drawing.Drawing2D;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FamilyCompanion;

internal sealed class OptionSwitch : CheckBox
{
    private readonly string detail;
    public OptionSwitch(SwitchInfo spec,bool value)
    {
        Text=AccessibleName=spec.Title;
        detail=spec.Hint;
        AccessibleDescription=detail;
        UseMnemonic=false;
        Checked=value;
        AutoSize=false;
        Dock=DockStyle.Fill;
        Margin=new Padding(0);
        Cursor=Cursors.Hand;
        DoubleBuffered=true;
        ResizeRedraw=true;
        SetStyle(ControlStyles.UserPaint,true);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        int Px(int size)=>Ui.Px(this,size);
        var g=e.Graphics;
        bool on=Enabled && Checked;
        g.Clear(BackColor);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int left=Px(4), width=Width-Px(72);
        var ink=Enabled ? Ui.Ink : Ui.Muted;
        PaintText.Draw(g,Text,Ui.Face(10,true),ink,new Rectangle(left,Px(3),width,Px(21)));
        TextRenderer.DrawText(g,detail,Ui.Face(9),new Rectangle(left,Px(24),width,Px(34)),Ui.Muted,
            TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        int x=Width-Px(53),y=(Height-Px(24))/2;
        Color track=!Enabled ? Color.FromArgb(185,196,190) : on ? Color.FromArgb(24,116,85) : Ui.Muted;
        if (SystemInformation.HighContrast) track=on ? SystemColors.Highlight : SystemColors.GrayText;
        Art.Shape(g,new Rectangle(x,y,Px(45),Px(24)),Px(12),track);
        using var brush=new SolidBrush(Color.White);
        g.FillEllipse(brush,x+Px(on ? 24 : 3),y+Px(3),Px(18),Px(18));
        if (on) Art.Icon(g,"check",new Rectangle(x+Px(5),y+Px(5),Px(15),Px(15)),Color.White);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-1,-1));
    }
}

internal sealed class OptionsEditor : Form
{
    private readonly Dictionary<string,OptionSwitch> inputs = [];
    private readonly List<SwitchInfo> dependencies = [];
    private readonly NumericUpDown idle = new() { Minimum=1,Maximum=240,Width=75,AccessibleName="Minutes away" };
    private readonly NumericUpDown inactive=new(){ Minimum=1,Maximum=60,Width=68,AccessibleName="Inactivity minutes" };
    private readonly NumericUpDown warning=new(){ Minimum=1,Maximum=60,Width=68,AccessibleName="Warning minutes" };
    private readonly ComboBox mode=new(){ DropDownStyle=ComboBoxStyle.DropDownList,Width=218,AccessibleName="Count time" };
    private static readonly string[] Accounting=["playback","input","unlocked"];
    private readonly CheckBox automatic = new() { Text="Idle lock", AutoSize=true, Font=Ui.Face(10,true),Margin=new Padding(5,6,8,4) };
    private readonly JsonObject saved;
    private readonly bool pc;

    internal OptionsEditor(string name,ChildOptions child,ComputerOptions computer,bool forComputer)
    {
        pc=forComputer;
        saved=(pc?JsonSerializer.SerializeToNode(computer,Files.Json):JsonSerializer.SerializeToNode(child,Files.Json))!.AsObject();
        var groups=pc?OptionsCatalog.Computer:OptionsCatalog.Child;
        string title=pc ? "PC options" : name+"’s controls";
        Ui.Window(this,title,new Size(1020,pc ? 616 : 734));
        MinimumSize=new Size(720,450);
        var body=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=2, RowCount=1, AutoScroll=true, Margin=Padding.Empty };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute,pc?456:1040));
        for(int side=0;side<2;side++)
        {
            var paper=new Paper { Margin=new Padding(side==0?0:6,0,side==0?6:0,0),Padding=new Padding(13,5,13,7) };
            var list=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Margin=Padding.Empty};
            list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            void Place(System.Windows.Forms.Control item,int height)
            {
                int index=list.RowStyles.Count;
                list.RowCount=index+1;
                list.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
                list.Controls.Add(item,0,index);
            }
            if(!pc && side==1)
            {
                mode.Items.AddRange(["Activity and playback","Keyboard and mouse","All unlocked time"]);
                mode.SelectedIndex=Array.IndexOf(Accounting,child.Accounting);
                inactive.Value=child.InactiveMinutes;
                warning.Value=child.WarningMinutes;
                Place(Ui.Text("How time counts",11,true),32);
                Place(Ui.Row(mode),40);
                Place(Ui.Row(inactive,Ui.Text("minutes before idle",9)),39);
                Place(Ui.Row(warning,Ui.Text("minutes of warning",9)),39);
            }
            foreach(var group in new[]{groups[side],groups[pc?side+2:3-side]})
            {
                var label=Ui.Text(group.Title,11,true);
                label.Margin=new Padding(4,0,4,0);
                Place(label,32);
                foreach(var spec in group.Items)
                {
                    var input=new OptionSwitch(spec,saved[spec.Key]!.GetValue<bool>());
                    inputs.Add(spec.Key,input);
                    if (spec.Requires!=null) dependencies.Add(spec);
                    input.CheckedChanged+=(_,_)=>Dependencies();
                    Place(input,59);
                }
            }
            if(!pc && side==0)
            {
                automatic.Checked=child.IdleLockMinutes>0;
                idle.Value=automatic.Checked?child.IdleLockMinutes:child.SavedIdleMinutes;
                idle.Enabled=automatic.Checked;
                automatic.CheckedChanged+=(_,_)=>idle.Enabled=automatic.Checked;
                Place(Ui.Row(automatic,idle,Ui.Text("minutes without input",9)),43);
            }
            paper.Controls.Add(list);
            body.Controls.Add(paper,side,0);
        }
        if(!pc)mode.SelectedIndexChanged+=(_,_)=>Dependencies();
        Dependencies();
        var cancel=Ui.Button("Cancel",()=>DialogResult=DialogResult.Cancel);
        var save=Ui.Button(pc?"Save PC options":"Save controls",()=>DialogResult=DialogResult.OK,true);
        CancelButton=cancel;
        AcceptButton=save;
        var heading=Ui.Text(title,17,true);
        var explanation=Ui.Text(pc?"Health checks read status only. Switching off a check leaves the program running."
            :"Turning a control off keeps its saved rules. Manual pause stays available. Idle lock returns to Windows sign-in.",9);
        explanation.ForeColor=Ui.Muted;
        var actions=Ui.Row(save,cancel);
        actions.FlowDirection=FlowDirection.RightToLeft;
        Controls.Add(Ui.Stack(2,heading,explanation,body,actions));
    }
    private void Dependencies()
    {
        bool On(string? key)
        {
            if(key==null)return true;
            var spec=dependencies.FirstOrDefault(s=>s.Key==key);
            return inputs[key].Checked && (spec==null || On(spec.Requires) && On(spec.AlsoRequires));
        }
        foreach(var spec in dependencies) inputs[spec.Key].Enabled=On(spec.Requires) && On(spec.AlsoRequires);
        if(pc)return;
        mode.Enabled=On("activity");
        inactive.Enabled=mode.Enabled && mode.SelectedIndex!=2;
        warning.Enabled=On("fiveMinuteWarning");
    }
    internal Change Read(int revision)
    {
        foreach(var (name,box) in inputs) saved[name]=box.Checked;
        if (pc) return new Change(revision,"computer",Computer:saved.Deserialize<ComputerOptions>(Files.Json)!);
        saved["savedIdleMinutes"]=(int)idle.Value;
        saved["inactiveMinutes"]=(int)inactive.Value;
        saved["warningMinutes"]=(int)warning.Value;
        saved["accounting"]=Accounting[mode.SelectedIndex];
        saved["idleLockMinutes"]=automatic.Checked?(int)idle.Value:0;
        return new Change(revision,"options",Options:saved.Deserialize<ChildOptions>(Files.Json)!);
    }
}
