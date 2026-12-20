using FamilyPC;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FamilyCompanion;

// One input surface, one resized output and one encoded buffer per approved
// session. The next request waits until the viewer has decoded its last frame.
internal sealed class ReadingFrames : IDisposable
{
    private static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().Single(c => c.FormatID == ImageFormat.Jpeg.Guid);
    private readonly MemoryStream output = new(160*1024);
    private Bitmap? screen, scaled;
    private Graphics? capture, draw;

    internal ReadOnlyMemory<byte> ReadDisplay(Rectangle bounds, byte quality)
    {
        Guard.That(bounds.Width > 0 && bounds.Height > 0 && (long)bounds.Width*bounds.Height <= 16_777_216, "Display too large.");
        screen ??= new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppRgb);
        capture ??= Graphics.FromImage(screen);
        capture.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size,CopyPixelOperation.SourceCopy);
        return Encode(screen,quality);
    }

    internal ReadOnlyMemory<byte> Encode(Bitmap image,byte quality)
    {
        (int edge,long level) = quality switch { 1 => (800,55L), 2 => (1280,73L), 3 => (1920,86L), _ => throw new InvalidDataException() };
        double scale = Math.Min(1d,(double)edge/Math.Max(image.Height,image.Width));
        var size = new Size(Math.Max(1,(int)(image.Width*scale)),Math.Max(1,(int)(image.Height*scale)));
        if (scaled?.Size != size)
        {
            draw?.Dispose();
            scaled?.Dispose();
            scaled = new Bitmap(size.Width,size.Height,PixelFormat.Format24bppRgb);
            draw = Graphics.FromImage(scaled);
            draw.InterpolationMode = InterpolationMode.HighQualityBilinear;
            draw.CompositingMode = CompositingMode.SourceCopy;
        }
        draw!.DrawImage(image,new Rectangle(Point.Empty,size),0,0,image.Width,image.Height,GraphicsUnit.Pixel);
        do
        {
            output.SetLength(0);
            using var options = new EncoderParameters(1);
            options.Param[0] = new EncoderParameter(Encoder.Quality,level);
            scaled.Save(output,Jpeg,options);
            if (output.Length <= Sharing.MaxBytes) return output.GetBuffer().AsMemory(0,(int)output.Length);
            level -= 22;
        } while (level >= 20);
        throw new InvalidDataException("Image too large.");
    }

    public void Dispose()
    {
        draw?.Dispose();
        capture?.Dispose();
        scaled?.Dispose();
        screen?.Dispose();
        Array.Clear(output.GetBuffer());
        output.Dispose();
    }
}
