using System.Drawing.Drawing2D;

namespace FamilyCompanion;

internal static class PaintText
{
    public static void Draw(Graphics g, string text, Font face, Color color, Rectangle rect,
        TextFormatFlags alignment = TextFormatFlags.Left)
    {
        if (rect.Width<=0 || rect.Height<=0) return;
        var old=g.TextRenderingHint;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var style=new StringFormat(StringFormat.GenericTypographic) {
            Alignment=alignment==TextFormatFlags.HorizontalCenter ? StringAlignment.Center : StringAlignment.Near,
            LineAlignment=StringAlignment.Center, Trimming=StringTrimming.EllipsisCharacter,
            FormatFlags=StringFormatFlags.NoWrap };
        using var brush=new SolidBrush(color);
        g.DrawString(text,face,brush,rect,style);
        g.TextRenderingHint=old;
    }
}

internal sealed class SoftButton : Button
{
    [System.ComponentModel.DefaultValue(false)]
    internal bool Primary { get; init; }
    [System.ComponentModel.DefaultValue("")]
    internal string Glyph { get; init; } = "";
    [System.ComponentModel.DefaultValue(false)]
    internal bool Subtle { get; init; }
    private bool active,hover,down;
    [System.ComponentModel.DefaultValue(false)]
    internal bool Active
    {
        get => active;
        set
        {
            if (active==value) return;
            active=value;
            AccessibleDescription=value ? "Selected" : null;
            Invalidate();
        }
    }
    public SoftButton()
    {
        AutoSize=true;
        AutoSizeMode=AutoSizeMode.GrowAndShrink;
        UseVisualStyleBackColor=false;
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderSize=0;
        UseMnemonic=false;
        Font=Ui.Face(9.5f,true);
        Margin=new Padding(4);
        Cursor=Cursors.Hand;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer,true);
    }
    private int ScaleBy(int v)=>Ui.Px(this,v);
    public override Size GetPreferredSize(Size proposedSize)
    {
        var t=TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
        return new(Math.Max(ScaleBy(70),t.Width+ScaleBy(Glyph==""?28:50)), Math.Max(ScaleBy(37),t.Height+ScaleBy(13)));
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover=true;Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover=down=false;Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e);down=true;Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e);down=false;Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        Color parent=Parent?.BackColor??Ui.Canvas;
        g.Clear(parent);
        bool dark=Primary || (active && Subtle);
        var paper=dark?Ui.Ink:active?Ui.Mint:Subtle?parent:Color.FromArgb(234,243,237);
        var ink=dark?Color.White:Ui.Ink;
        if (!Enabled) { ink=Color.FromArgb(108,126,119); paper=Color.FromArgb(240,242,238); }
        else if (down) paper=dark ? Color.FromArgb(9,44,41) : Color.FromArgb(189,217,205);
        else if (hover) paper=dark ? Color.FromArgb(32,87,78) : Color.FromArgb(209,232,222);
        if (SystemInformation.HighContrast)
        {
            paper=dark || active?SystemColors.Highlight:SystemColors.ButtonFace;
            ink=!Enabled ? SystemColors.GrayText : dark || active?SystemColors.HighlightText:SystemColors.ControlText;
        }
        Art.Shape(g,new RectangleF(.5f,.5f,Width-1,Height-1),ScaleBy(10),paper,active&&!dark?Ui.Ink:null);
        var rect=Rectangle.Inflate(ClientRectangle,-ScaleBy(5),-1);
        if (Glyph!="" && rect.Width>ScaleBy(58))
        {
            int size=ScaleBy(18);
            int w=TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding).Width;
            int inset=Math.Max(rect.Left,(Width-w-ScaleBy(25))/2);
            Art.Icon(g,Glyph,new(inset,(Height-size)/2,size,size),ink);
            rect.X=inset+ScaleBy(25);
            rect.Width=Width-rect.X-ScaleBy(4);
            PaintText.Draw(g,Text,Font,ink,rect);
        }
        else PaintText.Draw(g,Text,Font,ink,rect,TextFormatFlags.HorizontalCenter);
        if (Focused && ShowFocusCues)
        {
            using var pen=new Pen(dark ? Ui.Warm : Ui.Ink,Math.Max(1,ScaleBy(2))){DashStyle=DashStyle.Dot};
            using var outline=Art.Round(Rectangle.Inflate(ClientRectangle,-ScaleBy(4),-ScaleBy(4)),ScaleBy(6));
            g.DrawPath(pen,outline);
        }
    }
}

