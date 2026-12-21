using FamilyPC;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

internal static class AlertChecks
{
    // Mirror the 0.5 on-disk types. Its reader rejects unknown properties.
    private sealed record Options05(bool Detailed,bool Requests,bool Reminders,bool Decisions,bool Expirations,
        bool Health,bool Blocked,string? QuietStart,string? QuietEnd);
    private sealed record Address05(string Id,PushAddress Address,Options05 Options,long From,DateTimeOffset Since,string? Test);
    private sealed record Delivery05(string Id,long Through,string State,DateTimeOffset? At,DateTimeOffset? Retry,
        int Attempts,string? Tested,bool Expired,bool ExpirySent);

    private sealed class TestProvider(ECDiffieHellman recipient,byte[] secret):HttpMessageHandler
    {
        internal List<PushNotice> Received {get;}=[];
        internal HttpStatusCode Status {get;set;}=HttpStatusCode.Created;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.RequestUri?.Host!="web.push.apple.com" || request.Headers.Authorization?.Scheme!="vapid" ||
                !request.Content!.Headers.ContentEncoding.Contains("aes128gcm"))throw new Exception("Expected a Web Push envelope.");
            var bytes=await request.Content.ReadAsByteArrayAsync(token);
            var sender=bytes[21..86];
            using var peer=WebPush.Recipient(sender);
            var shared=recipient.DeriveRawSecretAgreement(peer.PublicKey);
            byte[] info=[.."WebPush: info\0"u8,..WebPush.Point(recipient.ExportParameters(false)),..sender];
            var input=HKDF.DeriveKey(HashAlgorithmName.SHA256,shared,32,secret,info);
            byte[] Derive(string kind,int count)=>HKDF.DeriveKey(HashAlgorithmName.SHA256,input,count,bytes[..16],
                System.Text.Encoding.ASCII.GetBytes("Content-Encoding: "+kind+"\0"));
            using var aes=new AesGcm(Derive("aes128gcm",16),16);
            byte[] data=new byte[bytes.Length-102];
            aes.Decrypt(Derive("nonce",12),bytes[86..^16],bytes[^16..],data);
            if(data[^1]!=2)throw new Exception("Expected a final Web Push record.");
            Received.Add(JsonSerializer.Deserialize<PushNotice>(data[..^1],Files.Json)!);
            return new(Status);
        }
    }

    public static async Task Run(string root,Action<bool,string> check)
    {
        var opts=new AlertOptions(QuietStart:"21:00",QuietEnd:"07:00");
        opts.Validate();
        check(opts.Quiet(new(21,0)) && opts.Quiet(new(6,59)) && !opts.Quiet(new(7,0)) && !opts.Quiet(new(20,59)),
            "quiet hours cross midnight with an exclusive end");
        var start=DateTimeOffset.Parse("2026-12-21T12:00:00Z");
        var sample=new FamilyEvent(25,"mia","requested","site","learn.example",start,"private note");
        var digest=sample with {Kind="week",Event="digest"};
        check(opts.Notice(digest,"Mia",0,start)==null &&
            (opts with {Digest=true}).Notice(digest,"Mia",0,start) is {Route:"digest/25",Body:"Open Family PC to review the week."},
            "weekly notices are opt-in and expose only a sequence number");
        check(new[]{"time","category","profile","together"}.All(k=>
            opts.Notice(sample with {Event="expired",Kind=k},"Mia",0,start)==null),
            "expired day requests are not permission notices");
        check(opts.Notice(sample,"Mia",2,start) is {Body:"Mia · Website · learn.example",Route:"inbox",Badge:2},
            "detailed push includes a domain, never the parent note");
        check(!opts.Notice(sample with{Target="https://learn.example/path?lesson=4"},"Mia",0,start)!.Body.Contains("path") &&
            !(opts with{Detailed=false}).Notice(sample,"Mia",2,start)!.Body.Contains("Mia") &&
            (opts with{Requests=false}).Notice(sample,"Mia",0,start)==null &&
            opts.Notice(sample,"Mia",0,start.AddHours(13))==null,"no URLs, opted-out details, disabled categories or old alerts");
        var files=new Files(Directory.CreateDirectory(Path.Combine(root,"alerts")).FullName);
        Demo.Create(files);
        var device=files.LoadDevice();
        var vault=new LocalVault(Directory.CreateDirectory(files.PathOf("private")).FullName,new EphemeralDataProtectionProvider());
        using var signing=WebPush.Open(files,vault);
        using var same=WebPush.Open(files,vault);
        check(WebPush.Point(same.ExportParameters(false)).SequenceEqual(WebPush.Point(signing.ExportParameters(false))),
            "Web Push public identity survives a worker restart");
        var phones=new Pairings(files,new TestTime(start));
        var phone=phones.Find(phones.Redeem(phones.Issue()))!;
        var broker=new Alerts(files,device,phones);
        using var recipient=ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] secret=RandomNumberGenerator.GetBytes(16);
        var address=new PushAddress("https://web.push.apple.com/example-subscription",
            WebEncoders.Base64UrlEncode(WebPush.Point(recipient.ExportParameters(false))),WebEncoders.Base64UrlEncode(secret));
        bool rejected=false;
        try{(address with{Endpoint="https://server.example.org/location"}).Validate();}
        catch(InvalidDataException){rejected=true;}
        check(rejected,"push delivery accepts only supported providers");
        var receiver=new TestProvider(recipient,secret);
        using var http=new HttpClient(receiver);
        Task Tick(int offset)=>broker.Tick(signing,http,start.AddSeconds(offset),CancellationToken.None);
        broker.Save(phone.Id,new(address,opts),start);
        await Tick(0);
        check(receiver.Received.Count==0,"no old activity on subscribe");
        files.History.Event("mia","requested","site","lesson.example",start,"private");
        receiver.Status=HttpStatusCode.ServiceUnavailable;
        await Tick(1);
        receiver.Status=HttpStatusCode.Created;
        await Tick(10);
        check(receiver.Received.Count==1,"retry held until backoff expires");
        broker.Save(phone.Id,new(address,opts with{Blocked=true,Programs=true,Digest=true}),start.AddSeconds(11));
        broker=new Alerts(files,device,phones);
        var original=Files.Read<Address05>(files.PathOf("control/alerts-"+phone.Id+".json"));
        var waiting=Files.Read<Delivery05>(files.PathOf("reports/alerts-"+phone.Id+".json"));
        check(original.Id==waiting.Id && original.Options.Blocked && waiting.Attempts==1 &&
            waiting.Retry==start.AddSeconds(16),"a rollback can read the paired address, updated settings and retry deadline");
        bool Programs()=>JsonSerializer.SerializeToElement(broker.Status(phone.Id),Files.Json)
            .GetProperty("options").Deserialize<AlertOptions>(Files.Json)!.Programs;
        bool Weekly()=>JsonSerializer.SerializeToElement(broker.Status(phone.Id),Files.Json)
            .GetProperty("options").Deserialize<AlertOptions>(Files.Json)!.Digest;
        check(Programs() && Weekly(),"program and weekly alerts survive a restart without changing the older registration format");
        broker.Save(phone.Id,new(address,opts),start.AddSeconds(12));
        check(!Programs() && !Weekly() && !File.Exists(files.PathOf("control/program-notices-"+phone.Id+".json")),
            "turning off program alerts on the same phone clears its opt-in while a different notice is retrying");
        broker.Save(phone.Id,new(address,opts with{Programs=true}),start.AddSeconds(12));
        await Tick(13);
        check(receiver.Received.Count==1,"editing alerts on the same phone preserves its retry deadline");
        await Tick(16);
        await Tick(17);
        check(receiver.Received.Count==2 && receiver.Received.Last().Body=="Mia · Website · lesson.example",
            "editing phone options and restarting preserves a queued notification without duplicate delivery");
        broker.Test(phone.Id);
        check(Programs() && Files.Read<Address05>(files.PathOf("control/alerts-"+phone.Id+".json")).Test!=null,
            "a phone test keeps both program notifications and the rollback subscription");
        receiver.Status=HttpStatusCode.Gone;
        await Tick(19);
        files.History.Event("mia","requested","time","",start.AddSeconds(20));
        await Tick(21);
        check(receiver.Received.Count==3,"expired subscriptions stop");
        // A phone can still have the old PushSubscription while the provider
        // has already expired that address. Saving it must not restore "on".
        const string renewal="MT-005  saving the provider-expired endpoint cannot reactivate phone alerts";
        try{broker.Save(phone.Id,new(address,opts),start.AddSeconds(22));}
        catch(InvalidDataException){ /* rejecting a known-expired destination is correct */ }
        bool Subscribed()=>JsonSerializer.SerializeToElement(broker.Status(phone.Id),Files.Json)
            .GetProperty("subscribed").GetBoolean();
        if(Subscribed())throw new Exception(renewal+" (reported subscribed again after HTTP 410)");
        // Rotated key material must not reset an expired endpoint either.
        // Identical keys now keep the existing delivery cursor on edits.
        var rotated=address with {Auth=WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16))};
        try{broker.Save(phone.Id,new(rotated,opts),start.AddSeconds(22));}
        catch(InvalidDataException){}
        if(Subscribed())throw new Exception(renewal+" (accepted changed keys for an expired address)");
        check(true,renewal);
        address=address with {Endpoint="https://web.push.apple.com/replacement-subscription"};
        receiver.Status=HttpStatusCode.Created;
        broker.Save(phone.Id,new(address,opts),start.AddSeconds(22));
        check(Subscribed(),"a fresh endpoint can restore delivery after expiry");
        check(!Programs(),"a replacement subscription starts with its own program preference");
        var control=new Control(device,files,new TestTime(start),false);
        void Enable(bool enabled,bool import=false)
        {
            var policy=files.LoadPolicy(device);
            var next=policy.Checks with {Notifications=enabled};
            if(import)control.Import(FamilySettings.From(policy with{Computer=next}),policy.Revision);
            else control.Apply("mia",new(policy.Revision,"computer",Computer:next));
        }
        Enable(false);
        broker=new Alerts(files,device,phones);
        files.History.Event("mia","requested","site","paused.example",start.AddSeconds(23));
        await broker.Tick(null,http,start.AddSeconds(24),CancellationToken.None);
        check(JsonSerializer.SerializeToElement(broker.Status(phone.Id),Files.Json).GetProperty("state").GetString()=="Paused",
            "a restarted worker marks alerts paused without loading the sender key");
        files.History.Event("mia","requested","site","still-paused.example",start.AddSeconds(25));
        Enable(true);
        files.History.Event("mia","requested","site","resumed.example",start.AddSeconds(26));
        await Tick(27);
        await Tick(28);
        check(receiver.Received.Count==4 && receiver.Received.Last().Body.EndsWith("resumed.example"),
            "worker reboot during pause skips muted notices and keeps the first new request");
        Enable(false,true);
        files.History.Event("mia","requested","time","",start.AddSeconds(29));
        Enable(true,true);
        broker=new Alerts(files,device,phones);
        await Tick(30);
        check(receiver.Received.Count==4 && Subscribed(),"imported alert switches work between worker polls");
        files.History.Event("mia","requested","site","after-import.example",start.AddSeconds(31));
        await Tick(32);
        check(receiver.Received.Count==5 && receiver.Received.Last().Body.EndsWith("after-import.example"),
            "a new request after the settings import is delivered");
        files.History.Event("mia","requested","site","later.example",start.AddSeconds(32));
        broker.Save(phone.Id,new(address,opts with{QuietStart="11:00",QuietEnd="13:00",Detailed=false}),start.AddSeconds(32));
        await Tick(33);
        check(receiver.Received.Count==5,"an existing queued event respects newly enabled quiet hours");
        broker.Save(phone.Id,new(address,opts with{Requests=false}),start.AddSeconds(34));
        await Tick(35);
        broker.Save(phone.Id,new(address,opts),start.AddSeconds(36));
        await Tick(37);
        check(receiver.Received.Count==5,"disabling a category suppresses queued alerts even after re-enabling");
        files.History.Event("mia","requested","time","",start.AddHours(11).AddMinutes(59));
        files.History.Event("mia","reminded","time","",start.AddHours(11).AddMinutes(59));
        files.History.Event("mia","cutoff","time","",start.AddHours(11).AddMinutes(59));
        await Tick(43170);
        broker.Save(phone.Id,new(address,opts with{QuietStart=null,QuietEnd=null}),start.AddSeconds(43190));
        await Tick(43200);
        check(receiver.Received.Count==5,"yesterday's time requests, reminders and cutoff do not resurface after quiet hours");
        // The first five failures belong to yesterday's time request.
        // A new website request is still entitled to its own delivery retries.
        const string rollover="MT-006  a stale alert cannot spend the next request's retries";
        const int late=86400+11*3600+53*60;
        files.History.Event("mia","requested","time","",start.AddSeconds(late));
        receiver.Status=HttpStatusCode.ServiceUnavailable;
        foreach(int second in new[]{0,15,45,105,225})
        {
            broker=new Alerts(files,device,phones);
            await Tick(late+second);
        }
        var delayed=Files.Read<Delivery05>(files.PathOf("reports/alerts-"+phone.Id+".json"));
        check(delayed.Attempts==5 && delayed.Retry==start.AddSeconds(late+465),
            "restarting between failures remembers the individual alert and its exponential backoff");
        check(receiver.Received.Count==10,"the same time request has failed delivery five times before midnight");
        files.History.Event("mia","requested","site","newday.example",start.AddSeconds(late+450));
        await Tick(late+465);
        receiver.Status=HttpStatusCode.Created;
        broker=new Alerts(files,device,phones);
        await Tick(late+480);
        await Tick(late+481);
        int attempts=receiver.Received.Count(n=>n.Body.EndsWith("newday.example"));
        if(attempts!=2)throw new Exception(rollover+" (new notice attempted "+attempts+" time(s) instead of twice)");
        check(true,rollover);
        check(!File.Exists(files.PathOf("reports/notice-attempt-"+phone.Id+".json")),
            "successful delivery clears the separate retry identity");
        var afterMidnight=start.AddSeconds(late+481);
        broker.Save(phone.Id,new(address,new AlertOptions(Programs:true,Digest:true)),afterMidnight);
        foreach(var kind in new[]{"profile","category","together"})
            files.History.Event("mia","requested",kind,"",start.AddSeconds(late+419));
        files.History.Event("mia","digest","week","",afterMidnight);
        await Tick(late+482);
        check(receiver.Received.Count==12,"skip expired requests and a weekly alert after a child has turned digests off");
        Files.Write(files.PolicyFile,files.LoadPolicy(device) with {Family=Demo.Examples()});
        files.History.Event("noah","digest","week","",afterMidnight);
        await Tick(late+483);
        check(receiver.Received.Count==13 && receiver.Received.Last().Route=="digest/"+files.History.NewestEvent(),
            "deliver the opted-in weekly notification for an enabled profile");
        // The cleanup delay uses a real file timestamp. Pin it to the simulation.
        File.SetLastWriteTimeUtc(files.PathOf("control/alerts-"+phone.Id+".json"),start.AddSeconds(late).UtcDateTime);
        phones.Revoke(phone.Id);
        files.History.Event("mia","requested","time","",start.AddSeconds(late+482));
        await Tick(late+483);
        check(receiver.Received.Count==13 && !File.Exists(files.PathOf("reports/alerts-"+phone.Id+".json")) &&
            !File.Exists(files.PathOf("control/digest-notices-"+phone.Id+".json")) &&
            !File.Exists(files.PathOf("control/program-notices-"+phone.Id+".json")),
            "revoked phone never receives another alert and its delivery record is removed");
    }
}
