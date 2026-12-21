using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.ServiceProcess;

namespace FamilyPC;

internal sealed record LocalSupport(string Message,long? StartedUtcTicks=null);

internal static class SshCheck
{
    // Query only local listener ownership. No connections, banners or login
    // attempts. The Windows API returns network byte order for the port.
    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable([Out] byte[]? table,ref uint size,bool sorted,
        int family,int tableClass,uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceInfo
    {
        public uint Type,State,Controls,Exit,SpecificExit,Checkpoint,Wait,Pid,Flags;
    }
    [DllImport("advapi32.dll",SetLastError=true)]
    private static extern bool QueryServiceStatusEx(SafeHandle service,int level,out ServiceInfo info,
        int bytes,out int needed);

    // MIB_TCPROW_OWNER_PID and MIB_TCP6ROW_OWNER_PID have different layouts.
    internal static bool Owns(ReadOnlySpan<byte> data,bool ipv6,uint pid,int port,bool requireNonLocal=true)
    {
        int stride=ipv6?56:24;
        if(data.Length<4 || pid==0 || port is <1 or >65535)return false;
        uint count=BinaryPrimitives.ReadUInt32LittleEndian(data);
        if(count>(data.Length-4)/stride)return false;
        for(int i=0;i<count;i++)
        {
            var row=data.Slice(4+i*stride,stride);
            if(BinaryPrimitives.ReadUInt16BigEndian(row[(ipv6?20:8)..])!=port ||
                BinaryPrimitives.ReadUInt32LittleEndian(row[^4..])!=pid)continue;
            var address=new IPAddress(ipv6?row[..16]:row[4..8]);
            if(!requireNonLocal || !IPAddress.IsLoopback(address))return true;
        }
        return false;
    }

    [SupportedOSPlatform("windows")]
    internal static bool Listener(bool ipv6,uint pid,int port,bool requireNonLocal=true)
    {
        // TCP_TABLE_OWNER_PID_LISTENER. Handle a changing table between reads.
        byte[]? buffer=null;
        uint size=0;
        for(int retry=0;retry<4;retry++)
        {
            var result=GetExtendedTcpTable(buffer,ref size,false,ipv6?23:2,3,0);
            if(result==0 && buffer!=null)return Owns(buffer,ipv6,pid,port,requireNonLocal);
            if(result!=122 || size>4*1024*1024)return false;
            buffer=new byte[size];
        }
        return false;
    }

    [SupportedOSPlatform("windows")]
    internal static uint RunningServicePid(SafeHandle handle)=>
        QueryServiceStatusEx(handle,0,out var info,Marshal.SizeOf<ServiceInfo>(),out _) && info.State==4?info.Pid:0;

    [SupportedOSPlatform("windows")]
    public static LocalSupport Inspect(int port)
    {
        using var service=new ServiceController("sshd");
        using var handle=service.ServiceHandle;
        uint pid=RunningServicePid(handle);
        if(pid==0)
            return new("Check · No running Windows OpenSSH service");
        using var process=Process.GetProcessById(checked((int)pid));
        if(!process.ProcessName.Equals("sshd",StringComparison.OrdinalIgnoreCase) ||
            !(Listener(false,pid,port) || Listener(true,pid,port)))
            return new($"Check · Windows OpenSSH has no non-loopback listener on port {port}");
        long started=process.StartTime.ToUniversalTime().Ticks;
        if(RunningServicePid(handle)!=pid)return new("Check · OpenSSH service changed during inspection");
        return new($"Windows OpenSSH owns port {port} · Local check",started);
    }
}
