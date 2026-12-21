using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Text;
using FamilyPC;

internal static class SupportChecks
{
    internal static void Run(Device device,Action<bool,string> check)
    {
        var now=DateTimeOffset.Parse("2026-12-21T18:00:00Z");
        const string ok="""
            {"BackendState":"Running","Self":{"Online":true,"KeyExpiry":"2027-03-01T12:00:00Z"},
             "TailscaleIPs":["100.90.70.50"],"Health":[],"Peer":{"secret":"never expose"}}
            """;
        string State(string data)=>TailnetCheck.Describe(Encoding.UTF8.GetBytes(data),now);
        check(State(ok)=="Connected · Local node online" &&
            State(ok.Replace("Running","NeedsLogin")).StartsWith("Check") &&
            State(ok.Replace("true","false")).EndsWith("offline") &&
            State(ok.Replace("100.90.70.50","127.0.0.1")).Contains("address"),
            "Tailscale readiness requires active backend, online local node and assigned address");
        check(State(ok.Replace("2027-03-01","2026-12-01")).EndsWith("expired") &&
            State(ok.Replace("2027-03-01","2026-12-28").Replace("12:00:00","18:00:00")).EndsWith("week") &&
            State(ok.Replace("[]","[\"untrusted message\"]"))=="Check · Tailscale reported a health warning" &&
            State("{malformed").StartsWith("Check") && State(new string(' ',262145)).EndsWith("too large"),
            "key expiry, service warnings and malformed status never expose raw tailnet details");
        foreach(bool v6 in new[]{false,true})
        {
            byte[] data=new byte[4+(v6?56:24)];
            BinaryPrimitives.WriteUInt32LittleEndian(data,1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4+(v6?20:8)),22);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(data.Length-4),123);
            check(SshCheck.Owns(data,v6,123,22) && !SshCheck.Owns(data,v6,124,22) &&
                !SshCheck.Owns(data,v6,123,23) && !SshCheck.Owns(data.AsSpan(0,data.Length-1),v6,123,22),
                "SSH uses matching owner, port and complete IPv"+(v6?"6":"4")+" listener table");
            (v6?IPAddress.IPv6Loopback:IPAddress.Loopback).GetAddressBytes().CopyTo(data,4+(v6?0:4));
            check(!SshCheck.Owns(data,v6,123,22),"loopback alone cannot confirm a remote SSH listener");
        }
        var settings=new CheckSettings("S-1-5-21-1-2-3-5555",SshPort:2022,ConfirmationHours:24);
        settings.Validate(device);
        foreach(var invalid in new[]{settings with{SshPort=0},settings with{SshPort=65536},settings with{ConfirmationHours=-1},
            settings with{ConfirmationHours=721}})
        {
            bool refused=false;
            try {invalid.Validate(device);}
            catch(InvalidDataException){refused=true;}
            check(refused,"reject out-of-range support settings");
        }
        check(SupportConfirmation.SshSession("100.90.70.51 54000 100.90.70.50 2022",2022) &&
            !SupportConfirmation.SshSession(null,2022) &&
            !SupportConfirmation.SshSession("127.0.0.1 51200 127.0.0.1 2022",2022) &&
            !SupportConfirmation.SshSession("100.90.70.51 54000 100.90.70.50 2022",22),
            "SSH confirmation requires a plausible remote session on the configured port");
        var local=new LocalSupport("Running",now.AddHours(-1).UtcTicks);
        var evidence=new SupportConfirmation("ssh",settings.AdminSid,local.StartedUtcTicks!.Value,now,2022);
        bool Valid(SupportConfirmation? proof,DateTimeOffset time,LocalSupport? current)=>
            !SupportConfirmation.Describe("ssh",settings,current,proof,time).StartsWith("Check");
        check(Valid(evidence,now.AddHours(24).AddTicks(-1),local) && !Valid(evidence,now.AddHours(24),local) &&
            !Valid(null,now,local) && !Valid(evidence,now,null) && !Valid(evidence,now,new LocalSupport("Changed",now.UtcTicks)) &&
            !Valid(evidence with{Kind="codex"},now,local) && !Valid(evidence with {Port=22},now,local) &&
            !Valid(evidence with {Account="other"},now,local) && !Valid(evidence,now.AddSeconds(-1),local),
            "dated confirmation expires and cannot survive service restart, account/port changes or clock reversal");
        check(SupportConfirmation.Describe("codex",settings,local,evidence with{Kind="codex",Port=null},now)
            .StartsWith("Administrator confirmed"),"Codex remote status is labeled as an administrator confirmation");
        var pending=new TaskCompletionSource<Dictionary<string,string>>();
        int calls=0;
        var sampler=new HealthSampler((options,starting)=>{calls++;return pending.Task;});
        var enabled=ComputerOptions.Defaults;
        var off=enabled with {Tailscale=false};
        check(sampler.Poll(now,enabled)==null && sampler.Poll(now.AddSeconds(10),enabled)==null && calls==1 &&
            sampler.Poll(now.AddSeconds(20),enabled)!["PC diagnostics"].StartsWith("Check") &&
            sampler.Poll(now.AddSeconds(25),enabled)==null && calls==1,
            "a delayed diagnostic warns without queuing more work or blocking the session loop");
        pending.SetResult(new(){{"Tailscale service","Old"}});
        pending=new();
        check(sampler.Poll(now.AddSeconds(30),off)==null && calls==2,
            "changed options discard an obsolete health response");
        pending.SetResult(new(){{"OpenSSH","Running"}});
        var fresh=sampler.Poll(now.AddSeconds(35),off)!;
        check(fresh["OpenSSH"]=="Running" && !fresh.ContainsKey("Tailscale service") &&
            sampler.Poll(now.AddSeconds(94),off)==null && calls==2,"a fresh response replaces the warning and respects the inspection interval");
        if(OperatingSystem.IsWindows())Windows(check);
    }

    [SupportedOSPlatform("windows")]
    private static void Windows(Action<bool,string> check)
    {
        using var service=new ServiceController("EventLog");
        using var handle=service.ServiceHandle;
        check(SshCheck.RunningServicePid(handle)>0,"Windows service process ownership query succeeds");
        foreach(var address in new[]{IPAddress.Loopback,IPAddress.IPv6Loopback})
        {
            using var listener=new TcpListener(address,0);
            listener.Start();
            int port=((IPEndPoint)listener.LocalEndpoint).Port;
            bool v6=address.AddressFamily==AddressFamily.InterNetworkV6;
            check(SshCheck.Listener(v6,(uint)Environment.ProcessId,port,false) &&
                !SshCheck.Listener(v6,(uint)Environment.ProcessId,port) &&
                !SshCheck.Listener(v6,(uint)Environment.ProcessId+1,port,false),
                "real Windows loopback listener belongs only to the fixture process and is never remote-ready");
        }
    }
}
