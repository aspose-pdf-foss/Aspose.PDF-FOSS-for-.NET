using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A table's cells are padded as the style sheet's cascade says, whatever selector reaches them and however
/// the padding is written: the text stands in from the cell's edge by the left padding, the next column starts both
/// side paddings further, and the rows stand apart by the block paddings.</summary>
public class HtmlToPdfSheetCellPaddingTests
{
    private const double PxToPt = 0.75;
    // What a cell is padded by where no rule says: the browser's one pixel.
    private const double DefaultPad = PxToPt;
    private const double Tolerance = 0.05;
    private const double EmPt = 12;

    /// <summary>Where the first cell's text starts, how far the second cell's text starts after the first one's
    /// ends, and how far the second row's text stands under the first row's.</summary>
    private readonly record struct Seat(double Left, double Gap, double Pitch);

    private static Rectangle Place(Page page, string word)
    {
        var absorber = new TextFragmentAbsorber(word);
        page.Accept(absorber);
        var place = Assert.Single(absorber.TextFragments.Cast<TextFragment>()).Rectangle;
        Assert.NotNull(place);
        return place;
    }

    private static Seat Measure(string css, string tableAttributes = "", string cellAttributes = "", string page = "<html><head><style>{0}</style></head><body>{1}</body></html>")
    {
        var table = $"<table{tableAttributes}><tr class=\"r\"><td{cellAttributes}>Alpha</td><td{cellAttributes}>Beta</td></tr>"
                    + $"<tr class=\"r\"><td{cellAttributes}>Gamma</td><td{cellAttributes}>Delta</td></tr></table>";
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(string.Format(page, css, table))), new HtmlLoadOptions());
        var alpha = Place(doc.Pages[1], "Alpha");
        return new Seat(alpha.LLX, Place(doc.Pages[1], "Beta").LLX - alpha.URX, alpha.LLY - Place(doc.Pages[1], "Gamma").LLY);
    }

    private static Document Convert(string html) => new(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());

    /// <summary>The cell padded top right bottom left, in points, against the same table left unpadded.</summary>
    private static void AssertPadded(Seat plain, Seat padded, double top, double right, double bottom, double left)
    {
        Assert.Equal(plain.Left + left - DefaultPad, padded.Left, Tolerance);
        Assert.Equal(plain.Gap + left + right - 2 * DefaultPad, padded.Gap, Tolerance);
        Assert.Equal(plain.Pitch + top + bottom - 2 * DefaultPad, padded.Pitch, Tolerance);
    }

    [Theory]
    [InlineData("td", "", "")]
    [InlineData("th, td", "", "")]
    [InlineData("table td", "", "")]
    [InlineData("tr td", "", "")]
    [InlineData("table tbody tr td", "", "")]
    [InlineData(".grid td", " class=\"grid\"", "")]
    [InlineData("table.grid td", " class=\"grid\"", "")]
    [InlineData("#prices td", " id=\"prices\"", "")]
    [InlineData("tr.r td", "", "")]
    [InlineData("td.amount", "", " class=\"amount\"")]
    [InlineData(".amount", "", " class=\"amount\"")]
    public void ARuleThatReachesTheCellPadsIt_WhateverItsSelector(string selector, string tableAttributes, string cellAttributes)
    {
        var plain = Measure("", tableAttributes, cellAttributes);
        var padded = Measure(selector + " { padding: 4px 20px 8px 12px }", tableAttributes, cellAttributes);
        AssertPadded(plain, padded, 4 * PxToPt, 20 * PxToPt, 8 * PxToPt, 12 * PxToPt);
    }

    [Theory]
    [InlineData("padding: 10px", 7.5, 7.5, 7.5, 7.5)]
    [InlineData("padding: 4px 20px", 3, 15, 3, 15)]
    [InlineData("padding: 4px 20px 8px", 3, 15, 6, 15)]
    [InlineData("padding: 3pt 6pt 9pt 12pt", 3, 6, 9, 12)]
    [InlineData("padding: .5em 1em", EmPt / 2, EmPt, EmPt / 2, EmPt)]
    [InlineData("padding-left: 20px", DefaultPad, DefaultPad, DefaultPad, 15)]
    [InlineData("padding-left: 10px; padding-right: 16px", DefaultPad, 12, DefaultPad, 7.5)]
    [InlineData("padding: 4px 20px; padding-left: 40px", 3, 15, 3, 30)]
    [InlineData("padding: 4px 20px !important", 3, 15, 3, 15)]
    public void ThePaddingIsReadInEveryFormItIsWrittenIn(string declarations, double top, double right, double bottom, double left)
    {
        AssertPadded(Measure(""), Measure(".grid td { " + declarations + " }", " class=\"grid\""), top, right, bottom, left);
    }

    [Fact]
    public void TheMoreSpecificRuleDecidesEachSide_AndTheLaterOneOfTwoAlike()
    {
        var plain = Measure("", cellAttributes: " class=\"amount\"");
        var padded = Measure("td.amount { padding-left: 30px } td { padding: 4px 20px } td { padding-right: 10px }", cellAttributes: " class=\"amount\"");
        AssertPadded(plain, padded, 3, 7.5, 3, 22.5);
    }

    [Fact]
    public void TheCellsOwnStyleOutranksTheSheet()
    {
        var plain = Measure("", cellAttributes: " style=\"color: black\"");
        var padded = Measure("td { padding: 4px 20px }", cellAttributes: " style=\"padding-left: 40px\"");
        AssertPadded(plain, padded, 3, 15, 3, 30);
    }

    [Fact]
    public void ARuleThatDoesNotReachTheCellLeavesItAlone()
    {
        var plain = Measure("");
        var other = Measure(".grid td { padding: 4px 20px } th { padding: 9px } td.amount { padding: 30px } #prices td { padding: 30px }");
        AssertPadded(plain, other, DefaultPad, DefaultPad, DefaultPad, DefaultPad);
    }

    [Theory]
    [InlineData(" border=\"1\"", "<html><head><style>{0}</style></head><body>{1}</body></html>")]
    [InlineData("", "<!DOCTYPE html><html><head><style>{0}</style></head><body>{1}</body></html>")]
    [InlineData("", "<html><head><style>body {{ font-family: Arial; font-size: 10pt }} {0}</style></head><body>{1}</body></html>")]
    public void ItHoldsInABorderedTable_UnderADoctype_AndOnAPageThatNamesItsFont(string tableAttributes, string page)
    {
        AssertPadded(Measure("", tableAttributes, page: page), Measure("td { padding: 4px 20px 8px 12px }", tableAttributes, page: page), 3, 15, 6, 9);
    }

    [Fact]
    public void ARuleScopedUnderTheBlockTheTableStandsInPadsItsCells()
    {
        const string Page = "<html><head><style>body {{ font-family: Arial; font-size: 10pt }} {0}</style></head><body><div class=\"report\" id=\"week\">{1}</div></body></html>";
        var plain = Measure("", page: Page);
        AssertPadded(plain, Measure(".report td { padding: 4px 20px 8px 12px }", page: Page), 3, 15, 6, 9);
        AssertPadded(plain, Measure("#week td { padding: 4px 20px 8px 12px }", page: Page), 3, 15, 6, 9);
    }

    [Fact]
    public void APaddedColumnIsAsWideAsItsTextAndItsPadding_SoNoWordBreaks()
    {
        foreach (var attributes in new[] { "", " border=\"1\"", " border=\"1\" style=\"border-collapse: collapse\"" })
        {
            var padded = Measure("td { padding: 4px 30px }", attributes);
            Assert.True(padded.Gap >= 2 * 30 * PxToPt - Tolerance, attributes + ": the second column starts both paddings on");
        }
    }

    /// <summary>The sheet's padding outranks the table's cellpadding attribute and is charged to the page's width
    /// once: six short cells of 15px padding fit the page, where charging it beside the table's own made the page
    /// wider.</summary>
    [Fact]
    public void ThePaddingIsChargedToThePageOnce_ATableThatFitsItsPageLeavesThePageAsItIs()
    {
        const string Row = "<table cellpadding=\"30\"><tr><td>Salary:</td><td>Bonus:</td><td>Credit:</td><td>Debit:</td><td>Total:</td><td>Notes:</td></tr></table>";
        using var plain = Convert("<html><head></head><body><p>Sheet</p></body></html>");
        using var padded = Convert("<html><head><style>th, td { padding: 15px }</style></head><body>" + Row + "</body></html>");
        Assert.Equal(plain.Pages[1].Rect.Width, padded.Pages[1].Rect.Width, Tolerance);
    }

    /// <summary>A table too wide for its page widens the sheet by the padding its cells are drawn with, whichever
    /// element round the table the rule is written under: the sheet ends as far past the last column's text as it
    /// did unpadded, and that column's right padding further - on a page of sections a rule closes with a page
    /// break as on a plain one.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("<hr style=\"page-break-after: always\"><p>Next</p>")]
    public void ATableWiderThanItsPage_WidensTheSheetByThePaddingItsCellsAreDrawnWith(string after)
    {
        const double SidePadPx = 30;
        const int Columns = 8;
        var cells = string.Concat(Enumerable.Range(1, Columns).Select(i => $"<td>Unbreakablecolumn{i}</td>"));
        Document Sheet(string rule) => Convert("<!DOCTYPE html><html><head><style>td { font-size: 12px } " + rule + "</style></head><body>"
                                               + "<div class=\"grid\"><table><tr>" + cells + "</tr></table></div>" + after + "</body></html>");
        using var plain = Sheet("");
        using var padded = Sheet(".grid td { padding: 4px " + SidePadPx + "px }");
        var plainEnd = Place(plain.Pages[1], "Unbreakablecolumn" + Columns).URX;
        var paddedEnd = Place(padded.Pages[1], "Unbreakablecolumn" + Columns).URX;
        Assert.Equal(2 * (Columns - 1) * (SidePadPx * PxToPt - DefaultPad) + SidePadPx * PxToPt - DefaultPad, paddedEnd - plainEnd, Columns * Tolerance);
        Assert.Equal(plain.Pages[1].Rect.Width - plainEnd + SidePadPx * PxToPt - DefaultPad, padded.Pages[1].Rect.Width - paddedEnd, Columns * Tolerance);
    }
}
