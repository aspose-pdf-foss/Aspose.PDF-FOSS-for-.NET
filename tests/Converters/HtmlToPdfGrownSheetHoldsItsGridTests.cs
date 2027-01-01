using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A sheet that grows for a table too wide for the page holds the table's whole ink - its columns, their
/// paddings and rules, the border spacing between them and its frame - and ends one page margin past it: no cell's
/// text stands in the right margin, whatever the page's mode, its body's face and margin, the table's spacing,
/// its border or the number of its columns.</summary>
public class HtmlToPdfGrownSheetHoldsItsGridTests
{
    private const int Rows = 3;
    private const double Tolerance = 0.5;
    private const string Standards = "<!DOCTYPE html>";
    private const string Quirks = "";
    private const string BodyOfItsFaceAtTheEdge = "body { margin: 0; font-family: Arial; font-size: 10px }";

    /// <summary>A table of <paramref name="columns"/> columns; a # in the cell text is the column's number.</summary>
    private static string Table(string attributes, int columns, string cell) =>
        "<table" + attributes + ">" + string.Concat(Enumerable.Repeat(
            "<tr>" + string.Concat(Enumerable.Range(1, columns).Select(i => "<td>" + cell.Replace("#", i.ToString()) + "</td>")) + "</tr>", Rows)) + "</table>";

    private static (double SheetRight, double MarginRight, Rectangle[] Words) Converted(string doctype, string sheet, string table, string word)
    {
        var options = new HtmlLoadOptions();
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            doctype + "<html><head><style>" + sheet + "</style></head><body><p>Before</p>" + table + "</body></html>")), options);
        var absorber = new TextFragmentAbsorber(word);
        doc.Pages.Accept(absorber);
        return (doc.Pages[1].MediaBox.URX, options.PageInfo.Margin.Right,
            absorber.TextFragments.Cast<TextFragment>().Select(fragment => fragment.Rectangle).OfType<Rectangle>().ToArray());
    }

    [Theory]
    [InlineData(Standards, BodyOfItsFaceAtTheEdge, "", 8)]
    [InlineData(Quirks, BodyOfItsFaceAtTheEdge, "", 8)]
    [InlineData(Quirks, "body { font-family: Arial; font-size: 10px }", "", 8)]
    [InlineData(Standards, "body { margin: 0; font-family: Arial }", "", 6)]
    [InlineData(Standards, BodyOfItsFaceAtTheEdge, " border=\"1\"", 8)]
    [InlineData(Standards, BodyOfItsFaceAtTheEdge, " cellspacing=\"8\" cellpadding=\"4\"", 8)]
    [InlineData(Standards, BodyOfItsFaceAtTheEdge, "", 12)]
    public void TheSheetGrownForAGridOfUnbreakableColumns_EndsOnePageMarginPastItsLastColumn(string doctype, string sheet, string attributes, int columns)
    {
        var (sheetRight, marginRight, words) = Converted(doctype, sheet, Table(attributes, columns, "Column#unbreakable"), "unbreakable");
        Assert.True(marginRight > 0);
        Assert.Equal(Rows * columns, words.Length);
        Assert.All(words, word => Assert.True(word.URX <= sheetRight - marginRight + Tolerance,
            $"a cell ends at {word.URX}, in the right margin of a sheet {sheetRight} wide"));
        // (...and no further off than the grid's own frame, padding and spacing put it)
        Assert.True(words.Max(word => word.URX) > sheetRight - marginRight - columns, "the sheet is wider than its grid asks");
    }

    [Fact]
    public void CellsThatMayNotWrap_StandBesideEachOther_InsideTheGrownSheet()
    {
        const int Columns = 8;
        var (sheetRight, marginRight, words) = Converted(Standards, BodyOfItsFaceAtTheEdge + " td { white-space: nowrap }",
            Table("", Columns, "Several plain words in column #"), "Several");
        Assert.Equal(Rows * Columns, words.Length);
        var firstRow = words.OrderByDescending(word => word.URY).Take(Columns).OrderBy(word => word.LLX).ToArray();
        var lineWidth = firstRow[1].LLX - firstRow[0].LLX;
        // every cell's line starts a whole line after the one before it: none is drawn over its neighbour
        Assert.All(Enumerable.Range(1, Columns - 1), i => Assert.True(firstRow[i].LLX - firstRow[i - 1].LLX > lineWidth - Tolerance));
        Assert.True(firstRow[^1].LLX + lineWidth <= sheetRight - marginRight + lineWidth / Columns);
    }
}
