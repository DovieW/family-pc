namespace FamilyCompanion;

// The tab strip uses real buttons so keyboard focus, high contrast and
// assistive technology continue to work with the custom presentation.
internal sealed class Sections : TableLayoutPanel
{
    private readonly TableLayoutPanel strip = new() { Dock=DockStyle.Fill, Margin=Padding.Empty, RowCount=1 };
    private readonly Paper stage = new() { Padding=new Padding(14,12,14,10), Margin=new Padding(0,10,0,0) };
    private readonly List<SoftButton> buttons = new();
    private int selected=-1;
    internal Panel[] Pages { get; private set; } = [];
    internal event EventHandler? SelectedIndexChanged;
    [System.ComponentModel.DefaultValue(-1)]
    internal int SelectedIndex
    {
        get=>selected;
        set
        {
            if (value==selected || value<0 || value>=Pages.Length) return;
            if (selected>=0) Pages[selected].Visible=buttons[selected].Active=false;
            selected=value;
            Pages[value].Visible=buttons[value].Active=true;
            Pages[value].BringToFront();
            SelectedIndexChanged?.Invoke(this,EventArgs.Empty);
        }
    }
    public Sections()
    {
        Dock=DockStyle.Fill;
        Margin=Padding.Empty;
        RowCount=2;
        ColumnCount=1;
        RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        RowStyles.Add(new RowStyle(SizeType.Percent,100));
        Controls.Add(strip,0,0);
        Controls.Add(stage,0,1);
    }
    internal void AddPages(Panel[] pages)
    {
        Pages=pages;
        strip.ColumnCount=pages.Length;
        for(int i=0;i<pages.Length;i++)
        {
            int n=i;
            var page=pages[i];
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,i is 1 or 6 ? 17:13));
            var b=new SoftButton { AutoSize=false, Dock=DockStyle.Fill, Text=page.Text, Margin=new Padding(2,0,2,0), Subtle=true };
            b.Click+=(_,_)=>SelectedIndex=n;
            buttons.Add(b);
            page.TextChanged+=(_,_)=>b.Text=page.Text;
            stage.Controls.Add(page);
            page.Visible=false;
            strip.Controls.Add(b,i,0);
        }
        SelectedIndex=0;
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if ((keyData & (Keys.Control | Keys.KeyCode))==(Keys.Control|Keys.Tab))
        {
            int delta=(keyData & Keys.Shift)!=0 ? -1:1;
            SelectedIndex=(SelectedIndex+delta+Pages.Length)%Pages.Length;
            buttons[SelectedIndex].Focus();
            return true;
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }
}

internal sealed class AdminTable : ListView
{
    private readonly ImageList spacing=new();
    private readonly int[] weights;
    private bool sizing;

    public AdminTable((string Title,int Width)[] headings)
    {
        Dock=DockStyle.Fill;
        View=View.Details;
        FullRowSelect=true;
        HideSelection=false;
        MultiSelect=false;
        HeaderStyle=ColumnHeaderStyle.Nonclickable;
        BorderStyle=BorderStyle.None;
        OwnerDraw=true;
        DoubleBuffered=true;
        BackColor=Color.White;
        ForeColor=Ui.Ink;
        Font=Ui.Face(11);
        AccessibleName=headings[0].Title+" list";
        weights=headings.Select(h=>h.Width).ToArray();
        foreach(var (name,width) in headings) Columns.Add(name,width);
        spacing.ImageSize=new Size(1,Ui.Px(this,39));
        SmallImageList=spacing;
        ShowItemToolTips=true;
        DrawColumnHeader+=(_,e)=>{
            using var brush=new SolidBrush(Color.FromArgb(235,243,237));
            e.Graphics.FillRectangle(brush,e.Bounds);
            PaintText.Draw(e.Graphics,e.Header?.Text??"",Ui.Face(9,true),Ui.Muted,
                Rectangle.Inflate(e.Bounds,-Ui.Px(this,8),0));
        };
        DrawItem+=(_,e)=>{ if (View!=View.Details) e.DrawDefault=true; };
        DrawSubItem+=(_,e)=>{
            var rect=e.Bounds;
            if (e.ColumnIndex==0) rect.Width=Columns[0].Width;
            var title=e.SubItem?.Text??"";
            bool warn=title.StartsWith("Check ·") || title is "Blocked" or "Paused" or "Declined" or "Pending" or "Outside hours";
            var shade=e.Item?.Selected==true ? Ui.Mint : e.ItemIndex%2==1 ? Color.FromArgb(249,251,248) : Color.White;
            using var brush=new SolidBrush(shade);
            e.Graphics.FillRectangle(brush,rect);
            var color=warn ? Ui.Rust : e.ColumnIndex==0 ? Ui.Ink : Ui.Muted;
            PaintText.Draw(e.Graphics,title,Ui.Face(9.5f,e.ColumnIndex==0 || warn),color,
                Rectangle.Inflate(rect,-Ui.Px(this,8),0));
            if (e.Item?.Focused==true && Focused && ShowFocusCues && e.ColumnIndex==0)
                ControlPaint.DrawFocusRectangle(e.Graphics,rect);
        };
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        spacing.ImageSize=new Size(1,Ui.Px(this,39));
        FitColumns();
    }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e);FitColumns(); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e);FitColumns(); }
    private void FitColumns()
    {
        if (sizing || !IsHandleCreated || ClientSize.Width<200 || weights==null || Columns.Count!=weights.Length) return;
        sizing=true;
        try
        {
            int sum=weights.Sum(), width=ClientSize.Width-SystemInformation.VerticalScrollBarWidth-2;
            for(int i=0;i<weights.Length;i++)
            {
                int target=Math.Max(Ui.Px(this,66),width*weights[i]/sum);
                if(Columns[i].Width!=target) Columns[i].Width=target;
            }
        }
        finally { sizing=false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { SmallImageList=null; spacing.Dispose(); }
        base.Dispose(disposing);
    }
}
