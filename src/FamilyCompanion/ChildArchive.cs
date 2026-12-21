using FamilyPC;

namespace FamilyCompanion;

internal sealed partial class ChildPanel
{
    private readonly ChildList archive=new("Request history");
    private readonly SoftButton archiveTab=Tile("History","time",true);
    private readonly Button older=Tile("Older","time");
    private readonly Button newer=Tile("Newer","refresh");
    private readonly Stack<long> pages=[];
    private long? next;
    internal long? Before {get;private set;}
    internal event Action? PageChanged;

    private void SetupArchive(Panel footer,Panel body)
    {
        var actions=Grid(2,0);
        actions.Name="ArchiveActions";
        actions.Controls.Add(newer,0,0);
        actions.Controls.Add(older,1,0);
        actions.Visible=false;
        footer.Controls.Add(actions);
        body.Controls.Add(archive);
        archive.Visible=false;
        newer.Click+=(_,_)=>{if(pages.Count>0)OpenPage(pages.Pop());};
        older.Click+=(_,_)=>{
            if(next==null || Before==null)return;
            pages.Push(Before.Value);
            OpenPage(next.Value);
        };
        archiveTab.Click+=(_,_)=>{pages.Clear();OpenPage(long.MaxValue);};
        foreach(var list in new[]{archive,wishes})
        {
            void Read()
            {
                if(list.SelectedItem is ChildRow r && r.Key!="empty")
                    MessageBox.Show(this,r.Title+"\n\n"+r.Badge+"\n"+r.Detail,"My requests",MessageBoxButtons.OK,MessageBoxIcon.Information);
            }
            list.DoubleClick+=(_,_)=>Read();
            list.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Read();}};
        }
    }

    private void OpenPage(long cursor)
    {
        showingRequests=false;
        Before=cursor;
        next=null;
        access.Visible=wishes.Visible=note.Visible=remind.Parent!.Visible=false;
        accessTab.Active=requestsTab.Active=false;
        archive.Visible=archiveTab.Active=older.Parent!.Visible=true;
        newer.Enabled=pages.Count>0;
        older.Enabled=false;
        archive.ShowRows([new("empty","time","Loading replies…","Your request history is on this PC.","")]);
        PageChanged?.Invoke();
    }
    private void ShowArchive(EventPage? page)
    {
        if(Before==null || page==null)return;
        next=page.Before;
        older.Enabled=next!=null;
        var rows=page.Items.Select(entry=>new ChildRow(entry.Id.ToString(),entry.Kind,entry.Kind switch
        {
            "time"=>"Extra time","usb"=>"USB drive","install"=>"Install "+entry.Target,
            "internet"=>"Internet for "+entry.Target,_=>entry.Target
        },entry.At.LocalDateTime.ToString("g")+(string.IsNullOrWhiteSpace(entry.Note)?"":" · "+entry.Note),
        entry.Event=="cutoff"?"Requested":char.ToUpperInvariant(entry.Event[0])+entry.Event[1..],
        entry.Event is "declined" or "adult needed")).ToList();
        if(rows.Count==0)rows.Add(new("empty","message","No history yet","New requests and replies will appear here.",""));
        archive.ShowRows(rows);
    }
}
