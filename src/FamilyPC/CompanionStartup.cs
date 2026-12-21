using System.Diagnostics;
using System.Runtime.Versioning;

namespace FamilyPC;

[SupportedOSPlatform("windows")]
internal static class CompanionStartup
{
    // A reviewed task runs only in its child's existing interactive session.
    // It has no saved password or elevated privileges.
    public static async Task Request(Child child,CancellationToken token)
    {
        var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe"))
        {
            UseShellExecute=false, CreateNoWindow=true,
            ArgumentList={"/Run","/TN",@"\FamilyPC-Child-"+child.Sid}
        };
        using var process=Process.Start(start) ?? throw new IOException("Cannot request companion recovery.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        try {await process.WaitForExitAsync(deadline.Token);}
        catch(OperationCanceledException){if(!process.HasExited)process.Kill();throw;}
        if(process.ExitCode!=0)throw new IOException("Review the child sign-in task.");
    }
}
