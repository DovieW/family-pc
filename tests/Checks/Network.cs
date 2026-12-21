using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using FamilyPC;

internal static class Network
{
    internal static async Task CheckedService(Files files)
    {
        var device = files.LoadDevice();
        using var issuer = X509CertificateLoader.LoadCertificateFromFile(files.PathOf("FamilyPC.cer"));
        var handler = new SocketsHttpHandler
        {
            UseProxy = false, SslOptions = new()
            {
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { issuer },
                    RevocationMode = X509RevocationMode.NoCheck
                }
            }
        };
        var origin = "https://" + device.Host + ":8443";
        using var client = new HttpClient(handler) { BaseAddress = new(origin), Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.Add("X-Family-PC","1");
        client.DefaultRequestHeaders.Add("Origin",origin);
        var saved = files.PathOf("test-session.txt");
        if (File.Exists(saved))
            handler.CookieContainer.SetCookies(client.BaseAddress, "__Host-family-pc=" + File.ReadAllText(saved) + "; Secure; Path=/");
        else
        {
            var code = new Pairings(files,TimeProvider.System).Issue();
            (await client.PostAsJsonAsync("/api/pair",new PairRequest(code))).EnsureSuccessStatusCode();
            File.WriteAllText(saved, handler.CookieContainer.GetCookies(client.BaseAddress)["__Host-family-pc"]!.Value);
        }
        var home = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/home");
        if (!home.GetProperty("fresh").GetBoolean() || home.GetProperty("enforce").GetBoolean())
            throw new Exception("Expected a current preview.");
    }

