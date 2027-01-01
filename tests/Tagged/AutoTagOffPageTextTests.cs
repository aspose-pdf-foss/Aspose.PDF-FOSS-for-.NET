using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a page whose content holds text set off the page - the facing page of a spread its producer
/// left in the content, past the page's edge: no reader sees it, and it is no text of the page's.</summary>
public class AutoTagOffPageTextTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Helvetica.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string Text(double size, double x, double y, string text)
        => System.FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    private static string Tagged(string content)
    {
        using var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return string.Join("|", doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .Where(e => e.S.Name is "P" or "H1" or "H2" or "H3")
            .Select(e => string.Concat(e.GetMarkedContent(false).Select(i => i.Text)).Trim()));
    }

    // Two paragraphs of the page, and the facing page's two set a page's width to the right of them.
    private static string Spread()
        => Text(11, 72, 700, "The harbour office opens at eight on weekdays.") + Text(11, 72, 686, "Pilots are ordered a day ahead.")
           + Text(11, 72, 650, "Tugs are available at the outer quay.")
           + Text(11, 684, 700, "The facing page lists the lights of the coast.") + Text(11, 684, 686, "Each entry names its chart.")
           + Text(11, 684, 650, "Corrections follow in the weekly notice.");

    [Fact]
    public void TextSetWhollyOffThePageIsNoTextOfThePage()
    {
        var text = Tagged(Spread());

        Assert.Contains("harbour office", text);
        Assert.Contains("Tugs are available", text);
        Assert.DoesNotContain("facing page", text);
        Assert.DoesNotContain("weekly notice", text);
    }

    [Fact]
    public void TextRunningPastThePagesEdgeStaysTextOfThePage()
    {
        // A line that starts on the page and leaves it at its right edge is seen as far as the edge: it is read.
        var text = Tagged(Spread() + Text(11, 430, 600, "A long line runs on past the right edge of this page."));

        Assert.Contains("A long line runs on", text);
        Assert.DoesNotContain("facing page", text);
    }
}