internal sealed class Paper : Panel
{
    public Paper()
    {
        Dock=DockStyle.Fill;
        Margin=Padding.Empty;
        Padding=new Padding(14,12,14,12);
        BackColor=Color.White;
        DoubleBuffered=true;
        ResizeRedraw=true;
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Ui.Canvas);
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        Art.Shape(e.Graphics,new RectangleF(.5f,.5f,Width-1,Height-1),Ui.Px(this,18),BackColor,Ui.Line);
    }
}

internal sealed class TimeBanner : Control
{
    private string greeting="Family PC";
    private string time="Getting your time…";
    private string schedule="Waiting for the Windows service";
    private string mode="";
    private int percent=-1;
    public TimeBanner()
    {
        Dock=DockStyle.Fill;
        Margin=Padding.Empty;
        ResizeRedraw=DoubleBuffered=true;
        AccessibleRole=AccessibleRole.StaticText;
    }
    public void Set(string hello,string title,string detail,string tag,int value)
    {
        if ((hello,title,detail,tag,value)==(greeting,time,schedule,mode,percent)) return;
        (greeting,time,schedule,mode,percent)=(hello,title,detail,tag,value);
        AccessibleName=string.Join(". ",greeting,time,schedule,mode);
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        int Px(int x)=>Ui.Px(this,x);
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Ui.Canvas);
        using var clip=Art.Round(new RectangleF(0,0,Width-1,Height-1),Px(21));
        using var brush=new SolidBrush(Ui.Ink);
        g.FillPath(brush,clip);
        var state=g.Save();
        g.SetClip(clip);
        int artWidth=Math.Min(Width*40/100,Height*2+Px(16));
        Art.Hills(g,new(Width-artWidth,Height-artWidth*.5f,artWidth,artWidth*.5f));
        g.Restore(state);
        int left=Px(25), width=Width-left-artWidth-Px(8);
        int row=Height/2;
        var face=Ui.Face(9,true);
        int chip=TextRenderer.MeasureText(mode,face).Width+Px(17);
        int x=Width-artWidth-chip-Px(14);
        bool badgeVisible=mode.Length>0 && x>left+Px(220);
        int greetingWidth=badgeVisible ? x-left-Px(10) : width;
        PaintText.Draw(g,greeting,Ui.Face(12,true),Ui.Mint,new(left,row-Px(61),greetingWidth,Px(25)));
        var title=Ui.Face(TextRenderer.MeasureText(time,Ui.Face(26,true)).Width>width ? 21:26,true);
        PaintText.Draw(g,time,title,Color.White,new(left,row-Px(36),width,Px(46)));
        if (percent>=0)
        {
            int rail=Math.Min(width,Px(395));
            Art.Shape(g,new Rectangle(left,row+Px(17),rail,Px(8)),Px(4),Color.FromArgb(68,111,102));
            if (percent>0) Art.Shape(g,new Rectangle(left,row+Px(17),Math.Max(Px(7),rail*percent/100),Px(8)),Px(4),Ui.Warm);
        }
        PaintText.Draw(g,schedule,Ui.Face(10),Color.FromArgb(227,241,233),new(left,row+Px(30),width+Px(15),Px(26)));
        if (badgeVisible)
        {
            var badge=new Rectangle(x,Px(17),chip,Px(26));
            Art.Shape(g,badge,Px(13),Color.FromArgb(48,94,85));
            PaintText.Draw(g,mode,face,Ui.Warm,badge,TextFormatFlags.HorizontalCenter);
        }
    }
}

