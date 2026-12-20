using System.Buffers.Binary;

namespace FamilyPC;

// The only input from the viewer is a quality level. A zero-length reply
// means that the local user has not granted access. Closing ends permission.
public static class Sharing
{
    public const int InviteSeconds = 45;
    public const int MaximumSeconds = 600;
    public const int SilenceSeconds = 7;
    public const int MaxBytes = 1_048_576;
    public static string Pipe(string sid) => "FamilyPC-Share-" + sid;
    public static async Task WriteAsync(Stream stream, ReadOnlyMemory<byte> jpeg, CancellationToken token)
    {
        Guard.That(jpeg.Length <= MaxBytes,"Frame too large.");
        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, jpeg.Length);
        await stream.WriteAsync(length, token);
        if (!jpeg.IsEmpty) await stream.WriteAsync(jpeg, token);
    }
    public static async Task<byte[]> ReadAsync(Stream stream,CancellationToken token)
    {
        byte[] prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix,token);
        int length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length == 0) return [];
        Guard.That(length is >= 4 and <= MaxBytes,"Unexpected frame size.");
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes,token);
        Guard.That(bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[^2] == 0xff && bytes[^1] == 0xd9,
            "Unexpected frame format.");
        return bytes;
    }
}
