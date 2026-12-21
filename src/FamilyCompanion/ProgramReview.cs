using System.Diagnostics;
using System.Security.Cryptography;
using FamilyPC;

namespace FamilyCompanion;

// Local administration only. The LAN API cannot add paths or authorize a baseline.
internal sealed class ProgramReview:Form
{
    private readonly Files files;
    private readonly ListView paths=Ui.List(("Rule name",168),("Available",105),("Reviewed Windows path",570));
    private readonly List<string> entries;
    private readonly ProgramCatalog original;
    private readonly CheckBox network=new(){Text="Authorize per-child Windows network filters on this PC",AutoSize=true};
    private readonly Label message=Ui.Text("",9);
    private readonly Label impact=Ui.Text("",9);
    private readonly TextBox plan=new(){Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,WordWrap=false,
        ScrollBars=ScrollBars.Both,BackColor=Color.White,AccessibleName="Proposed AppLocker XML"};
    private readonly Button audit,follow,restore,generate;
    private readonly string script=Path.Combine(AppContext.BaseDirectory,"support","Application-Control.ps1");
    private readonly bool installed;
    private string? digest;
    private bool running;

    public ProgramReview(Files files)
    {
        this.files=files;
        original=ProgramCatalog.Read(files);
        entries=original.Executables.ToList();
        Ui.Window(this,"Family PC · Local Windows setup",new(953,660));
        MinimumSize=new(820,594);
        installed=File.Exists(script) && string.Equals(files.PathOf("device.json"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"FamilyPC","device.json"),
            StringComparison.OrdinalIgnoreCase);
        network.Checked=original.Network;
        network.CheckedChanged+=(_,_)=>ShowEntries();
        impact.MaximumSize=new(740,0);
        message.MaximumSize=new(740,0);
        var edit=Ui.Stack(1,Ui.Text("Choose exact files installed by an adult under Program Files. Review every path before saving.",9),
            paths,Ui.Row(Ui.Button("Add executable",Browse),Ui.Button("Remove selected",Remove)),
            network,impact,Ui.Row(Ui.Button("Save local review",Save,true)));
        generate=Ui.Button("Generate plan",()=>_=Run("Plan"),true);
        audit=Ui.Button("Audit",()=>_=Run("Audit"));
        follow=Ui.Button("Follow family rules",()=>_=Run("Enforce"));
        restore=Ui.Button("Restore original",()=>_=Run("Restore"));
        var launch=Ui.Stack(2,Ui.Text("First audit and test both child and adult sign-ins. Review the XML again before enabling.",9),
            Ui.Text("Following rules authorizes per-child blocks for reviewed paths, installers and portable apps.",9),
            plan,Ui.Row(generate,audit,follow,restore));
        var tabs=new Sections();
        tabs.AddPages([Ui.Page("Approved executables",edit),Ui.Page("Windows launch policy",launch)]);
        tabs.SelectedIndexChanged+=(_,_)=>{message.Text="";if(tabs.SelectedIndex==1)ShowReview();};
        var close=Ui.Button("Done",Close);
        CancelButton=close;
        Controls.Add(Ui.Stack(1,Ui.Text("Local Windows setup",18,true),tabs,Ui.Row(close,message)));
        FormClosing+=(_,e)=>{if(running)e.Cancel=true;};
        ShowEntries();EnableActions();
    }

