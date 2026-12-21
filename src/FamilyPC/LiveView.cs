using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace FamilyPC;

public record Invite(string Child);
public record ViewRequest(string Id, string Mode = "auto");

public interface ILiveSource : IDisposable
{
    Task<byte[]> Next(byte quality, CancellationToken token);
}

[SupportedOSPlatform("windows")]
internal sealed class LocalDisplay(Child child) : ILiveSource
{
    [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint id);
    private readonly NamedPipeClientStream pipe = new(".", Sharing.Pipe(child.Sid), PipeDirection.InOut,
        PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
    private bool started;
    private void RequireConsole()
    {
        if (!GetNamedPipeServerSessionId(pipe.SafePipeHandle, out uint session) ||
            session == 0 || session == uint.MaxValue || session != WTSGetActiveConsoleSessionId())
            throw new IOException("Console changed.");
    }
    public async Task<byte[]> Next(byte quality, CancellationToken token)
    {
        if (!started)
        {
            await pipe.ConnectAsync(1300,token);
            started = true;
        }
        RequireConsole();
        await pipe.WriteAsync(new byte[] { quality },token);
        byte[] frame = await Sharing.ReadAsync(pipe,token);
        RequireConsole();
        return frame;
    }
    public void Dispose() => pipe.Dispose();
}

// The viewer must request each frame. No queue, video files, LAN listener
// or background capture. Dropped requests release the Windows pipe.
public sealed class LiveView(TimeProvider time, Func<Child,bool> eligible, Func<Child,ILiveSource> connect,
    bool demo = false) : ServiceLoop
{
    private sealed class Session(Child child, string owner, long created, ILiveSource source)
    {
        public readonly string Id = Guid.NewGuid().ToString("N");
        public readonly string Owner = owner;
        public readonly Child Child = child;
        public readonly long Created = created;
        public readonly ILiveSource Source = source;
        public long LastRequest = created, LastCheck = created;
        public bool Received, Busy;
    }
    private Session? current;
    private long? lastInvite;
    private readonly object gate = new();
    private TimeSpan Age(long start) => time.GetElapsedTime(start);
    private void End()
    {
        var old = current;
        current = null;
        old?.Source.Dispose();
    }
    private void Check()
    {
        if (current is not { } s) return;
        if (Age(s.Created).TotalSeconds >= (s.Received ? Sharing.MaximumSeconds : Sharing.InviteSeconds) ||
            Age(s.LastRequest).TotalSeconds >= Sharing.SilenceSeconds)
        {
            End();
            return;
        }
        if (Age(s.LastCheck).TotalSeconds < 2) return;
        s.LastCheck = time.GetTimestamp();
        try { if (!eligible(s.Child)) End(); }
        catch (Exception) { End(); }
    }

    public IResult Ask(Child? child, string owner)
    {
        lock (gate)
        {
            Check();
            if (child == null || owner.Length == 0 || !eligible(child)) return Results.StatusCode(422);
            if (current != null) return Results.StatusCode(423);
            if (!demo && lastInvite.HasValue && Age(lastInvite.Value).TotalSeconds < 20) return Results.StatusCode(429);
            lastInvite = time.GetTimestamp();
            current = new(child,owner,lastInvite.Value,connect(child));
            return Results.Json(new { current.Id, seconds = Sharing.MaximumSeconds, demo });
        }
    }

    public async Task<IResult> Frame(ViewRequest input, string owner, CancellationToken token)
    {
        byte mode = input.Mode switch { "low" => 1, "auto" => 2, "detail" => 3, _ => 0 };
        if (mode == 0) return Results.BadRequest();
        Session s;
        lock (gate)
        {
            Check();
            if (current == null || current.Owner != owner || current.Id != input.Id) return Gone();
            s = current;
            if (s.Busy || (s.Received && Age(s.LastRequest).TotalMilliseconds < 95)) return Results.StatusCode(429);
            s.Busy = true;
            s.LastRequest = time.GetTimestamp();
        }
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            var bytes = await s.Source.Next(mode,deadline.Token);
            lock (gate)
            {
                Check();
                if (current != s || deadline.IsCancellationRequested) { if (current == s) End(); return Gone(); }
                if (bytes.Length == 0)
                {
                    if (s.Received) { End(); return Gone(); }
                    return Results.StatusCode(202);
                }
                s.Received = true;
                return Results.Bytes(bytes,demo ? "image/svg+xml" : "image/jpeg");
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
            TimeoutException or OperationCanceledException or InvalidOperationException)
        {
            lock (gate) { if (current == s) End(); }
            return Gone();
        }
        finally { lock (gate) s.Busy = false; }
    }
    private static IResult Gone() => Results.StatusCode(410);

    public void Stop(string owner,string? id = null)
    {
        lock (gate)
            if (current is { } s && s.Owner == owner && (id == null || s.Id == id)) End();
    }
    public void Pause(string child)
    {
        lock (gate) if (current?.Child.Id == child) End();
    }
    public bool InUse { get { lock (gate) { Check(); return current != null; } } }
    protected override async Task RunLoop(CancellationToken token)
    {
        using var tick = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try { while (await tick.WaitForNextTickAsync(token)) lock (gate) Check(); }
        finally { lock (gate) End(); }
    }

    internal static LiveView Create(Device device, Files files,bool demo)
    {
        bool Available(Child child)
        {
            var usage = files.LoadUsage();
            var current=files.LoadPolicy(device);
            var policy=current.Rules[child.Id];
            if(current.Live?.Joint?.Host==child.Id || !demo && usage.Revision!=current.Revision)return false;
            return (demo || (DateTimeOffset.UtcNow - usage.Updated).TotalSeconds is >= -5 and <= 35) &&
                usage.Now.GetValueOrDefault(child.Id) is { Companion:true, State: "active" or "idle" } reading &&
                !policy.Paused && (policy.ShareMode == "ask" || policy.ShareMode == "signin" && reading.ShareReady);
        }
        return new(TimeProvider.System, Available, child => demo ? new DemoDisplay() :
            OperatingSystem.IsWindows() ? new LocalDisplay(child) : throw new PlatformNotSupportedException(),demo);
    }

    public void Map(WebApplication app, Device device)
    {
        string Viewer(HttpContext ctx) => (string?)ctx.Items["phone"] ?? (demo ? "demo" : "");
        app.MapPost("/api/live/request",(Invite input,HttpContext ctx) =>
            Ask(device.Children.FirstOrDefault(c => c.Id == input.Child), Viewer(ctx)));
        app.MapPost("/api/live/frame",(ViewRequest input,HttpContext ctx) => Frame(input,Viewer(ctx),ctx.RequestAborted));
        app.MapPost("/api/live/stop",(ViewRequest input,HttpContext ctx) =>
        {
            if (string.IsNullOrEmpty(input.Id)) return Results.BadRequest();
            Stop(Viewer(ctx),input.Id);
            return Results.NoContent();
        });
    }
}
