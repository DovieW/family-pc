using FamilyPC;

namespace FamilyCompanion;

internal sealed class ActivityExplorer:Form
{
    private readonly DateTimePicker start=Picker("From"),end=Picker("Through");
    private readonly TextBox query=new(){Width=230,PlaceholderText="Website, title or event",MaxLength=128,AccessibleName="Search"};
    private readonly ComboBox type=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=165,AccessibleName="Report"};
    private readonly ListView list=Ui.List(("What",232),("Activity",338),("When or previous",196),("Time",104));
    private readonly Label summary=Ui.Text("",11,true);
    private readonly TextBox detail=new(){ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Height=72,
        BackColor=Color.White,ForeColor=Ui.Ink,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Top,AccessibleName="Selected entry"};
    private readonly Button older,newer,show;
    private readonly Stack<long?> previous=[];
    private readonly Dictionary<string,string> notes=[];
    private readonly History history;
    private readonly Device device;
    private readonly string child;
    private long? cursor,next;
    private int sequence;
    private bool loading;
    internal bool Ready=>sequence>0 && !loading;
    private static DateTimePicker Picker(string label)=>new(){Format=DateTimePickerFormat.Short,Width=148,ShowCheckBox=true,AccessibleName=label};

    public ActivityExplorer(Files files,Device device,Child child,DateOnly selected,int report=0)
    {
        history=files.History;
        this.device=device;
        this.child=child.Id;
        Ui.Window(this,"Family PC · History",new(982,644));
        MinimumSize=new(840,555);
        type.Items.AddRange(["Time comparison","Visited pages","Requests & replies","All events","PC health","Program changes"]);
        type.SelectedIndex=report;
        start.Value=selected.AddDays(-6).ToDateTime(TimeOnly.MinValue);
        end.Value=selected.ToDateTime(TimeOnly.MinValue);
        if(report>=2)start.Checked=end.Checked=false;
        show=Ui.Button("Show report",()=>_=LoadPage(null,true),true);
        var close=Ui.Button("Done",Close);
        older=Ui.Button("Older",()=>{if(next!=null){previous.Push(cursor);_=LoadPage(next);}});
        newer=Ui.Button("Newer",()=>{if(previous.TryPop(out var back))_=LoadPage(back);});
        void Range(int count)
        {
            end.Value=selected.ToDateTime(TimeOnly.MinValue);
            start.Value=end.Value.AddDays(1-count);
            start.Checked=end.Checked=true;
            _=LoadPage(null,true);
        }
        var body=Ui.Stack(4,Ui.Text("History · "+child.Name,17,true),
            Ui.Row(type,Ui.Text("From",9),start,Ui.Text("Through",9),end,show),
            Ui.Row(query,Ui.Button("Selected day",()=>Range(1)),Ui.Button("7 days",()=>Range(7)),
                Ui.Button("30 days",()=>Range(30)),Ui.Button("90 days",()=>Range(90))),
            summary,list,detail,Ui.Row(newer,older,close));
        Controls.Add(body);
        AcceptButton=show;CancelButton=close;
        list.SelectedIndexChanged+=(_,_)=>detail.Text=notes.GetValueOrDefault(Ui.Selected(list)??"")??"";
        type.SelectedIndexChanged+=(_,_)=>{query.Clear();_=LoadPage(null,true);};
        void Edited()
        {
            if(loading)return;
            next=null;previous.Clear();older.Enabled=newer.Enabled=false;
            summary.Text="Choose Show report to refresh these results.";
        }
        query.TextChanged+=(_,_)=>Edited();
        start.ValueChanged+=(_,_)=>Edited();end.ValueChanged+=(_,_)=>Edited();
        Shown+=(_,_)=>_=LoadPage(null,true);
    }
    private sealed record Row(string What,string Activity,string Previous,string Time,string Note);
    private sealed record Page(string Label,List<Row> Rows,long? Next);
    private Page Query(int kind,DateOnly? first,DateOnly? last,string term,long? before)
    {
        List<Row> rows=[];
        if(kind>=2)
        {
            var result=history.Timeline(kind==4?"":child,device.Zone(),first,last,before,term,kind==2,programsOnly:kind==5);
            foreach(var item in result.Items)
            {
                string name=item.Kind switch {
                    "computer"=>"PC health","product"=>item.Child==""?"Shared computer":"Child profile",
                    _=>PermissionEditor.Caption(item.Kind)};
                string time=device.LocalTime(item.At).ToString("g");
                rows.Add(new(name,item.Event+(item.Target==""?"":" · "+item.Target),time,"",
                    $"{time}    {name}    {item.Event}\r\n{item.Target}\r\n{item.Note}".TrimEnd()));
            }
            return new(rows.Count+" events · Select a row to see details",rows,result.Before);
        }
        var report=history.Report(child,first!.Value,last!.Value,before,kind==1?term:null);
        if(kind==1)
        {
            foreach(var visit in report.Visits)
            {
                string time=device.LocalTime(visit.At).ToString("g");
                rows.Add(new(visit.Host,visit.Blocked?"Blocked":visit.Title??"Visited",time,Ui.Minutes(visit.Seconds),
                    time+"    "+visit.Host+"\r\n"+visit.Title+"\r\n"+visit.Url));
            }
            return new(rows.Count+" visits · Select a row to read its saved URL and title",rows,report.Before);
        }
        void Totals(string group,AppTime[] current,AppTime[] earlier)
        {
            var map=earlier.ToDictionary(i=>i.App,i=>i.Seconds);
            foreach(var item in current)
            {
                string name=group=="Program"?Ui.AppName(item.App):item.App;
                rows.Add(new(group,name,Ui.Minutes(map.GetValueOrDefault(item.App)),Ui.Minutes(item.Seconds),name));
            }
        }
        Totals("Program",report.Current.Apps,report.Previous.Apps);
        Totals("Website",report.Current.Websites,report.Previous.Websites);
        for(int i=0;i<24;i++)
            if(report.Current.Hours[i]>0 || report.Previous.Hours[i]>0)
                rows.Add(new("Hour",$"{i:00}:00 – {i+1:00}:00",Ui.Minutes(report.Previous.Hours[i]),Ui.Minutes(report.Current.Hours[i]),"Time of day on the PC"));
        return new(Ui.Minutes(report.Current.Total)+" active · Previous period "+Ui.Minutes(report.Previous.Total),rows,null);
    }
    private async Task LoadPage(long? before,bool reset=false)
    {
        int id=++sequence;
        loading=true;
        if(reset)previous.Clear();
        int kind=type.SelectedIndex;
        if(kind<2)start.Checked=end.Checked=true;
        DateOnly? from=start.Checked?DateOnly.FromDateTime(start.Value):null;
        DateOnly? to=end.Checked?DateOnly.FromDateTime(end.Value):null;
        string term=query.Text;
        summary.Text="Reading local history…";
        query.Enabled=kind!=0;
        list.Items.Clear();detail.Clear();notes.Clear();
        older.Enabled=newer.Enabled=false;
        try
        {
            var result=await Task.Run(()=>Query(kind,from,to,term,before));
            if(id!=sequence || IsDisposed)return;
            cursor=before;next=result.Next;
            summary.Text=result.Rows.Count==0?"No matching activity.":result.Label;
            foreach(var (row,index) in result.Rows.Select((r,i)=>(r,i)))notes[index.ToString()]=row.Note;
            Ui.Rows(list,result.Rows.Select((r,i)=>(i.ToString(),new[]{r.What,r.Activity,r.Previous,r.Time})));
            older.Enabled=next!=null;newer.Enabled=previous.Count>0;
        }
        catch(Exception error)
        {
            if(!IsDisposed && id==sequence)summary.Text=error is InvalidDataException?error.Message:"History unavailable. Try again.";
        }
        finally{if(id==sequence)loading=false;}
    }
}
