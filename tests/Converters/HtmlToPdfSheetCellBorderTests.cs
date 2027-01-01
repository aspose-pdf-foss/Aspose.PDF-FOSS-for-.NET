using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A grid whose cells the sheet borders fits each column to its widest cell with that cell's border: the
/// border stands inside the column, so a column fitted to the text alone broke its widest cell's line.</summary>
public class HtmlToPdfSheetCellBorderTests
{
    private const string Grid = "<table><tr><th>#</th><th>From</th><th>Label</th></tr>"
                                + "<tr><td>1</td><td>Start</td><td></td></tr><tr><td>10</td><td>Order received</td><td>yes</td></tr></table>";

    private static Document Load(string sheet)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            "<!DOCTYPE html><html><head><style>" + sheet + "</style></head><body><p>before</p>" + Grid + "</body></html>")), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static int Found(Document doc, string phrase)
    {
        var absorber = new TextFragmentAbsorber(phrase);
        doc.Pages[1].Accept(absorber);
        return absorber.TextFragments!.Cast<TextFragment>().Count();
    }

    [Theory]
    [InlineData("td { border: 1px solid #999 }")]
    [InlineData("th, td { border: 1px solid #999 }")]
    [InlineData("table { border-collapse: collapse } th, td { border: 1px solid #999 }")]
    [InlineData("table { border-collapse: collapse } th, td { border: 4px solid #999; padding: 4px 10px }")]
    [InlineData("body { font-family: Arial, sans-serif } table { border-collapse: collapse; font-size: 12px } th, td { border: 1px solid #999; padding: 4px 10px }")]
    public void AColumnOfBorderedCells_HoldsItsWidestCellOnOneLine(string sheet)
    {
        using var doc = Load(sheet);
        Assert.Equal(1, Found(doc, "Order received"));
        Assert.Equal(1, Found(doc, "10"));
        Assert.Equal(1, Found(doc, "Label"));
    }

    private const double PxPt = 0.75;
    private const double HalfRulePt = 0.375;
    private const double Tolerance = 0.6;

    /// <summary>The right edge of the grid: where its last column rule stands.</summary>
    private static double LastRuleLeftEdge(Document doc)
    {
        var page = doc.Pages[1];
        var text = new StringBuilder();
        var contents = page.Reader.Resolve(page.Dict.Get("Contents"));
        if (contents is Core.PdfStream one) text.Append(Compat.Latin1.GetString(page.Reader.DecodeStream(one)));
        else if (contents is Core.PdfArray parts)
            foreach (var part in parts)
                if (page.Reader.ResolveStream(part) is { } stream) text.Append(Compat.Latin1.GetString(page.Reader.DecodeStream(stream))).Append('\n');
        const string number = @"(-?\d+(?:\.\d+)?)";
        return System.Text.RegularExpressions.Regex.Matches(text.ToString(), number + " " + number + " m " + number + " " + number + " l S").Cast<System.Text.RegularExpressions.Match>()
            .Where(m => m.Groups[1].Value == m.Groups[3].Value)
            .Max(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)) - HalfRulePt;
    }

    [Theory]
    [InlineData("table { border-collapse: collapse } th, td { border: 1px solid #999; padding: 4px 10px } td.n { text-align: right }", 10)]
    [InlineData("th, td { border: 1px solid #999 } td.n { text-align: right; padding-right: 20px }", 20)]
    [InlineData("th, td { border: 1px solid #999 } td.n { text-align: right }", 1)]
    public void ARightAlignedCell_EndsItsLineWhereItsRightPaddingStarts(string sheet, double paddingPx)
    {
        using var source = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            "<!DOCTYPE html><html><head><style>" + sheet + "</style></head><body><p>before</p><table><tr><th>Name</th><th>Count</th></tr>"
            + "<tr><td>one</td><td class=\"n\">7</td></tr><tr><td>two</td><td class=\"n\">12345</td></tr></table></body></html>")), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        source.Save(saved);
        saved.Position = 0;
        using var doc = new Document(saved);
        var absorber = new TextFragmentAbsorber("12345");
        doc.Pages[1].Accept(absorber);
        var number = Assert.Single(absorber.TextFragments!.Cast<TextFragment>()).Rectangle!;
        Assert.InRange(LastRuleLeftEdge(doc) - number.URX, paddingPx * PxPt - Tolerance, paddingPx * PxPt + Tolerance);
    }
}
