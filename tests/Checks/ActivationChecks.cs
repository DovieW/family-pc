using FamilyPC;
using System.Text.Json;

internal static class ActivationChecks
{
    public static void Run(string dir,Action<bool,string> check)
    {
        var now=new DateTimeOffset(2026,12,21,13,0,0,TimeSpan.Zero);
        var watch=new SessionWatch();
        check(watch.Observe(7,now)==null && watch.Observe(7,now.AddSeconds(9))==null &&
            watch.Observe(7,now.AddSeconds(10))!=null && watch.Observe(8,now.AddSeconds(11))==null &&
            watch.Observe(null,now.AddSeconds(21))==null && watch.Observe(8,now.AddSeconds(31))==null,
            "repeated disconnect requests require actual sign-in confirmation for the same session");
        var files=new Files(Path.Combine(dir,"candidate-health"));
        Demo.Create(files);
        var device=files.LoadDevice() with {Enforce=true};
        var policy=files.LoadPolicy(device);
        var applied=Protection.Applied("Windows accepted");
        var ok=Protection.Verified("Reporting");
        var waiting=Protection.Pending("Waiting");
        var failed=Protection.Missing("Failed");
        var cov=new Coverage(ok,ok,applied,applied,applied,applied);
        var healthy=new Reading("active","written",Companion:true,Storage:"written",Coverage:cov);
        foreach(var person in device.Children)
            policy.Rules[person.Id]=policy.Rules[person.Id] with {BlockStorage=true,AllowStorageUntil=null,
                Options=new(InternetControl:true,ProgramControl:true,RequireChrome:true)};
        var usage=new Usage(now,policy.Revision,device.Children.ToDictionary(p=>p.Id,_=>healthy),[],[]);
        var id=device.Children.Last().Id;
        ActivationHealth Inspect(Reading sample)
        {
            usage.Now[id]=sample;
            return ActivationHealth.Check(device,policy,usage,now);
        }
        check(Inspect(healthy).Ready && Inspect(healthy with{State="away",
            Coverage=cov with{Websites=waiting,Storage=waiting,Companion=waiting,Chrome=waiting}}).Ready,
            "verified activation tolerates an unloaded Windows profile before sign-in");
        check(ActivationHealth.Check(device,policy,usage,now.AddSeconds(35)).Ready &&
            !ActivationHealth.Check(device,policy,usage,now.AddSeconds(35).AddTicks(1)).Ready,
            "the update supervisor accepts a matching 35-second sample and rejects a stale one");
        foreach(var bad in new[]{cov with {Internet=failed},cov with{Internet=waiting},cov with{Launch=failed},
            cov with{Launch=waiting},cov with {Websites=waiting},cov with{Websites=failed},cov with{Storage=failed},
            cov with{Companion=waiting},cov with{Chrome=failed},cov with{Internet=Protection.Off()}})
            check(!Inspect(healthy with {Coverage=bad}).Ready,"an unhealthy control prevents a false healthy update");
        check(!Inspect(healthy with {Coverage=null}).Ready && !Inspect(healthy with {State="unknown"}).Ready &&
            !ActivationHealth.Check(device,policy,usage with {Revision=0},now).Ready,
            "missing coverage and unknown sessions fail candidate readiness");
        check(Inspect(healthy with{Coverage=cov with{Chrome=waiting}}).Ready &&
            !ActivationHealth.Check(device,policy,usage,now,child=>child==id).Ready,
            "an open required browser must report before activation but a closed one need not");
        var failure=healthy with{Warning="Windows could not apply a session action."};
        check(!Inspect(failure).Ready && failure.Issues().ContainsKey("Session control"),
            "a failed Windows action blocks activation and appears on the Windows parent dashboard");
        Files.Write(files.PolicyFile,policy);
        files.History.Save(usage,[],DateOnly.FromDateTime(now.Date));
        var home=JsonSerializer.SerializeToElement(new Control(device,files,new TestTime(now),false).Dashboard(),Files.Json);
        var other=home.GetProperty("children").EnumerateArray().Single(p=>p.GetProperty("id").GetString()==id);
        check(other.GetProperty("issues").GetProperty("Session control").GetString()==failure.Warning &&
            other.GetProperty("session").GetProperty("state").GetString()=="unavailable",
            "phone status includes another child's session failure even with a current revision");
        var cursor=files.History.NewestEvent();
        files.History.ProtectionChange(id,"session",ok,failure.SessionStatus(),now);
        files.History.ProtectionChange(id,"session",failure.SessionStatus(),failure.SessionStatus(),now);
        files.History.ProtectionChange(id,"session",failure.SessionStatus(),healthy.SessionStatus(),now.AddSeconds(5));
        var events=files.History.After(cursor);
        check(events is [{Event:"alert"},{Event:"recovered"}] &&
            new AlertOptions().Notice(events[0],"Child",0,now)?.Body=="Child · Session control",
            "one actionable session alert and one recovery, without repeated or detailed diagnostics in push");
        check(Inspect(healthy).Ready && !ActivationHealth.Check(device,policy,usage with{Revision=0},now).Ready &&
            !ActivationHealth.Check(device,policy,usage,now.AddSeconds(36)).Ready,
            "candidate must report its current revision recently");
        check(ActivationHealth.Check(device with{Enforce=false},policy,usage,now).Ready,
            "preview activation does not require real restrictions");
    }
}