    private void ShowEntries()
    {
        Ui.Rows(paths,entries.Select(path=>(path,new[]{ProgramCatalog.Name(path),ProgramCatalog.Present(path)?"Yes":"Missing",path})));
        var device=files.LoadDevice();
        var policy=files.LoadPolicy(device);
        impact.Text=!network.Checked?"Network filtering is not authorized. Saved internet lists are retained.":
            "In Enforce, each enabled child loses network access except for reviewed programs. "+
            string.Join("   ·   ",device.Children.Select(c=>{
                var rule=policy.Rules[c.Id];
                if(!rule.Controls.InternetControl)return c.Name+" off";
                int count=entries.Count(p=>ProgramCatalog.Present(p)&&rule.Network.Contains(ProgramCatalog.Name(p)));
                return c.Name+" · "+count+" paths";
            }));
    }
    private void Browse()
    {
        using var picker=new OpenFileDialog{Title="Review a program",Filter="Windows applications|*.exe",Multiselect=true,
            InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),AddToRecent=false,RestoreDirectory=true};
        if(picker.ShowDialog(this)!=DialogResult.OK)return;
        try
        {
            foreach(string path in picker.FileNames)
            {
                Guard.That(ProgramCatalog.Present(path),"Select a regular file under Program Files without redirection.");
                if(!entries.Contains(path,StringComparer.OrdinalIgnoreCase))entries.Add(path);
            }
            message.Text="Check the paths and save to authorize them.";
        }
        catch(Exception e){message.Text=e.Message;}
        ShowEntries();
    }
    private void Remove()
    {
        if(Ui.Selected(paths) is {} path)entries.Remove(path);
        ShowEntries();
    }
    private bool Yes(string question)=>MessageBox.Show(this,question,"Family PC · Local administrator",
        MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    private void Save()
    {
        try
        {
            var current=ProgramCatalog.Read(files);
            Guard.That(current.Network==original.Network && current.Executables.SequenceEqual(original.Executables),
                "This list changed. Reopen the local review.");
            if(network.Checked && !Yes("Authorize exact program paths for enabled child accounts? With Enforce on, an empty list blocks all connections for that child."))return;
            new ProgramCatalog(network.Checked,[..entries]).Save(files);
            DialogResult=DialogResult.OK;
        }
        catch(Exception e){message.Text=e.Message;}
    }

    private void EnableActions()
    {
        generate.Enabled=installed && !running;
        audit.Enabled=follow.Enabled=generate.Enabled && digest!=null && !File.Exists(files.PathOf("applocker-follow.json"));
        restore.Enabled=generate.Enabled && File.Exists(files.PathOf("applocker-applied.xml"));
    }
    private void ShowReview()
    {
        string state=File.Exists(files.PathOf("applocker-follow.json"))?"Following reviewed family rules":
            File.Exists(files.PathOf("applocker-applied.xml"))?"Manual or audit policy present":"Waiting for review";
        string path=files.PathOf("applocker-proposed.xml");
        if(!File.Exists(path))
        {
            plan.Text=installed?"Generate a local XML plan to review.":"Windows setup is available on the installed PC.";
            message.Text=state;digest=null;
        }
        else
        {
            var data=File.ReadAllBytes(path);
            digest=Convert.ToHexString(SHA256.HashData(data));
            using var reader=new StreamReader(new MemoryStream(data),detectEncodingFromByteOrderMarks:true);
            plan.Text=reader.ReadToEnd();
            message.Text=state+" · SHA-256 "+digest;
        }
        EnableActions();
    }

    private async Task Run(string action)
    {
        if(!installed || running)return;
        if(action!="Plan" && !Yes(action switch
        {
            "Audit"=>"Enable auditing for all reviewed child accounts? Check Windows events before enforcement.",
            "Restore"=>"Remove the Family PC launch policy and restore its original local AppLocker rules?",
            _=>"Authorize the reviewed template? In Enforce, the worker can apply child launch rules for locally approved paths. Unsaved edits here are excluded."
        }))return;
        running=true;EnableActions();
        try
        {
            var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true,
                ArgumentList={"-NoProfile","-NonInteractive","-File",script,"-Computer",Environment.MachineName,"-Action",action}
            };
            if(action is "Audit" or "Enforce")
            {
                start.ArgumentList.Add("-ReviewedSHA256");
                start.ArgumentList.Add(digest??throw new InvalidDataException("Generate a plan first."));
            }
            if(action=="Enforce")start.ArgumentList.Add("-FollowSettings");
            using var process=Process.Start(start)??throw new IOException("Cannot start the review.");
            var stdout=process.StandardOutput.ReadToEndAsync();
            var stderr=process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            await stdout;
            string problem=await stderr;
            if(process.ExitCode!=0)throw new IOException(problem.Split('\n').FirstOrDefault()?.Trim()??"Windows policy check failed.");
            ShowReview();
        }
        catch(Exception e){message.Text=e.Message;}
        finally{running=false;EnableActions();}
    }
}
