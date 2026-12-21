using FamilyPC;

namespace FamilyCompanion;

internal sealed partial class AdminPanel
{
    private DateOnly Today()=>DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,device.Zone()).DateTime);
    private void Dialog(Func<Form> create,Func<Form,Change?>? read=null)
    {
        refresh.Stop();
        try
        {
            using var form=create();
            int snapshot=revision;
            if(form.ShowDialog(this)==DialogResult.OK && read?.Invoke(form) is {} change)
                Save(change with {Revision=snapshot});
        }
        catch(Exception e){feedback.Text=e.Message;}
        finally{RefreshData();if(tabs.SelectedIndex==5)Inventory();refresh.Start();}
    }
    private void Permission(string? mode=null,string key="")=>
        Dialog(()=>new PermissionEditor(people.Text,revision,preset:mode,value:key),f=>((PermissionEditor)f).Result);
    private void ScheduleDays()=>Dialog(()=>new CalendarEditor(people.Text,selected!,revision,Today()),f=>((CalendarEditor)f).Result);
    private void Explore(int type)=>Dialog(()=>new ActivityExplorer(files,device,device.Children[people.SelectedIndex],
        type>=2?Today():DateOnly.FromDateTime(day.Value),type));

    private void ActivePermissions()
    {
        var rule=selected;
        if(rule==null)return;
        var now=DateTimeOffset.UtcNow;
        var items=rule.Active(now).ToList();
        if(rule.AllowStorageUntil>now)items.Add(new("usb","",rule.AllowStorageUntil.Value));
        if(items.Count==0){feedback.Text="No temporary permissions for "+people.Text+".";return;}
        Change? choice=null;
        Dialog(()=>
        {
            var form=new Form();
            Ui.Window(form,"Family PC · Temporary access",new(708,380));
            form.MinimumSize=new(650,350);
            var list=Ui.List(("Permission",180),("Website or program",230),("Until",180));
            Ui.Rows(list,items.Select((p,i)=>(i.ToString(),new[]{PermissionEditor.Caption(p.Kind),p.Target,p.Until.LocalDateTime.ToString("g")})));
            var cancel=Ui.Button("Done",form.Close);
            form.CancelButton=cancel;
            form.Controls.Add(Ui.Stack(2,Ui.Text(people.Text+" · Temporary access",17,true),
                Ui.Text("End an exception to restore the saved rule. Bonus minutes have their own reset.",9),list,
                Ui.Row(Ui.Button("End selected access",()=>
                {
                    if(!int.TryParse(Ui.Selected(list),out var i))return;
                    var item=items[i];
                    choice=item.Kind=="usb"?new(revision,"usb",Paused:true):
                        new(revision,"revoke",Mode:item.Kind,Key:item.Target);
                    form.DialogResult=DialogResult.OK;
                },true),cancel)));
            return form;
        },_=>choice);
    }

    private void Protection()
    {
        Dialog(()=>
        {
            var form=new Form();
            Ui.Window(form,"Family PC · Protection status",new(880,498));
            var usage=files.LoadUsage();
            var current=(DateTimeOffset.UtcNow-usage.Updated).TotalSeconds is >=-5 and <=35;
            var reading=current && usage.Revision==revision?usage.Now.GetValueOrDefault(Id):null;
            var state=reading?.Coverage;
            var list=Ui.List(("Control",180),("State",124),("Detail",488));
            var items=new (string Name,Protection? Part)[]
            {
                ("Session control",reading?.SessionStatus()),("Child dashboard",state?.Companion),("Chrome reporting",state?.Chrome),("Windows launch",state?.Launch),
                ("App internet",state?.Internet),("Managed browsers",state?.Websites),("Removable storage",state?.Storage)
            };
            Ui.Rows(list,items.Select(i=>(i.Name,new[]{i.Name,i.Part?.State??"waiting",i.Part?.Detail??"No current report"})));
            var done=Ui.Button("Done",form.Close,true);
            form.CancelButton=done;
            form.Controls.Add(Ui.Stack(2,Ui.Text(people.Text+" · Protection status",17,true),
                Ui.Text("Applied means Windows accepted the rule. Verified indicates an observed working signal.",9),list,
                Ui.Text("Use Give access for temporary recovery exceptions. Their maximum length is one hour.",9),done));
            return form;
        });
    }

    private void Internet(bool allow)
    {
        try
        {
            string key=Guard.App(app.Text);
            if(Confirm((allow?"Approve internet access for ":"Remove internet access for ")+key+"? Only locally reviewed paths are eligible."))
                Save(new(revision,"internet",Paused:!allow,App:key));
        }catch(InvalidDataException e){feedback.Text=e.Message;}
    }

    private void Inventory()
    {
        try
        {
            var result=ProgramReport.For(files,device,Id);
            var snapshot=result.Inventory;
            var items=new List<(string,string[])>();
            foreach(string name in snapshot?.Reviewed??[])items.Add(("app:"+name,[Ui.AppName(name),name+".exe","Reviewed","Windows"]));
            foreach(string name in snapshot?.Missing??[])items.Add(("app:"+name,[Ui.AppName(name),name+".exe","Missing","Windows"]));
            foreach(var item in result.Observed.Where(i=>i.App!=""))
                items.Add(("app:"+item.App,[Ui.AppName(item.App),item.App+".exe",Ui.Minutes((int)Math.Min(item.Seconds,int.MaxValue)),item.LastDay.ToString("d")]));
            foreach(var product in snapshot?.Products??[])
            {
                string? link=product.ReviewedApp!=null && snapshot!.Reviewed.Contains(product.ReviewedApp)?product.ReviewedApp:null;
                var source=string.Join(" · ",new[]{product.Source,product.Architecture}.Where(p=>p!=null));
                var label=link==null?product.Publisher??"":link+".exe · "+product.Publisher;
                items.Add((link==null?"product:"+product.Name:"app:"+link,[product.Name,label,product.Version??"",source]));
            }
            string filter=programSearch.Text.Trim();
            Ui.Rows(programs,items.Where(p=>p.Item2.Any(s=>s.Contains(filter,StringComparison.OrdinalIgnoreCase))));
            inventoryStatus.Text=!result.Enabled?"Program inventory is disabled in PC options.":snapshot==null?"Waiting for a Windows inventory report.":
                $"Updated {snapshot.Updated.LocalDateTime:g}   ·   Select a linked program or executable to edit limits."+
                (snapshot.Partial?"   Some entries are unavailable.":"");
        }
        catch(Exception){inventoryStatus.Text="Inventory unavailable. Check the worker report.";}
    }
}
