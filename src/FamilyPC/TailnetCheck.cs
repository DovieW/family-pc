using System.Diagnostics;
using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;

namespace FamilyPC;

internal static class TailnetCheck
{
    private const int Limit=256*1024;
    private record SelfStatus(bool Online=false,bool Expired=false,DateTimeOffset? KeyExpiry=null);
    private record Status(string? BackendState=null,SelfStatus? Self=null,string[]? TailscaleIPs=null,string[]? Health=null);

    internal static string Describe(ReadOnlySpan<byte> data,DateTimeOffset now)
    {
        if(data.Length>Limit)return "Check · Tailscale response too large";
        Status? state;
        try {state=JsonSerializer.Deserialize<Status>(data);}
        catch(JsonException){return "Check · Cannot read Tailscale status";}
        if(state?.Self?.Expired==true || state?.Self?.KeyExpiry<=now)return "Check · Tailscale device key expired";
        if(state?.BackendState!="Running")return "Check · Tailscale is disconnected or needs sign-in";
        if(state.Self?.Online!=true)return "Check · Tailscale node offline";
        if(state.TailscaleIPs?.Any(s=>IPAddress.TryParse(s,out var ip) && !IPAddress.IsLoopback(ip) &&
            !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any))!=true)
            return "Check · No Tailscale address assigned";
        if(state.Self.KeyExpiry<=now.AddDays(7))return "Check · Tailscale device key expires within a week";
        if(state.Health is {Length:>0})return "Check · Tailscale reported a health warning";
        return "Connected · Local node online";
    }

    [SupportedOSPlatform("windows")]
    public static async Task<string> Read(CancellationToken stop=default)
    {
        // No PATH lookup, shell, peer enumeration, login or settings changes.
        string root=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string folder=Path.Combine(root,"Tailscale");
        string cli=Path.Combine(folder,"tailscale.exe");
        if(!Path.IsPathFullyQualified(root) || !File.Exists(cli) ||
            new[]{root,folder,cli}.Any(p=>File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)))
            return "Check · Tailscale status tool unavailable";
        var start=new ProcessStartInfo(cli)
        {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,
            RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,
            ArgumentList={"status","--json","--peers=false"}
        };
        using var process=new Process {StartInfo=start};
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        if(!process.Start())return "Check · Tailscale status unavailable";
        // Closing the child also unblocks a platform pipe that does not
        // support cancelling a synchronous read.
        void StopProcess()
        {
            try {if(!process.HasExited)process.Kill();}
            catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){}
        }
        using var stopOnTimeout=timeout.Token.Register(StopProcess);
        try
        {
            process.StandardInput.Close();
            var discard=process.StandardError.BaseStream.CopyToAsync(Stream.Null,timeout.Token);
            var bytes=new byte[Limit+1];
            int length=await process.StandardOutput.BaseStream.ReadAtLeastAsync(bytes,bytes.Length,false,timeout.Token);
            if(length>Limit)return "Check · Tailscale response too large";
            await Task.WhenAll(discard,process.WaitForExitAsync(timeout.Token));
            if(process.ExitCode!=0)return "Check · Cannot query local Tailscale service";
            return Describe(bytes.AsSpan(0,length),DateTimeOffset.UtcNow);
        }
        catch(OperationCanceledException){return "Check · Tailscale status timed out";}
        finally
        {
            if(!process.HasExited){StopProcess();process.WaitForExit(1000);}
        }
    }
}
