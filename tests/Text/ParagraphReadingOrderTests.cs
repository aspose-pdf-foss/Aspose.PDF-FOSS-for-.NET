using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

public class ParagraphReadingOrderTests
{
    private const double LinePitch = 14;

    /// <summary>A page with a block of <paramref name="lines"/> lines at each (x, top) given, each line its
    /// block's name and line number ("A1", "A2", ...).</summary>
    private static Document Page(params (string name, double x, double top, int lines)[] blocks)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        var builder = new TextBuilder(page);
        foreach (var (name, x, top, lines) in blocks)
            for (var i = 0; i < lines; i++)
            {
                var fragment = new TextFragment($"{name}{i + 1} lorem ipsum") { Position = new Position(x, top - i * LinePitch) };
                fragment.TextState.FontSize = 10;
                builder.AppendText(fragment);
            }
        var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    /// <summary>The first line name of each block in the order the absorber reports the sections' paragraphs.</summary>
    private static List<string> BlockOrder(Document doc)
    {
        var absorber = new ParagraphAbsorber();
        absorber.Visit(doc);
        var order = new List<string>();
        foreach (var section in absorber.PageMarkups[0].Sections)
            foreach (var paragraph in section.Paragraphs)
                foreach (var word in paragraph.Text.Split(' ', '\r', '\n').Where(w => w.Length > 1 && char.IsUpper(w[0]) && char.IsDigit(w[1])))
                    if (!order.Contains(word.Substring(0, 1))) order.Add(word.Substring(0, 1));
        return order;
    }

    [Fact]
    public void TwoColumnsThatStartOnOneLineAreReadLeftFirst_WhenTheLeftOneIsTheLonger()
    {
        using var doc = Page(("H", 72, 760, 1), ("L", 72, 700, 12), ("R", 320, 700, 4));
        Assert.Equal(new[] { "H", "L", "R" }, BlockOrder(doc));
    }

    [Fact]
    public void ThreeColumnsAreReadColumnByColumn_UnderAHeadingAcrossThem()
    {
        using var doc = Page(
            ("H", 72, 760, 1),
            ("A", 72, 700, 5), ("B", 72, 600, 6),
            ("C", 240, 700, 3), ("D", 240, 620, 8),
            ("E", 410, 700, 2), ("F", 410, 640, 3));
        var order = BlockOrder(doc);
        Assert.Equal("H", order[0]);
        Assert.True(order.IndexOf("A") < order.IndexOf("B") && order.IndexOf("B") < order.IndexOf("C"), string.Join(",", order));
        Assert.True(order.IndexOf("D") < order.IndexOf("E") && order.IndexOf("E") < order.IndexOf("F"), string.Join(",", order));
    }

    [Fact]
    public void RowsOfLabelsAndValuesAreReadRowByRow()
    {
        using var doc = Page(("A", 72, 700, 1), ("B", 300, 700, 1), ("C", 72, 660, 1), ("D", 300, 660, 1));
        Assert.Equal(new[] { "A", "B", "C", "D" }, BlockOrder(doc));
    }

    [Fact]
    public void APageTurnedByItsRotateWithTextDrawnTurnedAgainstItIsReadAsItShows()
    {
        // A landscape sheet shown portrait by /Rotate 270, its text drawn reading down the sheet so it
        // stands upright on the shown page: a heading over two blocks, the second below the first.
        using var doc = TurnedPage(("H", 72, 740, 1), ("A", 72, 690, 4), ("B", 72, 600, 5));
        Assert.Equal(new[] { "H", "A", "B" }, BlockOrder(doc));
    }

    [Fact]
    public void ProseSetDoubleSpacedIsOneParagraph_NotOneSectionPerLine()
    {
        // Two paragraphs set with a 28 pt pitch at 12 pt - double spacing, a band of white under every line
        // wider than a section break: their full lines run on, each one's short last line ends it.
        const string full = "Lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor";
        var lines = new[] { full, full, full, "Ut enim ad minim.", full, full, full, "Duis aute irure." };
        var doc = new Document();
        var builder = new TextBuilder(doc.Pages.Add());
        for (var i = 0; i < lines.Length; i++)
        {
            var fragment = new TextFragment(lines[i]) { Position = new Position(72, 700 - i * 28 - (i >= 4 ? 28 : 0)) };
            fragment.TextState.FontSize = 12;
            builder.AppendText(fragment);
        }
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reread = new Document(saved);
        var absorber = new ParagraphAbsorber();
        absorber.Visit(reread);
        var paragraphs = absorber.PageMarkups[0].Sections.SelectMany(s => s.Paragraphs).ToList();
        Assert.Equal(new[] { 4, 4 }, paragraphs.Select(p => p.Lines.Count));
    }

    /// <summary>A 792 x 612 sheet with /Rotate 270 whose blocks stand upright on the shown 612 x 792 page at
    /// each shown (x, top): a shown point (x, y) is the sheet's (y, 612 - x), and the text runs down the sheet.</summary>
    private static Document TurnedPage(params (string name, double x, double top, int lines)[] blocks)
    {
        var content = new System.Text.StringBuilder("BT /F1 10 Tf\n");
        foreach (var (name, x, top, lines) in blocks)
            for (var i = 0; i < lines; i++)
                content.Append(System.FormattableString.Invariant(
                    $"0 -1 1 0 {top - i * LinePitch} {612 - x} Tm ({name}{i + 1} lorem ipsum) Tj\n"));
        content.Append("ET");
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 792 612] /Rotate 270 /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var pdf = new System.Text.StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return new Document(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(pdf.ToString())));
    }
}
