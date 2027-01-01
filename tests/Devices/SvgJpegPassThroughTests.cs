using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>
/// A photograph drawn to SVG goes into the page as the JPEG it is. Written out as PNG it was
/// several times its size - a page of one photo, saved as SVG, came out at seven times the PDF. A
/// JPEG a viewer would not show as the page does - CMYK, under a mask, with a /Decode array - is
/// still written as the PNG of the page's colours.
/// </summary>
public class SvgJpegPassThroughTests
{
    private const int Side = 64;

    private static byte[] Jpeg() => Aspose.Pdf.IO.JpegEncoderImpl.Encode(
        (x, y) => ((byte)(x * 4), (byte)(y * 4), (byte)128), Side, Side, 90);

    private static byte[] Pdf(byte[] jpeg, string imageExtras, string space = "/DeviceRGB")
    {
        var content = Encoding.ASCII.GetBytes("q 100 0 0 100 10 10 cm /Im0 Do Q\n");
        var mask = new byte[Side * Side];
        for (var i = 0; i < mask.Length; i++) mask[i] = 200;
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R /Resources << /XObject << /Im0 5 0 R >> >> >>"),
            Join("<< /Length " + content.Length + " >>\nstream\n", content, "\nendstream"),
            Join($"<< /Type /XObject /Subtype /Image /Width {Side} /Height {Side} /ColorSpace {space} /BitsPerComponent 8 /Filter /DCTDecode {imageExtras}/Length {jpeg.Length} >>\nstream\n", jpeg, "\nendstream"),
            Join($"<< /Type /XObject /Subtype /Image /Width {Side} /Height {Side} /ColorSpace /DeviceGray /BitsPerComponent 8 /Length {mask.Length} >>\nstream\n", mask, "\nendstream"),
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

    private static string Svg(byte[] pdf)
    {
        using var doc = new Document(new MemoryStream(pdf));
        return new SvgDevice().Process(doc.Pages[1]);
    }

    [Fact]
    public void APhotographGoesInAsItsOwnJpeg()
    {
        var jpeg = Jpeg();
        var svg = Svg(Pdf(jpeg, ""));

        var data = Regex.Match(svg, "xlink:href=\"data:image/jpeg;base64,([^\"]+)\"");
        Assert.True(data.Success, "the photo is embedded as JPEG");
        Assert.Equal(jpeg, Convert.FromBase64String(data.Groups[1].Value));
        Assert.DoesNotContain("data:image/png", svg);
    }

    [Theory]
    [InlineData("/SMask 6 0 R ", "/DeviceRGB")]
    [InlineData("/Decode [1 0 1 0 1 0] ", "/DeviceRGB")]
    public void AJpegAViewerWouldShowOtherwiseGoesInAsPng(string extras, string space)
    {
        var svg = Svg(Pdf(Jpeg(), extras, space));

        Assert.Contains("data:image/png;base64,", svg);
        Assert.DoesNotContain("data:image/jpeg", svg);
    }

    [Fact]
    public void AJpegHandedToASavingStrategyStaysThePngItIsPromised()
    {
        using var doc = new Document(new MemoryStream(Pdf(Jpeg(), "")));
        var types = new List<SvgSaveOptions.SvgExternalImageType>();
        var options = new SvgSaveOptions();
        options.CustomStrategyOfEmbeddedImagesSaving = info => { types.Add(info.ImageType); return "picture.png"; };
        var path = Path.Combine(Path.GetTempPath(), "jpeg-strategy-" + Guid.NewGuid().ToString("N") + ".svg");
        try
        {
            doc.Save(path, options);
            Assert.Equal(new[] { SvgSaveOptions.SvgExternalImageType.Png }, types);
            Assert.Contains("xlink:href=\"picture.png\"", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
