using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Reading the text of a page drawn in strips: a glyph lying across a strip's edge is shown once in each
/// strip, clipped to it - two shows of one glyph where it stands, read as one.</summary>
public class RepeatedGlyphTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Times-Roman.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman /Encoding /WinAnsiEncoding >>",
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

    private static string Show(double x, double y, string text)
        => System.FormattableString.Invariant($"BT /F1 10 Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>One glyph shown under a clip from <paramref name="left"/> to <paramref name="right"/>.</summary>
    private static string Clipped(double left, double right, double x, double y, string glyph)
        => System.FormattableString.Invariant($"q {left} {y - 3} {right - left} 12 re W n ") + Show(x, y, glyph) + "Q\n";

    /// <summary>A strip of the page from <paramref name="left"/> to <paramref name="right"/>: its content clipped to it.</summary>
    private static string Strip(double left, double right, string content)
        => System.FormattableString.Invariant($"q {left} 0 {right - left} 792 re W n\n") + content + "Q\n";

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }


    private static string TextOf(Document doc)
        => string.Concat(doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text));

    // "Invitation" in Times 10 pt from x = 72: "Invi" ends at 88.9, the "t" after it is 2.78 wide.
    [Fact]
    public void AGlyphShownOnceInEachStripIsReadOnce()
    {
        // The strips meet at 90: the "t" at 88.9 lies across the edge, shown in each strip, a little apart.
        var page = Strip(60, 90, Show(72, 700, "Invi") + Clipped(60, 90, 88.9, 700, "t"))
                   + Strip(90, 300, Clipped(90, 120, 88.96, 700, "t") + Show(91.68, 700, "ation For Bid"));
        using var doc = Tag(Build(page));
        var text = TextOf(doc);
        Assert.Contains("Invitation For Bid", text);
        Assert.DoesNotContain("tt", text);
    }

    [Fact]
    public void AStringOpeningWithTheGlyphShownBeforeItStartsAfterIt()
    {
        var page = Strip(60, 90, Show(72, 700, "Invi") + Clipped(60, 90, 88.9, 700, "t")) + Strip(90, 300, Show(88.96, 700, "tation For Bid"));
        using var doc = Tag(Build(page));
        var text = TextOf(doc);
        Assert.Contains("Invitation For Bid", text);
        Assert.DoesNotContain("tt", text);
    }

    [Fact]
    public void AGlyphShownAgainAtTheEndOfAStringIsReadOnce()
    {
        // The string ends with the "t" (at 91.68); the next strip shows it again, clipped.
        var page = Strip(60, 90, Show(72, 700, "Invit")) + Strip(90, 300, Clipped(90, 120, 88.9, 700, "t") + Show(91.68, 700, "ation For Bid"));
        using var doc = Tag(Build(page));
        var text = TextOf(doc);
        Assert.Contains("Invitation For Bid", text);
        Assert.DoesNotContain("tt", text);
    }

    [Fact]
    public void ALetterWrittenTwiceIsReadTwice()
    {
        // "letter": the second "t" stands a glyph's width after the first.
        using var doc = Tag(Build(Show(72, 700, "le") + Show(79.22, 700, "t") + Show(82, 700, "t") + Show(84.78, 700, "er of intent")));
        Assert.Contains("letter of intent", TextOf(doc));
    }

    [Fact]
    public void ATextDrawnTwiceWholeWithNoClipThroughItStaysTwoLayers()
    {
        // A bolder second layer, each glyph shown alone a little off its twin: no strip cuts them.
        var layer = Show(72, 700, "N") + Show(79.22, 700, "o") + Show(84.22, 700, "w");
        var second = Show(72.3, 700, "N") + Show(79.52, 700, "o") + Show(84.52, 700, "w");
        using var doc = Tag(Build(layer + second));
        Assert.Equal(2, TextOf(doc).Count(c => c == 'N'));
    }
}
