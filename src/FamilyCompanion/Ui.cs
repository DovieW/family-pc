namespace FamilyCompanion;

internal static class Ui
{
    internal static readonly Color Ink = Color.FromArgb(21,63,59);
    internal static readonly Color Muted = Color.FromArgb(75,102,96);
    internal static readonly Color Line = Color.FromArgb(216,229,222);
    internal static readonly Color Warm = Color.FromArgb(255,211,129);
    internal static readonly Color Peach = Color.FromArgb(255,237,217);
    internal static readonly Color Rust = Color.FromArgb(139,63,27);
    internal static readonly Icon Logo = MakeLogo();
    private static Icon MakeLogo()
    {
        using var source = typeof(Ui).Assembly.GetManifestResourceStream("FamilyPC.icon")!;
        return new Icon(source,32,32);
    }
    // One cache per UI thread. All point sizes come from fixed styles.
    private static readonly Dictionary<(float,bool),Font> Faces = new();
    public static Font Face(float size, bool bold=false)
    {
        if (!Faces.TryGetValue((size,bold),out var face))
            Faces[(size,bold)]=face=new Font("Segoe UI",size,bold ? FontStyle.Bold : FontStyle.Regular);
        return face;
    }
    internal static int Px(Control ctl, int value) => (int)Math.Round(value*ctl.DeviceDpi/96d);
    internal static readonly Color Canvas = Color.FromArgb(247,248,244);
    internal static readonly Color Mint = Color.FromArgb(221,239,228);
    internal static Label Text(string value, float size = 10, bool bold = false) => new()
    {
        Text=value, AutoSize=true, Font=Face(size,bold), UseMnemonic=false,
        ForeColor=Ink, Margin=new Padding(4,7,4,7), Anchor=AnchorStyles.Left
    };
    internal static Button Button(string caption, Action click, bool accent = false)
    {
        var b = new SoftButton { Text=caption, Primary=accent };
        b.Click += (_,_) => click();
        return b;
    }
    internal static FlowLayoutPanel Row(params Control[] items)
    {
        var row = new FlowLayoutPanel { Dock=DockStyle.Fill, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink,
            WrapContents=true, Margin=new Padding(0,2,0,2) };
        row.Controls.AddRange(items);
        return row;
    }
    internal static TableLayoutPanel Stack(int fillRow, params Control[] items)
    {
        var panel = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=items.Length, Padding=new Padding(12), BackColor=Canvas };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for (int i=0; i<items.Length; ++i)
        {
            panel.RowStyles.Add(i == fillRow ? new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(items[i],0,i);
        }
        return panel;
    }
    internal static Panel Page(string title, Control content)
    {
        var page = new Panel { Text=title, Dock=DockStyle.Fill, Margin=Padding.Empty, BackColor=Color.White };
        content.BackColor=Color.White;
        content.Padding=Padding.Empty;
        page.Controls.Add(content);
        return page;
    }
    internal static ListView List(params (string Title,int Width)[] columns) => new AdminTable(columns);
    internal static void Rows(ListView list, IEnumerable<(string Id,string[] Values)> source)
    {
        var rows = source.ToArray();
        if (rows.Length == list.Items.Count && rows.Select((r,i) => list.Items[i].Name == r.Id &&
            list.Items[i].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text).SequenceEqual(r.Values)).All(b => b)) return;
        string? chosen = Selected(list);
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (var (id,values) in rows)
            {
                var item = new ListViewItem(values) { Name=id, ToolTipText=string.Join("   ·   ",values) };
                list.Items.Add(item);
                if (id == chosen) item.Selected=true;
            }
        }
        finally { list.EndUpdate(); }
    }
    internal static string? Selected(ListView list) => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Name : null;
    internal static string Minutes(int seconds)
    {
        int minutes=(int)Math.Ceiling(seconds/60d);
        return minutes>=60 ? $"{minutes/60}h {minutes%60:00}m" : $"{minutes} min";
    }
    internal static string When(DateTimeOffset at)
    {
        var local=at.LocalDateTime;
        return local.ToString(local.Date==DateTime.Today?"t":"g");
    }
    internal static string AppName(string app) => app switch
    {
        "msedge"=>"Microsoft Edge", "chrome"=>"Google Chrome", "mspaint"=>"Paint", "winword"=>"Word",
        "explorer"=>"Windows desktop", "powerpnt"=>"PowerPoint", "excel"=>"Excel", "firefox"=>"Firefox",
        "notepad"=>"Notepad", "code"=>"Visual Studio Code", ""=>"Unattributed", _=>app
    };
    internal static void Window(Form form,string title,Size size)
    {
        form.Text=title;
        form.Font=Face(10);
        form.Icon=Logo;
        form.AutoScaleDimensions=new SizeF(96,96);
        form.AutoScaleMode=AutoScaleMode.Dpi;
        form.StartPosition=FormStartPosition.CenterScreen;
        form.ClientSize=size;
        form.MinimumSize=new Size(680,510);
        form.BackColor=Canvas;
        form.ForeColor=Ink;
    }
}