    internal static async Task Test(Files files, Device enrolled, Action<bool,string> check)
    {
        var sample = enrolled with { Host = "127.0.0.1" };
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var origin = $"https://{sample.Host}:{port}";
        LocalCertificate.Create(files, sample.Host);
        using var issuer = X509CertificateLoader.LoadCertificateFromFile(files.PathOf("FamilyPC.cer"));
        var handler = new SocketsHttpHandler
        {
            UseProxy = false, SslOptions = new()
            {
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { issuer },
                    RevocationMode = X509RevocationMode.NoCheck
                }
            }
        };
        using var writer=new ParentWriter(sample,files);
        await writer.StartAsync(default);
        await writer.Ready.WaitAsync(TimeSpan.FromSeconds(10));
        await using var app = Dashboard.Create(sample, files, IPAddress.Loopback, port, false);
        await app.StartAsync();
        using var client = new HttpClient(handler) { BaseAddress = new(origin) };
        try
        {
            var res = await client.GetAsync("/");
            check(res.IsSuccessStatusCode && res.Headers.Contains("Content-Security-Policy"), "HTTPS UI and security headers");
            check((await client.GetAsync("/api/home")).StatusCode == HttpStatusCode.Forbidden, "header required");
            client.DefaultRequestHeaders.Add("X-Family-PC","1");
            check((await client.GetAsync("/api/home")).StatusCode == HttpStatusCode.Unauthorized, "pairing required");
            check((await client.GetAsync("/api/options")).StatusCode == HttpStatusCode.Unauthorized,"pair before viewing controls");
            using (var blocked = new HttpRequestMessage(HttpMethod.Post,"/api/live/request") { Content=JsonContent.Create(new Invite("mia")) })
            {
                blocked.Headers.Add("Origin",origin);
                check((await client.SendAsync(blocked)).StatusCode==HttpStatusCode.Unauthorized,"unpaired live request denied");
            }
            var shell = await client.GetStringAsync("/sw.js");
            check(shell.Contains("/icon-192.png") && !shell.Contains("__BUILD__") && !shell.Contains("/api/"),"versioned PWA shell excludes private routes");
            var pairing = new Pairings(files,TimeProvider.System);
            var ticket = new PairRequest(pairing.Issue());
            check((await client.PostAsJsonAsync("/api/pair",ticket)).StatusCode == HttpStatusCode.Forbidden, "origin required");
            client.DefaultRequestHeaders.Add("Origin", origin);
            res = await client.PostAsJsonAsync("/api/pair",ticket);
            check(res.StatusCode == HttpStatusCode.NoContent && res.Headers.GetValues("Set-Cookie").Single()
                .Contains("httponly", StringComparison.OrdinalIgnoreCase), "secure phone paired");
            check((await client.PostAsJsonAsync("/api/pair",ticket)).StatusCode == HttpStatusCode.Unauthorized, "code cannot be reused");
            res = await client.GetAsync("/api/home");
            check(res.IsSuccessStatusCode && res.Headers.CacheControl?.NoStore == true, "authenticated dashboard, no cache");
            files.History.Event("","updated","product","Sample program",DateTimeOffset.UtcNow,"2.0 → 2.1");
            var noticePath="/api/program-notice/"+files.History.NewestEvent();
            var notice=await client.GetAsync(noticePath);
            check(notice.IsSuccessStatusCode && notice.Headers.CacheControl?.NoStore==true &&
                await notice.Content.ReadFromJsonAsync<FamilyEvent>() is {Child:"",Kind:"product",Note:"2.0 → 2.1"},
                "a paired phone can open the exact shared program event without caching it");
            files.History.Event("mia","requested","site","lesson.example",DateTimeOffset.UtcNow);
            check((await client.GetAsync("/api/program-notice/"+files.History.NewestEvent())).StatusCode==HttpStatusCode.NotFound,
                "a program notification link only returns a software change");
            var friday=DateTimeOffset.Parse("2026-12-25T16:15:00Z");
            files.History.Weekly("noah",new(2026,12,25),friday);
            var weeklyPath="/api/weekly-notice/"+files.History.NewestEvent();
            check((await client.GetAsync(weeklyPath)).StatusCode==HttpStatusCode.NotFound &&
                (await client.GetAsync("/api/program-notice/"+files.History.NewestEvent())).StatusCode==HttpStatusCode.NotFound,
                "weekly links cannot cross event types or bypass the digest switch");
            var edit = new Change(files.LoadPolicy(enrolled).Revision, "pause", false);
            var path = "/api/children/mia";
            check((await client.PostAsJsonAsync(path,edit)).IsSuccessStatusCode,"authenticated change");
            check((await client.PostAsJsonAsync(path,edit)).StatusCode == HttpStatusCode.Conflict,"HTTP version conflict");
            var current=edit.Revision+1;
            check((await client.GetAsync("/api/options")).IsSuccessStatusCode,"paired phone can load control labels");
            check((await client.PostAsJsonAsync(path,new {revision=current,action="options",options=new {activity=false}}))
                .StatusCode==HttpStatusCode.BadRequest,"incomplete phone settings cannot reset the other switches");
            var policy=new Change(current,"options",Options:new ChildOptions(IdleLockMinutes:6,BlockIncognito:false));
            check((await client.PostAsJsonAsync(path,policy)).IsSuccessStatusCode &&
                files.LoadPolicy(enrolled).Rules["mia"].Controls==policy.Options,"phone writes the same settings used by Windows");
            var phone = pairing.Find(handler.CookieContainer.GetCookies(client.BaseAddress)["__Host-family-pc"]?.Value)!;
            var partner=pairing.CreateParent("Jamie");
            using var browser=new SocketsHttpHandler
            {
                UseProxy=false,SslOptions=new(){CertificateChainPolicy=handler.SslOptions.CertificateChainPolicy!.Clone()}
            };
            using var second=new HttpClient(browser){BaseAddress=new(origin)};
            second.DefaultRequestHeaders.Add("X-Family-PC","1");
            second.DefaultRequestHeaders.Add("Origin", origin);
            var pairSecond=await second.PostAsJsonAsync("/api/pair",new PairRequest(pairing.Issue(partner)));
            check(pairSecond.IsSuccessStatusCode,"second parent pairs separately");
            check((await second.PostAsJsonAsync("/api/phones/"+phone.Id+"/revoke",new{})).StatusCode==HttpStatusCode.Forbidden &&
                (await client.GetAsync("/api/home")).IsSuccessStatusCode,"phones cannot remove another parent's device");
            var plan=Demo.Examples();
            var child=plan.For("mia");
            // A realistic multi-profile policy exceeds the small request limit for ordinary API operations.
            plan.Children["mia"]=child with {Profiles=child.Profiles.Concat(Enumerable.Range(0,19).Select(i=>
                new Profile("sample-"+i,"Sample "+i,Sites:Enumerable.Range(1,25).Select(n=>$"site{n}.example").ToArray()))).ToArray()};
            var full=new Change(current+1,"family",Family:plan);
            var save=await second.PostAsJsonAsync(path,full);
            check(save.IsSuccessStatusCode && files.LoadPolicy(enrolled).Plan.For("mia").Profiles.Length==22 &&
                files.History.Edits().First().Actor=="Jamie","second parent can save a large family plan through the worker");
            var weekly=await second.GetAsync(weeklyPath);
            var week=await weekly.Content.ReadFromJsonAsync<Dictionary<string,string>>();
            check(weekly.IsSuccessStatusCode && weekly.Headers.CacheControl?.NoStore==true &&
                week?["child"]=="noah" && week["end"]=="2026-12-20",
                "a late-week notification selects the right child and last complete week");
            var message=await second.PostAsJsonAsync("/api/message/mia",new MessageInput("Have a good day!"));
            check(message.IsSuccessStatusCode && files.History.Letters("mia").First().Author=="Jamie",
                "messages use the current parent identity in the worker");
            var competing=new Change(current+2,"activate",Key:"study",Minutes:15);
            var responses=await Task.WhenAll(client.PostAsJsonAsync(path,competing),second.PostAsJsonAsync(path,competing));
            check(responses.Count(r=>r.IsSuccessStatusCode)==1 && responses.Count(r=>r.StatusCode==HttpStatusCode.Conflict)==1,
                "only one simultaneous parent edit commits at a given revision");
            pairing.RemoveParent(partner);
            check((await second.GetAsync("/api/home")).StatusCode==HttpStatusCode.Unauthorized,
                "Windows administrator removes all devices belonging to one parent");
            check((await client.PostAsJsonAsync("/api/phones/" + phone.Id + "/revoke",new {})).IsSuccessStatusCode,"sign out");
            check((await ParentWriter.Send(files,new(phone.Id,"mia",null,"Old session"),default)).Status==403,
                "worker rejects a request if the phone was revoked before dispatch");
            check((await client.GetAsync("/api/home")).StatusCode == HttpStatusCode.Unauthorized, "revocation takes effect");
            check((await client.GetAsync(weeklyPath)).StatusCode==HttpStatusCode.Unauthorized,
                "a revoked phone cannot follow a weekly digest");
            check((await client.GetAsync(noticePath)).StatusCode==HttpStatusCode.Unauthorized,
                "a revoked phone cannot follow a program alert");
        }
        finally { await app.StopAsync(); await writer.StopAsync(default); }
    }
}
