using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Two headings on one line, each over a column of its own, the second less than a tab's gap after the first
/// and both in one element: the second is a run of its own where smaller text of the page - another element's - starts
/// right under it, since it heads that text; with nothing under it, or text of its own size, it runs on from the first.</summary>
public class HeadingsSideBySideTests
{
    // The first heading, 18 pt at 72 pt, ends at 211.5 pt; the second starts 27 pt (1.5 em) after it.
    private const double SecondAt = 238.5;
    private const string Headings = "/H1 <</MCID 0>> BDC BT /F1 18 Tf 72 600 Td (Measure the timber) Tj ET\n"
                                    + "BT /F1 18 Tf 238.5 600 Td (Cut and number it) Tj ET EMC\n";
    private const string FirstColumn = "/P <</MCID 1>> BDC BT /F1 11 Tf 72 581 Td (Lay the planks out on the) Tj ET EMC\n";

    private static string SecondColumn(int size) => $"/P <</MCID 2>> BDC BT /F1 {size} Tf 238.5 581 Td (When a plank has been cut,) Tj ET EMC\n";

    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Times-Roman: a heading element holding the
    /// sequence 0, and a paragraph for each sequence after it.</summary>
    private static List<MarkedContentItem> Texts(string content, int paragraphs)
    {
        const int firstParagraph = 8;
        var kids = string.Join(" ", Enumerable.Range(0, paragraphs + 1).Select(i => $"{firstParagraph - 1 + i} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /StructTreeRoot 6 0 R /MarkInfo << /Marked true >> >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            $"<< /Type /StructTreeRoot /K [{kids}] >>",
            "<< /Type /StructElem /S /H1 /P 6 0 R /Pg 4 0 R /K 0 >>",
        };
        for (var i = 1; i <= paragraphs; i++) objects.Add($"<< /Type /StructElem /S /P /P 6 0 R /Pg 4 0 R /K {i} >>");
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
        using var doc = new Document(new MemoryStream(ms.ToArray()));
        return doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Text).ToList();
    }

    [Fact]
    public void AHeadingOverSmallerTextOfItsOwnColumnIsARunOfItsOwn()
    {
        var items = Texts(Headings + FirstColumn + SecondColumn(11), paragraphs: 2);
        var second = Assert.Single(items, i => i.Text.Trim() == "Cut and number it");
        Assert.InRange(second.Rectangle.LLX, SecondAt - 1, SecondAt + 1);
        Assert.Single(items, i => i.Text.Trim() == "Measure the timber");
    }

    [Fact]
    public void WithNoTextUnderItTheSecondRunsOnFromTheFirst()
        => Assert.Single(Texts(Headings + FirstColumn, paragraphs: 1), i => i.Text.Trim() == "Measure the timber Cut and number it");

    [Fact]
    public void OverTextOfItsOwnSizeItRunsOnFromTheFirst()
        => Assert.Single(Texts(Headings + FirstColumn + SecondColumn(18), paragraphs: 2), i => i.Text.Trim() == "Measure the timber Cut and number it");
}
