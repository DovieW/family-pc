using System.Security.Cryptography;
using System.Text.Json;

namespace FamilyPC;

// The update feed is public. No household identifiers, credentials, cookies or
// usage reports go to the repository. No URLs or commands come from the feed.
public sealed class ReleaseFeed(HttpClient http, UpdateSettings settings)
{
    public static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler {
            UseCookies=false,AllowAutoRedirect=false,ConnectTimeout=TimeSpan.FromSeconds(15),
            PooledConnectionLifetime=TimeSpan.FromMinutes(3),MaxConnectionsPerServer=2
        }) { Timeout=TimeSpan.FromMinutes(4) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FamilyPC-Updates/1.0");
        return client;
    }

    private async Task Copy(string endpoint, Stream destination, long limit, CancellationToken token)
    {
        var uri = new Uri($"https://github.com/{settings.Repository}/releases/{endpoint}");
        for(int hop=0;hop<5;hop++)
        {
            Guard.That(uri.Scheme=="https" && uri.IsDefaultPort && uri.UserInfo.Length==0 &&
                uri.Host is "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com",
                "Unrecognized update location.");
            using var response = await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                uri = new Uri(uri,response.Headers.Location ?? throw new InvalidDataException("Empty redirect."));
                continue;
            }
            response.EnsureSuccessStatusCode();
            Guard.That(response.Content.Headers.ContentLength is not long declared || declared<=limit,"Unexpected release size.");
            await using var data = await response.Content.ReadAsStreamAsync(token);
            var buffer = new byte[64*1024];
            int read;
            while ((read=await data.ReadAsync(buffer,token))>0)
            {
                limit-=read;
                Guard.That(limit>=0,"Unexpected download size.");
                await destination.WriteAsync(buffer.AsMemory(0,read),token);
            }
            return;
        }
        throw new InvalidDataException("Too many release redirects.");
    }
    public async Task<ReleaseInfo?> Latest(CancellationToken token)
    {
        settings.Validate();
        using var body = new MemoryStream();
        using var sig = new MemoryStream();
        try { await Copy("latest/download/"+ReleaseInfo.Manifest,body,4096,token); }
        catch (HttpRequestException e) when (e.StatusCode==System.Net.HttpStatusCode.NotFound) { return null; }
        await Copy("latest/download/"+ReleaseInfo.Signature,sig,1024,token);
        return ReleaseInfo.Verify(settings,body.ToArray(),sig.ToArray());
    }
    public async Task Download(ReleaseInfo info,string path,CancellationToken token)
    {
        var tag = "v"+ReleaseInfo.Parse(info.Version);
        await using var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,true);
        await Copy($"download/{tag}/{ReleaseInfo.Archive}",file,info.Bytes,token);
        await file.FlushAsync(token);
        info.CheckPackage(file);
    }
}

public sealed class QuietTime(TimeProvider clock)
{
    private long? since;
    private long? previous;
    public void Reset() => since=previous=null;
    public bool Ready(UpdateSettings config, int localHour, bool busy)
    {
        var now = clock.GetTimestamp();
        if (busy || !config.InWindow(localHour)) { Reset(); return false; }
        // Resume from sleep, a clock gap or a busy machine always starts a new quiet interval.
        if (previous is not long last || clock.GetElapsedTime(last,now)>TimeSpan.FromSeconds(45)) since=now;
        since ??= now;
        previous=now;
        return clock.GetElapsedTime(since.Value,now) >= TimeSpan.FromMinutes(config.QuietMinutes);
    }
}

public sealed record UpdateReport(string State, DateTimeOffset At, string? Offered = null);
public sealed record VersionFloor(string Version);
