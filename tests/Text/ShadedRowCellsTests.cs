using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A table whose header row is drawn as shaded cells side by side, with no rules, above rows the grid rules:
/// the header row is divided where the ruled rows are.</summary>
public sealed class ShadedRowCellsTests
{
    private const string Fonts = "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";

    /// <summary>Three columns at 72, 172, 272, 372: rows ruled from 640 to 700, the column rules stopping there; a header from 700 to 720 under the table's top rule.</summary>
    private static string Table(string header)
    {
        var rules = "0 0 0 rg 72 640 300 0.5 re f 72 670 300 0.5 re f 72 700 300 0.5 re f 72 720 300 0.5 re f ";
        foreach (var x in new[] { 72, 172, 272, 372 }) rules += $"{x} 640 0.5 60 re f ";
        var text = "BT /F1 8 Tf 80 706 Td (Name) Tj 100 0 Td (Kind) Tj 100 0 Td (Price) Tj ET "
            + "BT /F1 8 Tf 80 676 Td (alpha) Tj 100 0 Td (one) Tj 100 0 Td (10) Tj ET "
            + "BT /F1 8 Tf 80 646 Td (beta) Tj 100 0 Td (two) Tj 100 0 Td (20) Tj ET";
        return "0.3 0.5 0.74 rg " + header + rules + "0 g " + text;
    }

    private static int[] CellsPerRow(string content)
    {
        using var document = new Document(new MemoryStream(RawPage.Build(content, Fonts)));
        var absorber = new TableAbsorber();
        absorber.Visit(document.Pages[1]);
        return Assert.Single(absorber.TableList).RowList.Select(r => r.CellList.Count).ToArray();
    }

    [Fact]
    public void AShadedHeaderIsDividedWhereTheRuledRowsAre()
    {
        Assert.Equal(new[] { 3, 3, 3 }, CellsPerRow(Table("72 700 100 20 re f 172 700 100 20 re f 272 700 100 20 re f ")));
    }

    [Fact]
    public void ShadedPiecesMeetingOffTheGridsLinesStayOneBand()
    {
        // (a band shaded in two pieces that meet at 222, where no column of the grid is divided)
        var rows = CellsPerRow(Table("72 700 150 20 re f 222 700 150 20 re f "));
        Assert.Equal(new[] { 3, 3 }, rows.Skip(rows.Length - 2));
        Assert.DoesNotContain(rows, n => n > 3);
    }
}
