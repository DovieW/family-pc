using FamilyPC;
using Microsoft.Win32;
using System.Runtime.Versioning;

internal static class InventoryChecks
{
    private const string exe=@"C:\Program Files\Lessons\learn.exe";
    internal static void Run(string root,Action<bool,string> check)
    {
        var catalog=new ProgramCatalog(true,[exe]);
        check(catalog.MatchProduct("\""+exe+"\",-3",null)=="learn" &&
            catalog.MatchProduct(@"C:\Program Files\LESSONS\LEARN.exe,0",null)=="learn" &&
            catalog.MatchProduct(null,@"C:\Program Files\Lessons\")=="learn" &&
            catalog.MatchProduct(@"D:\Elsewhere\learn.exe",null)==null &&
            catalog.MatchProduct(exe+" --open",null)==null &&
            new ProgramCatalog(false,[exe,@"C:\Program Files\Lessons\read.exe"]).MatchProduct(null,@"C:\Program Files\Lessons")==null,
            "product links require a reviewed executable or a single reviewed file in the exact installation folder");
        var files=new Files(Path.Combine(root,"software-changes"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var db=files.History;
        var start=DateTimeOffset.Parse("2026-12-21T12:00:00Z");
        var clock=start;
        var entry=new ProductEntry("lessons",new("Lessons","Study Ltd","1.0","Computer","64-bit list","learn"));
        var first=new ProductSource("computer64",true,true,[entry]);
        var empty=new ProductSource("profile",false,true,[]);
        var game=new ProductEntry("blocks",new("Building blocks","Fun games","3.1","Profile"));
        void Save(string id,params ProductSource[] groups)
        {
            var products=groups.SelectMany(g=>g.Entries).Select(e=>e.Product).ToArray();
            db.SaveInventory(id,new(new(clock,products,["learn"],[],groups.Any(s=>!s.Complete)),groups));
            clock=clock.AddMinutes(5);
        }
        FamilyEvent[] Changes(string id)=>db.Timeline(id,device.Zone(),programsOnly:true).Items;
        Save("mia",first,empty);
        Save("noah",first,empty);
        check(!Changes("mia").Any() && !Changes("noah").Any(),"initial scans create baselines without invented installations");
        var upgrade=first with {Entries=[new("changed-key",entry.Product with{Version="2.0"})]};
        Save("mia",upgrade,empty with {Entries=[game]});
        Save("noah",upgrade,empty);
        var result=ProgramReport.For(files,device,"mia");
        check(result.Inventory is {Partial:false} snap && snap.Products.Length==2 && snap.Products[0].ReviewedApp=="learn" &&
            Changes("mia").Length==2 && Changes("noah") is [{Child:"",Event:"updated"}] &&
            db.After(0).Count(i=>i.Kind=="product" && i.Event=="updated")==1,
            "one machine-wide update after a key rotation and one private child profile installation");
        var recent=result.Inventory!;
        check(ProgramSnapshot.Health(recent,recent.Updated.AddMinutes(12),false).EndsWith("current") &&
            ProgramSnapshot.Health(recent,clock.AddMinutes(15),false).StartsWith("Check") &&
            ProgramSnapshot.Health(recent with {Partial=true,Unavailable=["computer32"]},clock,false).StartsWith("Check") &&
            !ProgramSnapshot.Health(recent with {Partial=true,Unavailable=["profile"]},clock,false).StartsWith("Check") &&
            ProgramSnapshot.Health(recent with {Missing=["paint"]},clock,false).StartsWith("Check"),
            "inventory health distinguishes stale machine or missing reviewed files from an unloaded profile");
        var update=Changes("noah").Single();
        var installed=Changes("mia").Single(e=>e.Child=="mia");
        check(db.ProgramEvent(device,update.Id)==update && db.ProgramEvent(device,installed.Id)==installed &&
            db.ProgramEvent(device with{Children=[device.Children.Single(c=>c.Id=="noah")]},installed.Id)==null &&
            db.ProgramEvent(device,0)==null,"program notifications resolve only the selected shared or enrolled profile change");
        check(update.Note!.Contains("1.0 → 2.0") && !db.Timeline("",device.Zone()).Items.Any(i=>i.Kind=="product") &&
            db.Timeline("mia",device.Zone(),search:"study ltd",programsOnly:true).Items.Single()==update,
            "product version transitions and publishers are searchable separately from PC health");
        var firstPage=db.Timeline("mia",device.Zone(),size:1,programsOnly:true);
        check(firstPage.Items.Single().Event=="installed" && firstPage.Before!=null &&
            db.Timeline("mia",device.Zone(),before:firstPage.Before,size:1,programsOnly:true).Items.Single()==update,
            "program history pages combine PC and profile changes without duplicates");
        var partial=empty with {Complete=false};
        Save("mia",upgrade,partial);
        Save("mia",upgrade,empty with {Entries=[game,game]});
        Save("mia",upgrade,partial);
        check(Changes("mia").Length==2 && db.Inventory("mia")!.Partial,
            "missing profiles, duplicate product identities and incomplete reads never announce removals");
        db=new History(files.PathOf("reports/family.db"));
        var reviewed=upgrade with{Entries=[new("changed-key",upgrade.Entries[0].Product with {ReviewedApp=null})]};
        Save("mia",reviewed,empty);
        check(Changes("mia") is [{Event:"removed",Target:"Building blocks"},_,_] && Changes("noah").Length==1,
            "a complete post-restart scan retains the baseline across sign-out and ignores catalog-only changes");
        var next=reviewed with{Entries=[new("changed-key",entry.Product with{Version="3.0"})]};
        Save("noah",next,empty);
        Save("mia",next,empty);
        check(Changes("mia").Count(i=>i.Event=="updated")==2 && Changes("noah").Length==2,
            "a normal version update is reported once per computer regardless of child scan order");
        db.PauseInventory();
        Save("mia",first,empty with{Entries=[game]});
        check(Changes("mia").Length==4 && db.Inventory("noah")==null,
            "resuming inventory after an opt-out establishes new baselines and keeps earlier history");
        var control=new Control(device,files,new TestTime(clock),false);
        control.Apply("mia",new(1,"computer",Computer:new(Inventory:false)));
        check(ProgramReport.For(files,device,"mia") is {Enabled:false,Inventory:null,Observed.Length:0},
            "disabling inventory hides both the installed list and observed names");
        var alerts=new AlertOptions(Programs:true);
        check(new AlertOptions().Notice(update,"Mia",0,clock)==null &&
            alerts.Notice(update,"Mia",0,clock) is {Title:"Program updated",Body:"Shared PC · Computer · Lessons"} shared &&
            shared.Route=="programs/"+update.Id && alerts.Notice(installed,"Mia",0,clock)!.Route=="programs/"+installed.Id &&
            alerts.Notice(update with {Target="https://example.org/private"},"Mia",0,clock) is {Body:"Shared PC · Computer"} &&
            (alerts with{Detailed=false}).Notice(update,"Mia",0,clock) is {Body:"Open Family PC on your home network."},
            "installation alerts are opt-in, scope-aware and omit unsafe or private details");
        if(OperatingSystem.IsWindows())RegistryFixture(catalog,check);
    }

    [SupportedOSPlatform("windows")]
    private static void RegistryFixture(ProgramCatalog catalog,Action<bool,string> check)
    {
        // A disposable HKCU fixture. No production Windows installation
        // location, local policy, program or account is modified.
        string name=@"Software\FamilyPcInventoryFixture-"+Guid.NewGuid().ToString("N");
        try
        {
            using var root=Registry.CurrentUser.CreateSubKey(name);
            using(var key=root.CreateSubKey(@"List\sample"))
            {
                key.SetValue("DisplayName","Test lessons");
                key.SetValue("DisplayVersion","2.1");
                key.SetValue("Publisher","Example");
                key.SetValue("DisplayIcon","\""+exe+"\",0");
            }
            using(var hidden=root.CreateSubKey(@"List\system"))
            {
                hidden.SetValue("DisplayName","Service");
                hidden.SetValue("SystemComponent",1);
            }
            var machine=Inventory.Read(root,"List","computer64",true,catalog,"64-bit list");
            var profile=Inventory.Read(root,"List","profile",false,catalog);
            check(machine.Complete && machine.Entries.Single().Product is {Name:"Test lessons",Version:"2.1",ReviewedApp:"learn"} &&
                profile.Entries.Single().Product.ReviewedApp==null && !Inventory.Read(null,"List","profile",false,catalog).Complete,
                "Windows registry fixture excludes system components and never trusts profile executable links");
            using(var package=root.CreateSubKey(@"Apps\Studio_1.2.3.4_x64__testpublisher")){}
            var before=Inventory.Read(root,"Apps","packages",false,catalog,packages:true);
            root.DeleteSubKey(@"Apps\Studio_1.2.3.4_x64__testpublisher");
            using(var package=root.CreateSubKey(@"Apps\Studio_1.2.3.5_x64__testpublisher")){}
            var after=Inventory.Read(root,"Apps","packages",false,catalog,packages:true);
            check(before.Complete && after.Complete && before.Entries.Single().Key==after.Entries.Single().Key &&
                after.Entries.Single().Product is {Name:"Studio",Version:"1.2.3.5",Architecture:"x64"},
                "Windows package observations keep their identity across a version upgrade");
        }
        finally {Registry.CurrentUser.DeleteSubKeyTree(name,false);}
    }
}
