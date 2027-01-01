using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>
/// A form drawn through a luminosity soft mask, saved as HTML. What it paints does not replace
/// the page under it - a white wash faded in by a gradient is no cover, the words under it stay
/// visible - and the mask of an inline SVG is stated in the top-down space of the group it masks:
/// stated in PDF's y, a fade at the foot of a picture lay mirrored across the page's middle.
/// </summary>
public class PdfToHtmlSoftMaskTests
{
    private const string Words = "BT /F1 20 Tf 100 150 Td (Under the wash) Tj ET\n";
    private const string WhiteBox = "1 g 50 120 400 60 re f\n";

    private static byte[] Pdf(string pageContent)
    {
        var content = Encoding.ASCII.GetBytes(pageContent);
        var wash = Encoding.ASCII.GetBytes(WhiteBox);
        var mask = Encoding.ASCII.GetBytes("0.5 g 0 100 600 100 re f\n");
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> /ExtGState << /GS1 6 0 R >> /XObject << /Fm1 8 0 R >> >> >>"),
            Join("<< /Length " + content.Length + " >>\nstream\n", content, "\nendstream"),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Encoding.ASCII.GetBytes("<< /Type /ExtGState /SMask << /Type /Mask /S /Luminosity /G 7 0 R >> >>"),
            Join("<< /Type /XObject /Subtype /Form /BBox [0 100 600 200] /Group << /S /Transparency /CS /DeviceGray >> /Length " + mask.Length + " >>\nstream\n", mask, "\nendstream"),
            Join("<< /Type /XObject /Subtype /Form /BBox [0 0 600 800] /Length " + wash.Length + " >>\nstream\n", wash, "\nendstream"),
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

    private static string Html(string pageContent)
    {
        using var doc = new Document(new MemoryStream(Pdf(pageContent)));
        var path = Path.Combine(Path.GetTempPath(), "softmask-" + Guid.NewGuid().ToString("N") + ".html");
        try
        {
            doc.Save(path, new HtmlSaveOptions { PartsEmbeddingMode = HtmlSaveOptions.PartsEmbeddingModes.EmbedAllIntoHtml });
            return File.ReadAllText(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AnOpaqueBoxDrawnOverWordsHidesThem()
    {
        var html = Html(Words + WhiteBox);

        Assert.Matches("visibility:hidden;\">Under the wash", html);
    }

    [Fact]
    public void AFormDrawnThroughASoftMaskHidesNoWords()
    {
        var html = Html(Words + "q /GS1 gs /Fm1 Do Q\n");

        Assert.Contains("Under the wash", html);
        Assert.DoesNotContain("visibility:hidden", html);
    }

    [Fact]
    public void TheMaskOfAnInlineSvgLiesWhereItsRegionIsOnThePage()
    {
        var html = Html(Words + "q /GS1 gs /Fm1 Do Q\n");

        // The mask's region is y 100..200 of an 800 pt page: 600..700 from the top, its first
        // raster row at 600 and the rows running down.
        var mask = Regex.Match(html, "<mask id=\"svgmask1\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"600\" width=\"600\" height=\"100\">" +
            "<image [^>]*transform=\"matrix\\(([0-9.]+) 0 0 ([0-9.]+) 0 600\\)\"");
        Assert.True(mask.Success, Regex.Match(html, "<mask[^>]*>[^>]*>").Value);
    }
}
