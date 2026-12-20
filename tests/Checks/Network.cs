using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using FamilyPC;

internal static class Network
{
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
            var edit = new Change(files.LoadPolicy(enrolled).Revision, "pause", false);
            var path = "/api/children/mia";
            check((await client.PostAsJsonAsync(path,edit)).IsSuccessStatusCode,"authenticated change");
            check((await client.PostAsJsonAsync(path,edit)).StatusCode == HttpStatusCode.Conflict,"HTTP version conflict");
            var phone = pairing.Find(handler.CookieContainer.GetCookies(client.BaseAddress)["__Host-family-pc"]?.Value)!;
            check((await client.PostAsJsonAsync("/api/phones/" + phone.Id + "/revoke",new {})).IsSuccessStatusCode,"sign out");
            check((await client.GetAsync("/api/home")).StatusCode == HttpStatusCode.Unauthorized, "revocation takes effect");
        }
        finally { await app.StopAsync(); }
    }
}
