using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FamilyPC;

// Chrome owns the lifetime of the native port. Popup requests are one-shot.
// Reports reuse the same process. The worker authenticates each local exchange.
public static class ChromeHost
{
    public const string Name = "app.family_pc.requests";
    public const int MaxReply = 256 * 1024;
    public static string ManifestPath(string sid) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FamilyPC", "chrome", sid + ".json");

    public static bool Matches(string[] args, JsonElement manifest, string executable)
    {
        if (args.Length is < 1 or > 2 || !Regex.IsMatch(args[0], @"\Achrome-extension://[a-p]{32}/\z"))
            return false;
        if (args.Length == 2 && !Regex.IsMatch(args[1], @"\A--parent-window=-?[0-9]{1,20}\z")) return false;
        var origins = manifest.GetProperty("allowed_origins");
        return manifest.GetProperty("name").GetString() == Name &&
            manifest.GetProperty("type").GetString() == "stdio" &&
            string.Equals(manifest.GetProperty("path").GetString(), executable, StringComparison.OrdinalIgnoreCase) &&
            origins.GetArrayLength() == 1 && origins[0].GetString() == args[0];
    }

    public static async Task<byte[]> Read(Stream input, CancellationToken token)
    {
        var header = new byte[4];
        await input.ReadExactlyAsync(header, token);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 1 or > ChromeRequests.MaxInput) throw new InvalidDataException();
        var bytes = new byte[length];
        await input.ReadExactlyAsync(bytes, token);
        var command = ChromeRequests.Parse(bytes);
        return JsonSerializer.SerializeToUtf8Bytes(command, ChromeRequests.Json);
    }

    public static async Task Write(Stream output, byte[] body, CancellationToken token)
    {
        if (body.Length is < 1 or > MaxReply) throw new InvalidDataException();
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await output.WriteAsync(header, token);
        await output.WriteAsync(body, token);
        await output.FlushAsync(token);
    }

    public static async Task<byte[]> Exchange(Stream pipe, byte[] command, CancellationToken token)
    {
        byte[] packet = [ChromeRequests.Prefix, ..command, (byte)'\n'];
        await pipe.WriteAsync(packet, token);
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            int read = await pipe.ReadAsync(chunk, token);
            if (read == 0 || buffer.Length + read > MaxReply + 1) throw new InvalidDataException();
            buffer.Write(chunk, 0, read);
            if (chunk[read-1] != '\n') continue;
            var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length - 1);
            var reply = JsonSerializer.Deserialize<ChromeStatus>(bytes, ChromeRequests.Json)
                ?? throw new InvalidDataException();
            return JsonSerializer.SerializeToUtf8Bytes(reply, ChromeRequests.Json);
        }
    }

    [SupportedOSPlatform("windows")]
    private static async Task<int> Run(string[] args, CancellationToken token)
    {
        using var identity = WindowsIdentity.GetCurrent();
        string? sid = identity.User?.Value;
        if (sid == null || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) ||
            !File.ReadLines(Path.Combine(AppContext.BaseDirectory, "accounts.txt")).Contains(sid)) return 1;
        var manifest = Files.Read<JsonElement>(ManifestPath(sid));
        if (Environment.ProcessPath is not { } path || !Matches(args, manifest, path)) return 1;

        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        while(true)
        {
            using var idle=CancellationTokenSource.CreateLinkedTokenSource(token);
            idle.CancelAfter(TimeSpan.FromMinutes(2));
            byte[] command;
            try { command=await Read(input,idle.Token); }
            catch (EndOfStreamException) { return 0; }
            if(!Matches(args, Files.Read<JsonElement>(ManifestPath(sid)),path))return 1;
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            await using var client = new NamedPipeClientStream(".", "FamilyPC-" + sid,
                PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await client.ConnectAsync(2000,deadline.Token);
            var answer=await Exchange(client,command,deadline.Token);
            await Write(output,answer,deadline.Token);
            if(ChromeRequests.Parse(command).Signal==null)return 0;
        }
    }

    public static async Task<int> MainAsync(string[] args)
    {
        if (!OperatingSystem.IsWindows()) return 1;
        try { return await Run(args,CancellationToken.None); }
        catch (Exception) { return 1; }
    }
}
