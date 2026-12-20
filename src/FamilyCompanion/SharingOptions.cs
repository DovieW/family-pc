namespace FamilyCompanion;

internal sealed class SharingOptions : Form
{
    internal string SelectedMode { get; private set; }

    internal SharingOptions(string name,string current)
    {
        SelectedMode=current;
        Ui.Window(this,"Live View access",new Size(636,418));
        MinimumSize=new Size(550,405);
        ClientSize=new Size(636,418);
        var paper=new Paper();
        var list=new TableLayoutPanel { RowCount=7,ColumnCount=1,Dock=DockStyle.Fill,AutoScroll=true,Margin=Padding.Empty };
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        void Choice(int row,string mode,string title,string text)
        {
            var radio=new RadioButton { Text=title,Checked=current==mode,AutoSize=true,Font=Ui.Face(11,true),
                ForeColor=Ui.Ink,Margin=new Padding(4,9,4,0),AccessibleDescription=text };
            radio.CheckedChanged+=(_,_)=>{ if (radio.Checked) SelectedMode=mode; };
            var detail=Ui.Text(text,9);
            detail.ForeColor=Ui.Muted;
            detail.Anchor=AnchorStyles.Left|AnchorStyles.Top;
            detail.Margin=new Padding(25,1,4,9);
            list.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            list.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            list.Controls.Add(radio,0,row);
            list.Controls.Add(detail,0,row+1);
        }
        Choice(0,"signin","Once per sign-in","The child chooses a display. You can return until they stop, lock or switch accounts.");
        Choice(2,"ask","Ask every time","Each visit needs permission on the PC.");
        Choice(4,"off","Off","End any current visit and turn off screen sharing for this account.");
        list.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        paper.Controls.Add(list);
        var cancel=Ui.Button("Cancel",()=>DialogResult=DialogResult.Cancel);
        var save=Ui.Button("Save access",()=>DialogResult=DialogResult.OK,true);
        var actions=Ui.Row(save,cancel);
        actions.FlowDirection=FlowDirection.RightToLeft;
        Controls.Add(Ui.Stack(2,Ui.Text("Live View for "+name,17,true),
            Ui.Text("Windows shows a sharing indicator and a Stop button during every visit.",9),paper,actions));
        CancelButton=cancel;
        AcceptButton=save;
    }
}
