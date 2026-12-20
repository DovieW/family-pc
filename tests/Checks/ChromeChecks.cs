using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using FamilyPC;

internal static class ChromeChecks
{
    public static async Task Run(string root, Action<bool,string> check)
    {
        var files = new Files(Path.Combine(root, "chrome"));
        Demo.Create(files);
        var device = files.LoadDevice();
        var child = device.Children.First(c => c.Id == "mia");
        var now = new DateTimeOffset(2026,12,21,9,0,0,TimeSpan.Zero);
        var clock = new TestTime(now);
        var control = new FamilyPC.Control(device, files, clock, false);
        var db = files.History;

        static byte[] Command(string action, string? value=null) =>
            JsonSerializer.SerializeToUtf8Bytes(new ChromeRequest(action, value), ChromeRequests.Json);
        ChromeStatus Send(string action, string? value=null, int elapsed=0)
        {
            var rule = files.LoadPolicy(device).Rules[child.Id];
            return ChromeRequests.Handle(Command(action,value), db, child, device.Enforce, rule,
                rule.At(now.DateTime,1200), now.AddSeconds(elapsed));
        }
        static void Reject(Action operation)
        {
            try { operation(); }
            catch (Exception e) when (e is JsonException or InvalidDataException) { return; }
            throw new Exception("Accepted unsupported Chrome request");
        }
        foreach (var kind in new[]{"app","install","usb","pause","approve","live","bonus","other"})
            Reject(()=>Send(kind));
        Reject(()=>Send("site","https://school.test/path?q=user"));
        Reject(()=>Send("site","localhost"));
        Reject(()=>Send("status","site.test"));
        Reject(()=>Send("time","90"));
        Reject(()=>Send("remind","not-an-id"));
        Reject(()=>ChromeRequests.Parse("""{"action":"time","user":"noah"}"""u8));
        Reject(()=>ChromeRequests.Parse("""{"action":"status","shareReady":true}"""u8));
        Reject(()=>ChromeRequests.Parse("""{"action":"status","program":"chrome"}"""u8));
        check(db.Requests(child.Id).Length==0,"Chrome rejects unsupported commands, identity and companion fields");
        db.Submit(child.Id,"usb","",now);
        var other=db.Requests("noah").First();
        Reject(()=>Send("remind", other.Id, 1800));
        Reject(()=>Send("remind", db.Requests(child.Id).Single().Id, 1800));
        var start=Send("status");
        check(start is { Name:"Mia", Enforce:false, Remaining:4200, Feedback:null, Requests.Length:0 }
            && start.Approved.Contains("typing.com") && start.WebMode=="approved","popup returns only its own browser and time requests");
        var pending=Send("site"," Science.Example. ");
        var site=pending.Requests.Single();
        check(site is { Kind:"site",Target:"science.example",Status:"pending",WaitSeconds:900 } &&
            pending.Feedback==History.RequestSent,"Chrome sends a domain through the request inbox");
        check(Send("site","science.example").Feedback!=History.RequestSent &&
            db.Requests(child.Id).Length==2,"Chrome duplicate website request suppressed");
        var early=Send("remind",site.Id,899).Requests.Single();
        check(early.Reminders==0 && early.WaitSeconds==1,"Chrome reminder must wait the full 15 minutes");
        var later=Send("remind",site.Id,900).Requests.Single();
        check(later.Reminders==1 && later.WaitSeconds==900,"Chrome reminder eligible at 15 minutes");
        check(Send("status",null,1800).Requests.Single().WaitSeconds==0,"Chrome cooldown stops at zero");
        check(Send("status",null,-60).Requests.Single().WaitSeconds==900,"clock change cannot stretch the displayed cooldown");
        var next=Send("time",elapsed:901);
        check(next.Requests.Length==2 && next.Requests.Any(w=>w.Kind=="time") &&
            files.LoadPolicy(device).Revision==1,"time and site requests cannot change rules");
        clock.Time=now.AddMinutes(16);
        control.Apply(child.Id,new(1,"approve",RequestId:site.Id));
        var result=Send("status",elapsed:1000);
        check(result.Approved.Contains("science.example") && result.Requests.Single(w=>w.Id==site.Id).Status=="approved",
            "parent decision is visible before archival");
        Reject(()=>Send("remind",site.Id,1900));
        check(db.Requests("noah").Single()==other, "popup leaves other profiles untouched");
        var before=db.Requests(child.Id);
        var waiting=before.Single(w=>w.Kind=="time");
        void Set(ChildOptions options) => control.Apply(child.Id,
            new(files.LoadPolicy(device).Revision,"options",Options:options));
        Set(new(ChromeRequests:false));
        check(Send("site","secret.example") is { Name:"", Enforce:false, Remaining:0, WebMode:"off", Reason:"off",
            Approved.Length:0,Blocked.Length:0,Requests.Length:0,
            Options: { Enabled:false, Site:false, Time:false, Reminders:false, HasLimit:false } },
            "disabled Chrome popup supplies no name, status, rules or requests");
        Set(new(Requests:false));
        check(!Send("time").Options.Enabled && !Send("remind",waiting.Id,2400).Options.Enabled,
            "disabling requests also disables Chrome");
        Set(new(AskSite:false,AskTime:false));
        check(Send("site","secret.example") is { Options: {Enabled:true,Site:false,Time:false},Approved.Length:0,
            Requests.Length:2,Feedback:"Your family turned off this kind of request." } &&
            Send("time").Feedback!=History.RequestSent,"disable both actions while retaining replies");
        Reject(()=>Send("remind",waiting.Id,2400));
        Set(new(Reminders:false));
        check(Send("remind",waiting.Id,2400) is {Options.Reminders:false,Feedback:"Your family turned off this kind of request."},
            "reminders independently disabled in the worker");
        Set(new(Activity:false));
        check(Send("status") is { Remaining:0, Options: { Time:false, HasLimit:false, Site:true } },"activity off hides time in Chrome");
        Set(new(DailyLimit:false));
        check(Send("status").Options is { Time:false, HasLimit:false, Site:true },"no time action with an unlimited budget");
        Set(new(Websites:false));
        check(Send("site","secret.example") is { WebMode:"off", Options: {Site:false, Time:true, HasLimit:true}, Approved.Length:0 },
            "no site action or website rules when filtering is off");
        check(db.Requests(child.Id).SequenceEqual(before),"disabled popup actions leave history unchanged");
        Set(new());

        const string origin="chrome-extension://abcdefghijklmnopabcdefghijklmnop/";
        const string exe=@"C:\Program Files\FamilyPC\build\FamilyPC.exe";
        static JsonElement Manifest(string[] origins) => JsonSerializer.SerializeToElement(new {
            name="app.family_pc.requests",type="stdio",path=exe,allowed_origins=origins });
        var manifest=Manifest([origin]);
        check(ChromeHost.Matches([origin],manifest,exe) &&
            ChromeHost.Matches([origin,"--parent-window=155"],manifest,exe),"Chrome origin and optional window argument");
        check(!ChromeHost.Matches([],manifest,exe) && !ChromeHost.Matches([origin,"--admin"],manifest,exe) &&
            !ChromeHost.Matches([origin,"--parent-window=0","extra"],manifest,exe) &&
            !ChromeHost.Matches([origin],manifest,exe+".old") &&
            !ChromeHost.Matches([origin],Manifest(["*"]),exe) &&
            !ChromeHost.Matches([origin],Manifest([origin,origin]),exe) &&
            !ChromeHost.Matches(["chrome-extension://*/"],Manifest(["chrome-extension://*/"]),exe),
            "Chrome host requires an exact single extension and the current executable");

        using var framed=new MemoryStream();
        byte[] input=Command("site","CATS.Example");
        await ChromeHost.Write(framed,input,default);
        check(BinaryPrimitives.ReadInt32LittleEndian(framed.ToArray())==input.Length,"native messages use a little-endian byte length");
        framed.Position=0;
        var canonical=await ChromeHost.Read(framed,default);
        check(canonical.SequenceEqual(Command("site","cats.example")),"native host validates before forwarding");
        foreach(int length in new[]{0,-1,ChromeRequests.MaxInput+1,2})
        {
            using var malformed=new MemoryStream(BitConverter.GetBytes(length));
            bool failed=false;
            try { await ChromeHost.Read(malformed,default); }
            catch (InvalidDataException) when (length != 2) { failed=true; }
            catch (EndOfStreamException) when (length == 2) { failed=true; }
            check(failed,"reject oversized, truncated or empty Chrome message "+length);
        }
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var token=stop.Token;
        string address="family-pc-test-"+Guid.NewGuid().ToString("N");
        await using var server=new NamedPipeServerStream(address, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client=new NamedPipeClientStream(".",address,PipeDirection.InOut,PipeOptions.Asynchronous);
        await Task.WhenAll(server.WaitForConnectionAsync(token),client.ConnectAsync(token));
        var exchange=ChromeHost.Exchange(client, canonical, token);
        var message=new byte[canonical.Length+2];
        await server.ReadExactlyAsync(message,token);
        check(message[0]=='@' && message[^1]=='\n' && message.AsSpan(1,canonical.Length).SequenceEqual(canonical),
            "popup pipe traffic is distinct from companion usage");
        var reply=JsonSerializer.SerializeToUtf8Bytes(result,ChromeRequests.Json);
        await server.WriteAsync(reply.AsMemory(0,10),token);
        await server.WriteAsync(reply.AsMemory(10),token);
        await server.WriteAsync("\n"u8.ToArray(),token);
        check((await exchange).SequenceEqual(reply),"native host reads a fragmented response");
    }
}
