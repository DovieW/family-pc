using FamilyPC;

namespace FamilyCompanion;

internal sealed class PolicyReview : Form
{
    internal PolicyReview(Device device,Policy current,Policy proposed)
    {
        Ui.Window(this,"Review settings",new Size(926,532));
        MinimumSize=new Size(710,410);
        var names=device.Children.ToDictionary(c=>c.Id,c=>c.Name);
        var changes=SettingsDiff.Between(current,proposed);
        var title=Ui.Text(changes.Count switch
        {
            0=>"These settings already match",
            1=>"Review 1 change",
            _=>$"Review {changes.Count} changes"
        },17,true);
        var info=Ui.Text($"Compared with revision {current.Revision}. Check each change and the account it applies to.",9);
        info.ForeColor=Ui.Muted;
        var panel=new Paper { Padding=new Padding(10) };
        var rows=Ui.List(("Applies to",126),("Setting",302),("Current",204),("From file",204));
        rows.AccessibleName="Settings changes";
        Ui.Rows(rows,changes.Select((change,i)=>(i.ToString(),new[]{
            change.Profile==null ? "Whole PC" : names[change.Profile],
            change.Setting,change.Before,change.After
        })));
        panel.Controls.Add(rows);
        var note=Ui.Text("Pauses, requests, history and extra time stay on the PC. A USB rule change clears any temporary exception.",9);
        note.ForeColor=Ui.Muted;
        var cancel=Ui.Button(changes.Count>0 ? "Cancel" : "Close",()=>DialogResult=DialogResult.Cancel);
        var apply=Ui.Button("Apply changes",()=>DialogResult=DialogResult.OK,true);
        apply.Enabled=changes.Count>0;
        var actions=Ui.Row(apply,cancel);
        actions.FlowDirection=FlowDirection.RightToLeft;
        Controls.Add(Ui.Stack(2,title,info,panel,note,actions));
        CancelButton=cancel;
        Shown+=(_,_)=>cancel.Focus();
    }
}
