using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>The column heads of a table set upright, glyph by glyph, on a page read across: each head is one line of
/// text, its letters together and its words in order, beside the heads of the other columns.</summary>
public sealed class TurnedHeaderRowTests
{
    [Fact]
    public void EachTurnedHeadKeepsItsLettersAndItsWordsTogether()
    {
        var content = new StringBuilder("BT /F1 8 Tf 1 0 0 1 40 600 Tm (Hours of every plant by month) Tj ET BT /F1 8 Tf 0 g\n");
        AppendTurned(content, "Month", 50);
        AppendTurned(content, "KA West", 98);
        AppendTurned(content, "KA North", 132);
        AppendTurned(content, "Invest", 170);
        content.Append("ET BT /F1 8 Tf 1 0 0 1 40 420 Tm (Jan 1 2 3) Tj ET BT /F1 8 Tf 1 0 0 1 40 610 Tm (Year) Tj ET\n");
        using var document = new Document(new MemoryStream(RawPage.Build(content.ToString(), "<< /Font << /F1 5 0 R >> >>",
            new RawPage.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"))));
        var absorber = new TextAbsorber();
        document.Pages[1].Accept(absorber);
        var row = absorber.Text.Split('\n').Single(l => l.Contains("Month"));
        Assert.Equal(new[] { "Month", "KA West", "KA North", "Invest" },
            System.Text.RegularExpressions.Regex.Split(row.Trim(), " {2,}"));
    }

    /// <summary>Two labels up the margin of a form, the lower drawn after the upper: two lines, each at its own height.</summary>
    [Fact]
    public void ALabelFurtherDownTheMarginIsALineOfItsOwn()
    {
        using var document = new Document(new MemoryStream(RawPage.Build(
            "BT /F1 8 Tf 1 0 0 1 60 700 Tm (Is the site level) Tj ET BT /F1 8 Tf 1 0 0 1 60 640 Tm (One) Tj ET\n"
            + "BT /F1 8 Tf 1 0 0 1 60 600 Tm (Two) Tj ET BT /F1 8 Tf 1 0 0 1 60 500 Tm (Is the plot flat) Tj ET\n"
            + "BT /F1 8 Tf 0 1 -1 0 30 700 Tm (NEIGHBORHOOD) Tj 0 1 -1 0 30 500 Tm (SITE) Tj ET\n", "<< /Font << /F1 5 0 R >> >>",
            new RawPage.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"))));
        var absorber = new TextAbsorber();
        document.Pages[1].Accept(absorber);
        var lines = absorber.Text.Split('\n');
        Assert.Equal("NEIGHBORHOOD", lines.Single(l => l.Contains("NEIGHBORHOOD")).Trim());
        Assert.Equal("SITE", lines.Single(l => l.Contains("SITE")).Trim());
    }

    private static void AppendTurned(StringBuilder content, string head, double x)
    {
        for (var i = 0; i < head.Length; i++)
            content.Append(System.FormattableString.Invariant($"0 1 -1 0 {x} {440 + 4.8 * i:0.0} Tm ({head[i]}) Tj\n"));
    }
}
