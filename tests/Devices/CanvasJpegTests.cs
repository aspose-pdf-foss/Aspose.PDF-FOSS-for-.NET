using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>
/// A JPEG a drawing surface decodes itself: the renderer lists the plain JPEGs a page draws, and
/// a surface that holds one decoded draws it where the page draws the image, at the image's own
/// size; a surface that does not hold it is handed the library's own decode as a picture.
/// </summary>
public class CanvasJpegTests
{
    private const int ImageWidth = 16;
    private const int ImageHeight = 8;

    private static readonly byte[] Jpeg = Aspose.Pdf.IO.JpegEncoderImpl.Encode(
        (x, _) => x < ImageWidth / 2 ? ((byte)150, (byte)20, (byte)20) : ((byte)120, (byte)170, (byte)240),
        ImageWidth, ImageHeight, 85);

    /// <summary>A letter-size page whose content draws /Im0, the JPEG with the given extra entries,
    /// and /Fm0, a form that draws the same image once more.</summary>
    private static Document Page(string content, string imageExtras = "")
    {
        var body = Encoding.ASCII.GetBytes(content);
        var form = Encoding.ASCII.GetBytes("q 16 0 0 8 0 0 cm /Im0 Do Q");
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /XObject << /Im0 5 0 R /Fm0 6 0 R >> >> >>"),
            Join("<< /Length " + body.Length + " >>\nstream\n", body, "\nendstream"),
            Join($"<< /Type /XObject /Subtype /Image /Width {ImageWidth} /Height {ImageHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode {imageExtras}/Length {Jpeg.Length} >>\nstream\n", Jpeg, "\nendstream"),
            Join($"<< /Type /XObject /Subtype /Form /BBox [0 0 16 8] /Resources << /XObject << /Im0 5 0 R >> >> /Length {form.Length} >>\nstream\n", form, "\nendstream"),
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
        return new Document(new MemoryStream(ms.ToArray()));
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

    [Fact]
    public void APlainJpegIsListedOnce_ThoughTheFormDrawsItToo()
    {
        using var document = Page("q 32 0 0 16 100 500 cm /Im0 Do Q /Fm0 Do");

        var listed = new SoftwarePageRenderer().PlainJpegImages(document.Pages[1]);

        Assert.Single(listed);
        Assert.Equal(Jpeg, listed[0]);
    }

    [Theory]
    [InlineData("/Decode [1 0 1 0 1 0] ")]
    [InlineData("/SMask 5 0 R ")]
    public void AJpegWithADecodeArrayOrAMaskIsNotListed(string extras)
    {
        using var document = Page("q 32 0 0 16 100 500 cm /Im0 Do Q", extras);

        Assert.Empty(new SoftwarePageRenderer().PlainJpegImages(document.Pages[1]));
    }

    [Fact]
    public void ASurfaceHoldingTheJpegDrawsIt_OnTheRendersRectangle_AndIsHandedNoPicture()
    {
        using var document = Page("q 32 0 0 16 100 500 cm /Im0 Do Q");
        var renderer = new SoftwarePageRenderer();
        var surface = new CanvasRecording();
        foreach (var jpeg in renderer.PlainJpegImages(document.Pages[1])) surface.HoldDecoded(jpeg);

        renderer.RenderPage(document.Pages[1], surface, 72);

        // 32 x 16 points at (100, 500): pixels 100..132 across, 276..292 down, twice the image's size.
        Assert.Contains("setTransform 2 0 0 2 100 276\nimageSmoothing off\ndrawEncodedImage 16 8\n", surface.Calls);
        Assert.DoesNotContain("drawPixels", surface.Calls);
    }

    [Fact]
    public void ASurfaceWithoutTheJpegIsHandedTheLibrarysDecode_AtTheImagesSize()
    {
        using var document = Page("q 32 0 0 16 100 500 cm /Im0 Do Q");
        var surface = new CanvasRecording();

        new SoftwarePageRenderer().RenderPage(document.Pages[1], surface, 72);

        Assert.Contains("setTransform 2 0 0 2 100 276\nimageSmoothing off\ndrawPixels 16 8\n", surface.Calls);
        Assert.DoesNotContain("drawEncodedImage", surface.Calls);
    }
}
