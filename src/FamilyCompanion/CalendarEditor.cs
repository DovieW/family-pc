using FamilyPC;
using System.Globalization;

namespace FamilyCompanion;

internal sealed class CalendarEditor : Form
{
    private readonly ComboBox days=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=176,AccessibleName="Day"};
    private readonly DateTimePicker date=new(){Format=DateTimePickerFormat.Short,Width=150,AccessibleName="Special date"};
    private readonly NumericUpDown budget=new(){Minimum=0,Maximum=1440,Width=76,AccessibleName="Minutes for this day"};
    private readonly ListView windows=Ui.List(("Open",215),("Until",215));
    private readonly DateTimePicker start=Clock("Opens at"),end=Clock("Closes at");
    private readonly Label status=Ui.Text(""),summary=Ui.Text("",9);
    private readonly List<TimeWindow> ranges=[];
    private readonly Rule rule;
    private readonly int revision;
    private readonly string[] keys=["Monday","Tuesday","Wednesday","Thursday","Friday","Saturday","Sunday"];
    private string Key=>days.SelectedIndex<7?keys[days.SelectedIndex]:date.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    internal Change? Result {get;private set;}

    private static DateTimePicker Clock(string name)=>new(){Format=DateTimePickerFormat.Custom,CustomFormat="HH:mm",
        ShowUpDown=true,Width=90,AccessibleName=name};
    private static string Value(DateTimePicker field)=>field.Value.ToString("HH:mm",CultureInfo.InvariantCulture);

    public CalendarEditor(string name,Rule rule,int revision,DateOnly today)
    {
        this.rule=rule;this.revision=revision;
        Ui.Window(this,"Family PC · Weekly hours and dates",new(808,565));
        MinimumSize=new(748,550);
        days.Items.AddRange([..keys,"Special date"]);
        date.Value=today.ToDateTime(TimeOnly.MinValue);
        var saved=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=165,AccessibleName="Saved dates"};
        saved.Items.Add("Saved dates");
        saved.Items.AddRange(rule.Calendar.Dates.Keys.Order().ToArray());
        saved.SelectedIndex=0;
        saved.SelectedIndexChanged+=(_,_)=>{
            if(saved.SelectedIndex<=0)return;
            days.SelectedIndex=7;
            date.Value=DateTime.ParseExact(saved.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        };
        windows.SelectedIndexChanged+=(_,_)=>{
            if(windows.SelectedIndices.Count==0)return;
            var w=ranges[windows.SelectedIndices[0]];
            start.Value=DateTime.Today.AddMinutes(TimeWindow.Minute(w.Start));
            end.Value=DateTime.Today.AddMinutes(TimeWindow.Minute(w.End,true));
        };
        var save=Ui.Button("Save day",()=>Finish(new((int)budget.Value,ranges.ToArray())),true);
        var reset=Ui.Button("Restore default",()=>Finish(null));
        var cancel=Ui.Button("Cancel",()=>DialogResult=DialogResult.Cancel);
        CancelButton=cancel;
        var body=Ui.Stack(4,Ui.Text(name+" · Weekly hours & dates",17,true),
            Ui.Text("Special dates take priority over weekly hours. With no openings the day is closed.",9),
            Ui.Row(days,date,saved,Ui.Text("Minutes"),budget),summary,windows,
            Ui.Row(start,Ui.Text("until"),end,Ui.Button("Add",()=>Edit(false)),Ui.Button("Replace",()=>Edit(true)),
                Ui.Button("Remove",()=>{if(windows.SelectedIndices.Count>0){ranges.RemoveAt(windows.SelectedIndices[0]);RefreshList();}})),
            status,Ui.Row(save,reset,cancel));
        body.Padding=new(22);
        Controls.Add(body);
        days.SelectedIndexChanged+=(_,_)=>LoadDay();
        date.ValueChanged+=(_,_)=>LoadDay();
        days.SelectedIndex=0;
    }

    private void LoadDay()
    {
        date.Enabled=days.SelectedIndex==7;
        var saved=(date.Enabled?rule.Calendar.Dates:rule.Calendar.Week).GetValueOrDefault(Key);
        var source=saved??(date.Enabled?rule.Day(DateOnly.FromDateTime(date.Value)):DayPlan.From(days.SelectedIndex<5?rule.School:rule.Weekend));
        budget.Value=source.Minutes;
        ranges.Clear();ranges.AddRange(source.Windows);
        var enabled=date.Enabled?rule.Controls.Exceptions:rule.Controls.Weekdays;
        summary.Text=(saved==null?"Using default":"Custom hours")+(enabled?"":" · Disabled in child controls");
        start.Value=DateTime.Today.AddHours(16);end.Value=DateTime.Today.AddHours(18);
        RefreshList();
    }
    private void RefreshList()
    {
        Ui.Rows(windows,ranges.Select((w,i)=>(i.ToString(),new[]{w.Start,w.End})));
        status.ForeColor=Ui.Muted;
        status.Text=ranges.Count==0?"Closed all day":"An end of 00:00 means midnight. Split overnight hours between days.";
    }
    private void Edit(bool replace)
    {
        var edited=new List<TimeWindow>(ranges);
        if(replace)
        {
            if(windows.SelectedIndices.Count==0){Problem("Select an opening to replace.");return;}
            edited.RemoveAt(windows.SelectedIndices[0]);
        }
        edited.Add(new(Value(start),Value(end)=="00:00"?"24:00":Value(end)));
        edited.Sort((a,b)=>string.CompareOrdinal(a.Start,b.Start));
        try{new DayPlan((int)budget.Value,edited.ToArray()).Validate();}
        catch(InvalidDataException e){Problem(e.Message);return;}
        ranges.Clear();ranges.AddRange(edited);RefreshList();
    }
    private void Problem(string text){status.ForeColor=Ui.Rust;status.Text=text;}
    private void Finish(DayPlan? plan)
    {
        try{_=rule.Calendar.Edit(Key,plan);}
        catch(InvalidDataException e){Problem(e.Message);return;}
        Result=new(revision,"calendar",Key:Key,Day:plan);
        DialogResult=DialogResult.OK;
    }
}
