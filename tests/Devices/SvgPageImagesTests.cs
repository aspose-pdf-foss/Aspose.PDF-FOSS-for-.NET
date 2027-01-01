using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>
/// The pictures of a page drawn to SVG. A picture drawn more than once is embedded once and
/// referenced - each drawing carried its own copy of the data, a page that lays one photo under
/// its content twice came out at double the size. Strips of one picture (a producer cuts a
/// picture in bands) become one image: two images that meet on a fraction of a device pixel
/// show a light line along the seam. A picture drawn once is written as it always was.
/// </summary>
public class SvgPageImagesTests
{
    private const int Width = 8;
    private const int StripRows = 4;

    private static byte[] Strip(byte level)
    {
        var rgb = new byte[Width * StripRows * 3];
        for (var i = 0; i < rgb.Length; i++) rgb[i] = level;
        return rgb;
    }

    // A page whose content draws the named images; Im0 and Im1 are two strips of the same width.
    private static byte[] Pdf(string content)
    {
        var body = Encoding.ASCII.GetBytes(content);
        var image = $"<< /Type /XObject /Subtype /Image /Width {Width} /Height {StripRows} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Length {Width * StripRows * 3} >>";
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R /Resources << /XObject << /Im0 5 0 R /Im1 6 0 R >> >> >>"),
            Join("<< /Length " + body.Length + " >>\nstream\n", body, "\nendstream"),
            Join(image + "\nstream\n", Strip(40), "\nendstream"),
            Join(image + "\nstream\n", Strip(200), "\nendstream"),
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

    private static string Svg(string content)
    {
        using var doc = new Document(new MemoryStream(Pdf(content)));
        return new SvgDevice().Process(doc.Pages[1]);
    }

    private static int Count(string svg, string pattern) => Regex.Matches(svg, pattern).Count;

    [Fact]
    public void APictureDrawnTwiceIsEmbeddedOnceAndReferencedTwice()
    {
        var svg = Svg("q 80 0 0 40 10 150 cm /Im0 Do Q q 160 0 0 80 20 20 cm /Im0 Do Q\n");

        Assert.Equal(1, Count(svg, "data:image/png;base64,"));
        Assert.Equal(1, Count(svg, "<image id=\"image1\" x=\"0\" y=\"0\" width=\"1\" height=\"1\""));
        Assert.Equal(2, Count(svg, "<use xlink:href=\"#image1\""));
        Assert.Contains("transform=\"matrix(80 0 0 40 10 10)\"", svg);
        Assert.Contains("transform=\"matrix(160 0 0 80 20 100)\"", svg);
    }

    [Fact]
    public void ThePageWithASharedPictureIsReadBackWithBothDrawings()
    {
        var svg = Svg("q 80 0 0 40 10 150 cm /Im0 Do Q q 160 0 0 80 20 20 cm /Im0 Do Q\n");
        var path = Path.Combine(Path.GetTempPath(), "svg-shared-" + Guid.NewGuid().ToString("N") + ".svg");
        File.WriteAllText(path, svg);
        try
        {
            using var back = new Document(path, new SvgLoadOptions());
            var placements = new ImagePlacementAbsorber();
            back.Pages[1].Accept(placements);
            Assert.Equal(2, placements.ImagePlacements.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TwoStripsThatMeetBecomeOneImage()
    {
        // The upper strip sits on y 100..140, the lower one right under it on 60..100.
        var svg = Svg("q 80 0 0 40 10 100 cm /Im0 Do Q q 80 0 0 40 10 60 cm /Im1 Do Q\n");

        Assert.Equal(1, Count(svg, "<image "));
        Assert.Equal(0, Count(svg, "<use "));
        var image = Regex.Match(svg, "<image x=\"10\" y=\"60\" width=\"80\" height=\"80\"[^>]*xlink:href=\"data:image/png;base64,([^\"]+)\"");
        Assert.True(image.Success, svg);
        var (pixels, width, height, _) = Aspose.Pdf.Facades.PdfFileMend.DecodePng(Convert.FromBase64String(image.Groups[1].Value));
        Assert.Equal(Width, width);
        Assert.Equal(StripRows * 2, height);
        Assert.Equal(40, pixels[0]);                                  // the upper strip's rows first
        Assert.Equal(200, pixels[(StripRows * Width) * 3]);           // then the lower strip's
    }

    [Fact]
    public void StripsSomethingIsDrawnBetweenStayTwoImages()
    {
        var svg = Svg("q 80 0 0 40 10 100 cm /Im0 Do Q 0 0 5 5 re f q 80 0 0 40 10 60 cm /Im1 Do Q\n");

        Assert.Equal(2, Count(svg, "<image "));
    }

    [Fact]
    public void APictureDrawnOnceIsWrittenInPlace()
    {
        var svg = Svg("q 80 0 0 40 10 150 cm /Im0 Do Q q 80 0 0 40 100 20 cm /Im1 Do Q\n");

        Assert.Equal(2, Count(svg, "<image x=\"[0-9.]+\" y=\"[0-9.]+\" width=\"80\" height=\"40\" preserveAspectRatio=\"none\" xlink:href=\"data:image/png;base64,"));
        Assert.Equal(0, Count(svg, "<use "));
        Assert.Equal(0, Count(svg, "<image id="));
    }
}
