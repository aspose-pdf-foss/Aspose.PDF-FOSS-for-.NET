using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A page read in quirks mode - no doctype - does not hand the size its body states down to its tables:
/// they are drawn at the browser's base size, and the sheet that grows to a table too wide for it grows to the
/// table as drawn, whatever the body's size.</summary>
public class HtmlToPdfQuirksTableSheetTests
{
    private const int Columns = 8;
    private const double Tolerance = 0.05;

    private static Document Convert(string bodyRule, string doctype = "")
    {
        var cells = string.Concat(Enumerable.Range(1, Columns).Select(i => $"<td>Unbreakablecolumn{i}</td>"));
        return new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            $"{doctype}<html><head><style>body {{ {bodyRule} }}</style></head><body><p>Before</p><table><tr>{cells}</tr></table></body></html>")),
            new HtmlLoadOptions());
    }

    private static Rectangle LastColumn(Document doc)
    {
        var absorber = new TextFragmentAbsorber("Unbreakablecolumn" + Columns);
        doc.Pages[1].Accept(absorber);
        var place = Assert.Single(absorber.TextFragments.Cast<TextFragment>()).Rectangle;
        Assert.NotNull(place);
        return place;
    }

    [Theory]
    [InlineData("margin: 0; font-size: 10px")]
    [InlineData("margin: 0; font-size: 20px")]
    public void TheSheetGrowsToTheTableAsDrawn_WhateverSizeTheBodyStates(string bodyRule)
    {
        using var unsized = Convert("margin: 0");
        using var doc = Convert(bodyRule);
        Assert.Equal(unsized.Pages[1].MediaBox.Width, doc.Pages[1].MediaBox.Width, Tolerance);
        var last = LastColumn(doc);
        Assert.Equal(LastColumn(unsized).URX, last.URX, Tolerance);
        Assert.True(last.URX < doc.Pages[1].MediaBox.Width);
    }

    [Fact]
    public void UnderADoctype_TheTableTakesTheBodysSize_AndTheSheetIsNarrowerForASmallerOne()
    {
        using var small = Convert("margin: 0; font-size: 10px", "<!DOCTYPE html>");
        using var large = Convert("margin: 0; font-size: 20px", "<!DOCTYPE html>");
        Assert.True(small.Pages[1].MediaBox.Width < large.Pages[1].MediaBox.Width);
        Assert.True(LastColumn(small).URX < LastColumn(large).URX);
    }
}
