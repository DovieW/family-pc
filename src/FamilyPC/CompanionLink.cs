using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace FamilyPC;

public record AppState(int Remaining, HashSet<string> Restricted)
{
    public static AppState Calculate(Rule rule, Decision decision, Dictionary<string,int> seconds, bool enforce)
    {
        var blocked = new HashSet<string>();
        if (enforce && rule.Apps != null)
        {
            foreach (var (app, minutes) in rule.Apps)
                if (seconds.GetValueOrDefault(app) >= minutes * 60) blocked.Add(app);
        }
        return new(decision.Remaining, blocked);
    }
}

[SupportedOSPlatform("windows")]
public sealed class CompanionLink(Device device, ILogger<CompanionLink> log) : BackgroundService
{
    private readonly ConcurrentDictionary<string,(DateTimeOffset At, string? App)> reports = new();
    private readonly ConcurrentDictionary<string, AppState> rules = new();

    public (bool Online, string? App) Recent(string id, DateTimeOffset time) =>
        reports.TryGetValue(id, out var result) && (time - result.At).TotalSeconds is >= -1 and <= 8
        ? (true, result.App) : (false, null);

    public void Set(string id, AppState state) => rules[id] = state;

    protected override Task ExecuteAsync(CancellationToken token) =>
        Task.WhenAll(device.Children.Select(c => Listen(c, token)));

    private async Task Listen(Child child, CancellationToken token)
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(child.Sid),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = NamedPipeServerStreamAcl.Create("FamilyPC-" + child.Sid, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 512, 512, security);
                await server.WaitForConnectionAsync(token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var buffer = new byte[256];
                int count = 0;
                while (count < buffer.Length)
                {
                    int n = await server.ReadAsync(buffer.AsMemory(count), timeout.Token);
                    if (n == 0) break;
                    count += n;
                    if (buffer[count-1] == 10) break;
                }
                string? app = null;
                if (count > 1 && count < buffer.Length && buffer[count-1] == 10)
                {
                    try { app = Guard.App(Encoding.UTF8.GetString(buffer, 0, count-1)); }
                    catch (InvalidDataException) { } // Keep unknown executables unattributed.
                }
                reports[child.Id] = (DateTimeOffset.UtcNow, app);
                rules.TryGetValue(child.Id, out var state);
                var action = app != null && state?.Restricted.Contains(app) == true ? "limit" : "ok";
                var message = action + "|" + Math.Ceiling((state?.Remaining ?? 0) / 60.0) + "\n";
                await server.WriteAsync(Encoding.ASCII.GetBytes(message), timeout.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log.LogWarning("Companion connection unavailable");
                await Task.Delay(1000,token);
            }
        }
    }
}
