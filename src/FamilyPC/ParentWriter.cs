using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;

namespace FamilyPC;

// The LAN service has read-only access to the activity database. Forward just
// typed family edits and letters. No SQL, file names or actor labels cross here.
internal sealed record ParentEdit(string Phone,string Child,Change? Change,string? Message);
internal sealed record EditReply(int Status,string? Error=null);
internal sealed class ParentWriter : ServiceLoop
{
    private readonly Files files;
    private readonly Pairings phones;
    private readonly Control controller;
    private readonly bool fixture;
    private static readonly JsonSerializerOptions compact=new(Files.Json){WriteIndented=false};
    private const string Endpoint="parent-writer.json";
    private readonly TaskCompletionSource listening=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task Ready=>listening.Task;
    public ParentWriter(Device device,Files files,ILogger<ParentWriter> log):base(log)
    {
        this.files=files;
        controller=new(device,files,TimeProvider.System,false);
        phones=new(files,TimeProvider.System);
    }
    internal ParentWriter(Device device,Files files):this(device,files,NullLogger<ParentWriter>.Instance)=>fixture=true;

    [SupportedOSPlatform("windows")]
    private static NamedPipeServerStream Local(string name,bool fixture)
    {
        var rules=new PipeSecurity();
        rules.SetAccessRuleProtection(true,false);
        rules.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
            PipeAccessRights.FullControl,AccessControlType.Deny));
        rules.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),
            PipeAccessRights.FullControl,AccessControlType.Allow));
        using var self=WindowsIdentity.GetCurrent();
        IdentityReference web=fixture?self.User!:new NTAccount(@"NT SERVICE\FamilyPC").Translate(typeof(SecurityIdentifier));
        rules.AddAccessRule(new PipeAccessRule(web,fixture?PipeAccessRights.FullControl:PipeAccessRights.ReadWrite,AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous|PipeOptions.FirstPipeInstance,4096,4096,rules);
    }

    private static async Task Write<T>(Stream pipe,T item,CancellationToken stop)
    {
        var body=JsonSerializer.SerializeToUtf8Bytes(item,compact);
        var length=new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length,body.Length);
        await pipe.WriteAsync(length,stop);
        await pipe.WriteAsync(body,stop);
    }

    private static async Task<T> Read<T>(Stream pipe,int maximum,CancellationToken stop)
    {
        var length=new byte[4];
        await pipe.ReadExactlyAsync(length,stop);
        int size=BinaryPrimitives.ReadInt32LittleEndian(length);
        if(size<1 || size>maximum)throw new InvalidDataException("Check the size of your settings.");
        var body=new byte[size];
        await pipe.ReadExactlyAsync(body,stop);
        return JsonSerializer.Deserialize<T>(body,compact)??throw new InvalidDataException("Missing change.");
    }

    internal EditReply Apply(ParentEdit input)
    {
        var phone=phones.Active().FirstOrDefault(p=>p.Id==input.Phone);
        if(phone==null || phones.Name(phone) is not {} actor)return new(403);
        try
        {
            if(input is {Change:{} change,Message:null})controller.Apply(input.Child,change,actor);
            else if(input is {Message:{} body,Change:null})controller.Message(input.Child,body,actor);
            else return new(400,"Choose one change.");
            return new(200);
        }
        catch(StalePolicyException){return new(409);}
        catch(InvalidDataException e){return new(400,e.Message);}
        catch(Exception e) when(e is ArgumentException or FormatException or OverflowException or JsonException)
        {return new(400,"Check your entry.");}
        catch(Exception e) when(e is IOException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
        {return new(503,"The PC is busy. Refresh before trying again.");}
    }

    protected override async Task RunLoop(CancellationToken stopping)
    {
        var id=Guid.NewGuid();
        string name="FamilyPC-Parents-"+id.ToString("N");
        using var server=OperatingSystem.IsWindows()?Local(name,fixture):
            fixture?new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly):throw new PlatformNotSupportedException();
        Files.Write(files.PathOf(Endpoint),id);
        listening.TrySetResult();
        while(!stopping.IsCancellationRequested)
        {
            await server.WaitForConnectionAsync(stopping);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stopping);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                var edit=await Read<ParentEdit>(server,1024*1024,timeout.Token);
                await Write(server,Apply(edit),timeout.Token);
                // Let the client finish reading before disconnecting a Windows pipe.
                await server.ReadExactlyAsync(new byte[1],timeout.Token);
            }
            catch(Exception e) when(e is IOException or InvalidDataException or JsonException or OperationCanceledException){}
            finally
            {
                try{server.Disconnect();}catch(IOException){}
            }
        }
    }

    internal static async Task<EditReply> Send(Files files,ParentEdit edit,CancellationToken stop)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            var id=Files.Read<Guid>(files.PathOf(Endpoint));
            using var pipe=new NamedPipeClientStream(".","FamilyPC-Parents-"+id.ToString("N"),
                PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(2500,timeout.Token);
            await Write(pipe,edit,timeout.Token);
            var answer=await Read<EditReply>(pipe,4096,timeout.Token);
            await pipe.WriteAsync(new byte[]{1},timeout.Token);
            return answer;
        }
        catch(Exception e) when(e is IOException or JsonException or InvalidDataException or TimeoutException
            or UnauthorizedAccessException or OperationCanceledException)
        {return new(503,"Cannot confirm the change. Check the PC worker and refresh.");}
    }
}
