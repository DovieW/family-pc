namespace FamilyCompanion;

internal static class Ui
{
    internal static readonly Color Ink = Color.FromArgb(22,62,57);
    internal static readonly Color Canvas = Color.FromArgb(247,248,244);
    internal static readonly Color Mint = Color.FromArgb(221,239,228);
    internal static Label Text(string value, float size = 10, bool bold = false) => new()
    {
        Text=value, AutoSize=true, Font=new Font("Segoe UI",size,bold ? FontStyle.Bold : FontStyle.Regular),
        ForeColor=Ink, Margin=new Padding(4,7,4,7), Anchor=AnchorStyles.Left
    };
    internal static Button Button(string caption, Action click, bool accent = false)
    {
        var b = new Button { Text=caption, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink,
            FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand, BackColor=accent ? Ink : Mint, ForeColor=accent ? Color.White : Ink,
            Padding=new Padding(10,5,10,5), Margin=new Padding(4), MinimumSize=new Size(72,36), UseVisualStyleBackColor=false };
        b.FlatAppearance.BorderSize=0;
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
    internal static TabPage Page(string title, Control content)
    {
        var page = new TabPage(title);
        page.Controls.Add(content);
        return page;
    }
    internal static ListView List(params (string Title,int Width)[] columns)
    {
        var view = new ListView { Dock=DockStyle.Fill, View=View.Details, FullRowSelect=true, HideSelection=false,
            MultiSelect=false, HeaderStyle=ColumnHeaderStyle.Nonclickable, BorderStyle=BorderStyle.FixedSingle };
        foreach (var (name,width) in columns) view.Columns.Add(name,width);
        return view;
    }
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
                var item = new ListViewItem(values) { Name=id };
                list.Items.Add(item);
                if (id == chosen) item.Selected=true;
            }
        }
        finally { list.EndUpdate(); }
    }
    internal static string? Selected(ListView list) => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Name : null;
    internal static string Minutes(int seconds) => $"{seconds/3600}h {seconds%3600/60:00}m";
    internal static void Window(Form form,string title,Size size)
    {
        form.Text=title;
        form.Font=new Font("Segoe UI",10);
        form.AutoScaleMode=AutoScaleMode.Dpi;
        form.StartPosition=FormStartPosition.CenterScreen;
        form.ClientSize=size;
        form.MinimumSize=new Size(680,510);
        form.BackColor=Canvas;
        form.ForeColor=Ink;
    }
}
