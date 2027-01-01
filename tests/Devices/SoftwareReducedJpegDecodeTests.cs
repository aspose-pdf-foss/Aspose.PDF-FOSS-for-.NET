using System.Text;
using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>
/// A large JPEG drawn far smaller than its size on the software surface is decoded smaller - at
/// a half, a quarter or an eighth, still at least two samples per device pixel - as the native
/// surface already asks of the decoder. Decoded whole, a photograph of hundreds of megapixels
/// took gigabytes to draw at any resolution.
/// </summary>
public class SoftwareReducedJpegDecodeTests
{
    private const int ImageWidth = 4000;
    private const int ImageHeight = 2500;
    private const int PageWidth = 250;
    private const int PageHeight = 156;
    private const long WholeDecodeBytes = (long)ImageWidth * ImageHeight * 3;

    // Left half dark red, right half light blue: any decode scale keeps the two fields.
    private static readonly byte[] Jpeg = Aspose.Pdf.IO.JpegEncoderImpl.Encode(
        (x, _) => x < ImageWidth / 2 ? ((byte)150, (byte)20, (byte)20) : ((byte)120, (byte)170, (byte)240),
        ImageWidth, ImageHeight, 85);

    private static byte[] Pdf(string imageExtras)
    {
        var content = Encoding.ASCII.GetBytes($"q {PageWidth} 0 0 {PageHeight} 0 0 cm /Im0 Do Q\n");
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] /Contents 4 0 R /Resources << /XObject << /Im0 5 0 R >> >> >>"),
            Join("<< /Length " + content.Length + " >>\nstream\n", content, "\nendstream"),
            Join($"<< /Type /XObject /Subtype /Image /Width {ImageWidth} /Height {ImageHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode {imageExtras}/Length {Jpeg.Length} >>\nstream\n", Jpeg, "\nendstream"),
        };
        using var ms = new MemoryStream();
        void Write(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        Write("%PDF-1.6\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            Write($"{i + 1} 0 obj\n");
            ms.Write(objects[i], 0, objects[i].Length);
            Write("\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static byte[] Join(string head, byte[] data, string tail)
    {
        using var ms = new MemoryStream();
        var h = Encoding.ASCII.GetBytes(head);
        var t = Encoding.ASCII.GetBytes(tail);
        ms.Write(h, 0, h.Length);
        ms.Write(data, 0, data.Length);
        ms.Write(t, 0, t.Length);
        return ms.ToArray();
    }

    private static (byte[] Rgba, long Allocated) Render(byte[] pdf)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var rgba = new SoftwarePageRenderer().RenderPage(pdf, 1, 72).Data;
        return (rgba, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static (int R, int G, int B) Pixel(byte[] rgba, int x, int y)
    {
        var i = (y * PageWidth + x) * 4;
        return (rgba[i], rgba[i + 1], rgba[i + 2]);
    }

    [Fact]
    public void APlainJpegDrawnSmallIsNotDecodedWhole()
    {
        var (rgba, allocated) = Render(Pdf(""));

        Assert.True(allocated < WholeDecodeBytes / 2, $"drawing allocated {allocated:N0} bytes; the whole frame is {WholeDecodeBytes:N0}");
        var left = Pixel(rgba, PageWidth / 4, PageHeight / 2);
        var right = Pixel(rgba, PageWidth * 3 / 4, PageHeight / 2);
        Assert.True(left.R > 110 && left.G < 60 && left.B < 60, $"the left field is {left}");
        Assert.True(right.B > 200 && right.R > 90 && right.R < 150, $"the right field is {right}");
    }

    [Fact]
    public void AJpegWithADecodeArrayIsReadAtItsOwnSize()
    {
        // The array is applied sample by sample: such an image is decoded whole, as before.
        var (rgba, allocated) = Render(Pdf("/Decode [1 0 1 0 1 0] "));

        Assert.True(allocated > WholeDecodeBytes, $"drawing allocated {allocated:N0} bytes");
        var left = Pixel(rgba, PageWidth / 4, PageHeight / 2);
        Assert.True(left.R < 145 && left.G > 195 && left.B > 195, $"the inverted left field is {left}");
    }
}
