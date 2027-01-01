using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A sheet's table rules on a plain page: the table's own width and margins, its cells' shares and the colour
/// they inherit, as a browser lays them out.</summary>
public class HtmlToPdfSheetTableBoxTests
{
    private static Document Load(string sheet, string body, bool pageRule = false)
    {
        var html = "<!DOCTYPE html><html><head><style>body { font-family: Arial, sans-serif; margin: 28px; font-size: 13px; } "
            + sheet + "</style></head><body>" + body + "</body></html>";
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions { IsPriorityCssPageRule = pageRule });
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static TextFragment Fragment(Document doc, string text)
    {
        var absorber = new TextFragmentAbsorber(text);
        doc.Pages.Accept(absorber);
        return absorber.TextFragments!.Cast<TextFragment>().First();
    }

    [Fact]
    public void TheSheetsTableRuleWidthIsTheTablesWidth()
    {
        // `table { width: 640px }` was read off an attribute, the inline style or a class rule only: the figures
        // table under a chart hugged its columns
        const string grid = "<table cellpadding=\"4\" cellspacing=\"0\"><tr><td>Alpha</td><td>Omega</td></tr></table>";
        using var wide = Load("table { width: 400px; }", grid);
        using var natural = Load("", grid);
        var wideGap = Fragment(wide, "Omega").Position!.XIndent - Fragment(wide, "Alpha").Position!.XIndent;
        var naturalGap = Fragment(natural, "Omega").Position!.XIndent - Fragment(natural, "Alpha").Position!.XIndent;
        Assert.True(wideGap > naturalGap + 100, $"declared {wideGap:0.##}, natural {naturalGap:0.##}");
    }

    [Fact]
    public void AGridWhoseEveryColumnStatesAClassShareTakesTheShares()
    {
        // a dashboard's four `td.tile { width: 25% }` tiles were sized by their content in a table with room to spare
        // (here the page a chart under the tiles widens)
        // (the page converted the way the scripts plugin converts it: its own page rule first)
        static string Tile(string figure, string label)
            => "<td class=\"tile\"><span class=\"figure\">" + figure + "</span><br><span class=\"label\">" + label + "</span></td>";
        using var doc = Load("td.tile { width: 25%; } span.figure { font-size: 24px; font-weight: bold; } span.label { font-size: 11px; }",
            "<table width=\"100%\" cellpadding=\"12\" cellspacing=\"8\"><tr>" + Tile("885", "tickets opened")
            + Tile("851", "tickets solved") + Tile("58 min", "median first reply") + Tile("89%", "satisfied customers") + "</tr></table>"
            + "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"640\" height=\"20\"><rect width=\"640\" height=\"20\" fill=\"#eee\"/></svg>",
            pageRule: true);
        var a = Fragment(doc, "885").Position!.XIndent;
        var b = Fragment(doc, "851").Position!.XIndent;
        var c = Fragment(doc, "58 min").Position!.XIndent;
        var d = Fragment(doc, "89%").Position!.XIndent;
        Assert.InRange(b - a, d - c - 1, d - c + 1);
        Assert.InRange(c - b, d - c - 1, d - c + 1);
    }

    [Fact]
    public void ATablesSheetMarginBelowItStandsOverTheNextTable()
    {
        // `table.head { margin-bottom: 20px }` was dropped: the invoice's item grid stood flush under its head
        const string tables = "<table class=\"head\" cellpadding=\"0\" cellspacing=\"0\"><tr><td>Head</td></tr></table>"
            + "<table cellpadding=\"0\" cellspacing=\"0\"><tr><td>Lines</td></tr></table>";
        using var spaced = Load("table.head { margin-bottom: 20px; }", tables);
        using var flush = Load("", tables);
        var spacedGap = Fragment(spaced, "Head").Position!.YIndent - Fragment(spaced, "Lines").Position!.YIndent;
        var flushGap = Fragment(flush, "Head").Position!.YIndent - Fragment(flush, "Lines").Position!.YIndent;
        Assert.InRange(spacedGap - flushGap, 15 - 0.5, 15 + 0.5);
    }

    [Fact]
    public void AGridTheElementRulesCollapseSpendsItsTableMarginOnce()
    {
        // `table { margin-bottom }` over `td { border: 1px solid; border-collapse }` was charged twice: once as the
        // grid closed, once more by the flow, and stacked grids stood twice their gap apart
        const string sheet = "table, td { border: 1px solid black; border-collapse: collapse; }";
        const string tables = "<table><tr><td>First</td></tr></table><table><tr><td>Second</td></tr></table>";
        using var spaced = Load(sheet + " table { margin-bottom: 20px; }", tables);
        using var flush = Load(sheet, tables);
        var spacedGap = Fragment(spaced, "First").Position!.YIndent - Fragment(spaced, "Second").Position!.YIndent;
        var flushGap = Fragment(flush, "First").Position!.YIndent - Fragment(flush, "Second").Position!.YIndent;
        Assert.InRange(spacedGap - flushGap, 15 - 0.5, 15 + 0.5);
    }

    [Fact]
    public void ACellInksInTheColourItInheritsFromTheBody()
    {
        // the cells drew black whatever colour the body set
        using var doc = Load("body { color: #555555; }",
            "<table cellpadding=\"4\" cellspacing=\"0\"><tr><td>Grey cell</td></tr></table>");
        Assert.Contains(doc.Pages.Cast<Page>().SelectMany(p => p.Contents.Cast<Operator>()), o => o.ToString()!.Trim() is var op
            && op.EndsWith(" rg", System.StringComparison.Ordinal) && op.StartsWith("0.333 0.333 0.333", System.StringComparison.Ordinal));
    }
}