internal sealed record ChildRow(string Key,string Glyph,string Title,string Detail,string Badge,bool Warm=false,
    DateTimeOffset? NudgeAfter=null)
{
    public override string ToString() => Title + ". " + Detail + ". " + Badge;
}

internal sealed class ChildList : ListBox
{
    public ChildList(string name)
    {
        AccessibleName=name;
        Dock=DockStyle.Fill;
        Margin=Padding.Empty;
        BorderStyle=BorderStyle.None;
        DrawMode=DrawMode.OwnerDrawFixed;
        ItemHeight=Ui.Px(this,54);
        IntegralHeight=false;
        BackColor=Color.White;
    }
    public void ShowRows(IEnumerable<ChildRow> data)
    {
        var list=data.ToArray();
        if (Items.Cast<ChildRow>().SequenceEqual(list)) return;
        var selected=(SelectedItem as ChildRow)?.Key;
        int top=TopIndex;
        BeginUpdate();
        try
        {
            Items.Clear();
            Items.AddRange(list);
            SelectedIndex=Array.FindIndex(list,x=>x.Key==selected);
            if (top>0 && top<Items.Count) TopIndex=top;
        }
        finally { EndUpdate(); }
    }
    private void FitRows()
    {
        int height=ClientSize.Height;
        int count=Math.Max(1,(int)Math.Round(height/(double)Ui.Px(this,53)));
        int row=Math.Clamp(height/count,Ui.Px(this,45),Math.Min(255,Ui.Px(this,64)));
        if (row!=ItemHeight) ItemHeight=row;
    }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); FitRows(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); FitRows(); }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index<0 || e.Index>=Items.Count || Items[e.Index] is not ChildRow item) return;
        int Px(int v)=>Ui.Px(this,v);
        var g=e.Graphics;
        var rect=e.Bounds;
        int cy=rect.Top+rect.Height/2;
        bool selected=e.State.HasFlag(DrawItemState.Selected);
        var backdrop=selected?Color.FromArgb(235,245,239):Color.White;
        using var bg=new SolidBrush(backdrop);
        g.FillRectangle(bg,rect);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var shade=item.Warm?Ui.Peach:Ui.Mint;
        var ink=item.Warm?Ui.Rust:Ui.Ink;
        Art.Shape(g,new Rectangle(Px(5),cy-Px(17),Px(34),Px(34)),Px(11),shade);
        Art.Icon(g,item.Glyph,new(Px(12),cy-Px(10),Px(20),Px(20)),ink);
        int left=Px(50),end=rect.Right-Px(7);
        if (item.Badge!="")
        {
            var font=Ui.Face(9,true);
            int w=Math.Min(rect.Width/2,TextRenderer.MeasureText(item.Badge,font).Width+Px(12));
            var chip=new Rectangle(end-w,cy-Px(12),w,Px(24));
            Art.Shape(g,chip,Px(12),shade);
            PaintText.Draw(g,item.Badge,font,ink,chip,TextFormatFlags.HorizontalCenter);
            end=chip.Left-Px(6);
        }
        int mid=item.Detail.Length==0?cy:cy-Px(10);
        PaintText.Draw(g,item.Title,Ui.Face(10,true),Ui.Ink,new(left,mid-Px(12),end-left,Px(24)));
        PaintText.Draw(g,item.Detail,Ui.Face(9),Ui.Muted,new(left,cy,end-left,Px(22)));
        using var rule=new Pen(Ui.Line);
        g.DrawLine(rule,left,rect.Bottom-1,rect.Right-Px(6),rect.Bottom-1);
        if (Focused && selected) e.DrawFocusRectangle();
    }
}
