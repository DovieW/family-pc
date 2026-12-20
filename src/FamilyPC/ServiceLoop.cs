using Microsoft.Extensions.Hosting.WindowsServices;

namespace FamilyPC;

// These loops must run until Windows or the host requests an orderly shutdown.
// An unhandled BackgroundService exception normally stops the host cleanly,
// which would suppress the Windows Service Control Manager's recovery actions.
public abstract class ServiceLoop(ILogger? log=null) : BackgroundService
{
    protected abstract Task RunLoop(CancellationToken stopping);

    protected sealed override async Task ExecuteAsync(CancellationToken stopping)
    {
        try
        {
            await RunLoop(stopping);
            if (!stopping.IsCancellationRequested)
                throw new InvalidOperationException("The service loop ended unexpectedly.");
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        catch (Exception error) when (!stopping.IsCancellationRequested)
        {
            OnFailure(error);
            throw;
        }
    }

    protected virtual void OnFailure(Exception error)
    {
        if (!OperatingSystem.IsWindows() || !WindowsServiceHelpers.IsWindowsService()) return;
        try { log?.LogCritical("Family PC service loop stopped ({Type}). Requesting Windows recovery.",error.GetType().Name); }
        finally { Environment.Exit(1); }
    }
}
