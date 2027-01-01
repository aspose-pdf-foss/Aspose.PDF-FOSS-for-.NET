using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A block that states its width and its height is the box of what stands in it: an inline drawing whose
/// sides are percentages takes those shares of it, and its border is stroked round the stated box whether the box
/// holds text, a drawing only or nothing - once, the flow going on under it.</summary>
public class HtmlToPdfSizedBoxTests
{
    private const double PxPt = 0.75;
    private const double BorderPt = 0.75;
    private const double Tolerance = 0.5;
    private const double BoxWidthPx = 400;
    private const double BoxHeightPx = 260;
    private const double DefaultDrawingHeightPx = 150;
    private const double LineAndMarginPt = 40;
    private const double IconLimitPt = 150;
    private const double WideBoxPx = 860;
    private const string Size = "width: 400px; height: 260px";
    private const string Border = "border: 1px solid #999";
    private const string Shape = "<rect x=\"10\" y=\"10\" width=\"60\" height=\"30\" fill=\"#dc2626\"/>";

    private static Document Load(string sheet, string body)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            "<html><head><style>" + sheet + "</style></head><body><p>before</p>" + body + "<p>after</p></body></html>")), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static string Drawing(string width, string height) =>
        "<svg width=\"" + width + "\" height=\"" + height + "\">" + Shape + "</svg>";

    private static double TopOf(Document doc, string word)
    {
        var absorber = new TextFragmentAbsorber(word);
        doc.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments!.Cast<TextFragment>()).Rectangle!.URY;
    }

    [Theory]
    [InlineData("100%", "100%", Size, BoxWidthPx, BoxHeightPx)]
    [InlineData("50%", "50%", Size, BoxWidthPx / 2, BoxHeightPx / 2)]
    [InlineData("100%", "100%", "width: 400px", BoxWidthPx, DefaultDrawingHeightPx)]
    [InlineData("120", "100%", Size, 120, BoxHeightPx)]
    public void ADrawingsPercentageSides_AreSharesOfTheBoxItsElementStates_AHeightWithNoStatedBoxIsTheDefault(
        string width, string height, string boxStyle, double widthPx, double heightPx)
    {
        using var doc = Load("", "<div style=\"" + boxStyle + "\">" + Drawing(width, height) + "</div>");
        var form = Assert.Single(doc.Pages[1].Resources.Forms);
        var placed = Assert.Single(doc.Pages[1].Contents.OfType<ConcatenateMatrix>()).Matrix;
        Assert.InRange(form.BBox!.URX, widthPx - Tolerance, widthPx + Tolerance);
        Assert.InRange(form.BBox!.URY, heightPx - Tolerance, heightPx + Tolerance);
        Assert.Equal(PxPt, placed.A, 3);
        Assert.Equal(PxPt, placed.D, 3);
    }

    [Theory]
    [InlineData("", "<div style=\"" + Border + "; " + Size + "\"></div>")]
    [InlineData("", "<div style=\"" + Border + "; " + Size + "\"><svg width=\"100%\" height=\"100%\">" + Shape + "</svg></div>")]
    [InlineData("#paper { " + Border + " }", "<div id=\"paper\" style=\"" + Size + "\"><svg width=\"100%\" height=\"100%\">" + Shape + "</svg></div>")]
    [InlineData("", "<div style=\"" + Border + "; " + Size + "\">inside</div>")]
    public void ABorderedBoxOfAStatedSize_IsStrokedRoundThatSize_WhateverItHolds_AndTheFlowGoesOnUnderIt(string sheet, string box)
    {
        using var doc = Load(sheet, box);
        var frame = Assert.Single(doc.Pages[1].Contents.OfType<Re>());
        Assert.InRange(frame.Width, BoxWidthPx * PxPt + BorderPt - Tolerance, BoxWidthPx * PxPt + BorderPt + Tolerance);
        Assert.InRange(frame.Height, BoxHeightPx * PxPt + BorderPt - Tolerance, BoxHeightPx * PxPt + BorderPt + Tolerance);
        Assert.True(TopOf(doc, "before") > frame.Y + frame.Height, "the box is stroked over the paragraph before it");
        // (the paragraph after stands one margin under the box - not a second box's height further down)
        Assert.InRange(TopOf(doc, "after"), frame.Y - LineAndMarginPt, frame.Y);
    }

    [Fact]
    public void ADrawingsPercentageSides_WithNoStatedBoxToShare_DoNotFillThePage()
    {
        // (an icon sized by a rule the flow does not carry - `width="100%" height="100%"` over a 16 x 16 viewBox -
        //  is not blown up to the page's width)
        using var doc = Load("", "<div><svg width=\"100%\" height=\"100%\" viewBox=\"0 0 16 16\">" + Shape + "</svg></div>");
        var form = Assert.Single(doc.Pages[1].Resources.Forms);
        var placed = Assert.Single(doc.Pages[1].Contents.OfType<ConcatenateMatrix>()).Matrix;
        Assert.True(form.BBox!.Width * placed.A < IconLimitPt, $"the icon is drawn {form.BBox!.Width * placed.A} wide");
    }

    [Theory]
    [InlineData("background-color: #f8fafc; ")]
    [InlineData("background-color: #f8fafc; " + Border + "; ")]
    [InlineData(Border + "; ")]
    public void ABoxWiderThanThePage_ThatHoldsADrawingOnly_GrowsTheSheet_TheDrawingAtItsSizeInsideIt(string paint)
    {
        using var doc = Load("", "<div style=\"" + paint + "width: 860px; height: 260px\">" + Drawing("100%", "100%") + "</div>");
        var page = doc.Pages[1];
        var form = Assert.Single(page.Resources.Forms);
        var placed = Assert.Single(page.Contents.OfType<ConcatenateMatrix>()).Matrix;
        Assert.InRange(form.BBox!.URX, WideBoxPx - Tolerance, WideBoxPx + Tolerance);
        Assert.Equal(PxPt, placed.A, 3);
        Assert.True(placed.E + WideBoxPx * PxPt <= page.MediaBox.URX, $"the drawing ends at {placed.E + WideBoxPx * PxPt} past the sheet's {page.MediaBox.URX}");
        Assert.All(page.Contents.OfType<Re>(), box => Assert.True(box.X + box.Width <= page.MediaBox.URX, $"the box ends at {box.X + box.Width} past the sheet's {page.MediaBox.URX}"));
    }

    [Fact]
    public void ADrawingThatFillsItsBorderedBox_StandsInsideTheFrame()
    {
        using var doc = Load("", "<div style=\"" + Border + "; " + Size + "\">" + Drawing("100%", "100%") + "</div>");
        var frame = Assert.Single(doc.Pages[1].Contents.OfType<Re>());
        var placed = Assert.Single(doc.Pages[1].Contents.OfType<ConcatenateMatrix>()).Matrix;
        // (the frame is stroked on its border's centreline: the drawing's foot stands on the border's inner edge)
        Assert.InRange(placed.F, frame.Y + BorderPt / 2 - Tolerance, frame.Y + BorderPt / 2 + Tolerance);
        Assert.InRange(placed.F + BoxHeightPx * PxPt, frame.Y + frame.Height - BorderPt / 2 - Tolerance, frame.Y + frame.Height - BorderPt / 2 + Tolerance);
    }
}
