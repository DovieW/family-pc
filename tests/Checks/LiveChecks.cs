using System.Text.Json;
using FamilyPC;
using Microsoft.AspNetCore.Http;

internal static class LiveChecks
{
    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long GetTimestamp() => ticks;
        public override long TimestampFrequency => 1000;
        internal void Advance(int milliseconds) => ticks += milliseconds;
    }
    private sealed class Picture : ILiveSource
    {
        internal bool Closed, Granted;
        internal Task<byte[]>? Pending;
        public void Dispose() => Closed = true;
        public Task<byte[]> Next(byte quality,CancellationToken token)
        {
            var pending=Pending;
            Pending=null;
            return pending ?? Task.FromResult(Granted ? new byte[]{255,216,quality,255,217} : []);
        }
    }
    private static int Status(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode ?? 200;
    public static async Task Run(Device device,Action<bool,string> check)
    {
        var child = device.Children[0];
        var clock = new Clock();
        bool online = true;
        Picture picture = new();
        using var live = new LiveView(clock,c=> c == child && online,_=>picture=new());
        string Ask()
        {
            var request = (IValueHttpResult)live.Ask(child,"a");
            return JsonSerializer.SerializeToElement(request.Value).GetProperty("Id").GetString()!;
        }
        check(Status(live.Ask(device.Children[1],"a"))==422,"locked child cannot share");
        check(Status(live.Ask(child,""))==422,"viewer identity required");
        var id = Ask();
        async Task<int> Frame(string viewer="a",string mode="auto") =>
            Status(await live.Frame(new(id,mode),viewer,CancellationToken.None));
        check(Status(live.Ask(child,"b"))==423,"one viewer at a time");
        check(await Frame("b")==410,"invitation bound to phone");
        check(await Frame(mode:"invalid")==400,"reject unsupported live quality");
        check(await Frame()==202,"no image while waiting for permission");
        picture.Granted=true;
        check(await Frame()==200,"authorized viewer receives a frame");
        check(await Frame()==429,"no bursts of pictures");
        live.Stop("b",id);
        check(live.InUse,"unrelated phone cannot stop another viewer");
        online=false;
        clock.Advance(2000);
        check(await Frame()==410 && picture.Closed,"session change clears sharing source");
        online=true;
        check(Status(live.Ask(child,"a"))==429,"repeated requests wait for cooldown");
        clock.Advance(18000);
        id=Ask();
        clock.Advance(7000);
        check(!live.InUse && picture.Closed,"disconnected viewer expires");
        clock.Advance(22000);
        id=Ask();
        for(int n=0;n<8;n++) { clock.Advance(5000); if (await Frame()!=202) throw new Exception("Invite ended early"); }
        clock.Advance(5000);
        check(await Frame()==410 && picture.Closed,"unanswered invitations expire");
        id=Ask();
        picture.Granted=true;
        for(int n=0;n<120;n++) { if (await Frame()!=200) throw new Exception("Viewing ended early"); clock.Advance(5000); }
        check(!live.InUse && picture.Closed,"ten-minute viewing limit");
        id=Ask();
        live.Stop("a");
        check(!live.InUse && picture.Closed,"revoking a phone ends viewing");
        clock.Advance(21000);
        id=Ask();
        live.Pause(child.Id);
        check(!live.InUse && picture.Closed,"pausing ends viewing");
        clock.Advance(20000);
        id=Ask();
        picture.Granted=true;
        check(await Frame()==200,"start a new sharing session");
        clock.Advance(95);
        check(await Frame()==200,"frame interval includes 95 ms");
        live.Stop("a","old-request");
        check(live.InUse,"an old Stop cannot affect a newer sharing request");
        live.Stop("a",id);
        check(!live.InUse && picture.Closed,"matching Stop releases the picture source");
        clock.Advance(20000);
        id=Ask();
        var delayed=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        picture.Pending=delayed.Task;
        var first=Frame();
        check(await Frame()==429,"only one in-flight picture");
        live.Stop("a",id);
        delayed.SetResult([255,216,255,217]);
        check(await first==410 && !live.InUse,"discard a late frame after Stop");
        clock.Advance(20000);
        id=Ask();
        picture.Granted=true;
        check(Status(await live.Frame(new(id),"a",new CancellationToken(true)))==410 && !live.InUse && picture.Closed,
            "cancelled viewer closes the source even when it returns a frame");
        clock.Advance(20000);
        id=Ask();
        picture.Pending=Task.FromException<byte[]>(new IOException());
        check(await Frame()==410 && !live.InUse && picture.Closed,"a disconnected local display closes the session immediately");
        foreach(var fault in new Exception[]{new InvalidDataException(),new UnauthorizedAccessException(),
            new TimeoutException(),new OperationCanceledException(),new InvalidOperationException()})
        {
            clock.Advance(20000);
            id=Ask();
            picture.Pending=Task.FromException<byte[]>(fault);
            check(await Frame()==410 && !live.InUse && picture.Closed,
                "a display source failure ends the view and disposes the source · "+fault.GetType().Name);
        }
        byte[] jpeg=[255,216,4,5,6,255,217];
        using var stream=new MemoryStream();
        await Sharing.WriteAsync(stream,jpeg,default);
        stream.Position=0;
        check((await Sharing.ReadAsync(stream,default)).SequenceEqual(jpeg),"picture framing");
        foreach(int length in new[]{4,Sharing.MaxBytes})
        {
            var bytes=new byte[length];
            bytes[0]=bytes[^2]=255;
            bytes[1]=216; bytes[^1]=217;
            using var edge=new MemoryStream();
            await Sharing.WriteAsync(edge,bytes,default);
            edge.Position=0;
            check((await Sharing.ReadAsync(edge,default)).SequenceEqual(bytes),"frame transport boundary "+length);
        }
        foreach(byte[] invalid in new byte[][]{[255,255,255,255],[1,0,16,0],[4,0,0,0,0,0,0,0],
            [4,0,0,0,255,216,255,0],[4,0,0,0,0,216,255,217],[4,0,0,0,255,0,255,217]})
        {
            try { _=await Sharing.ReadAsync(new MemoryStream(invalid),default); throw new Exception("Accepted invalid picture"); }
            catch(InvalidDataException) { check(true,"reject malformed frame or oversized allocation"); }
        }
    }
}
