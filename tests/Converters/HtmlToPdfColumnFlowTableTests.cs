using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>Tables, a container closed by a clearing pseudo-element and layered background pictures of a page the
/// column formatter lays out (it holds a flex row).</summary>
public class HtmlToPdfColumnFlowTableTests
{
    private const double PxPt = 0.75;

    private const string Sheet =
        "body { font-family: Arial; font-size: 13px; margin: 0 } .row { display: flex } .row div { width: 50% } .narrow { width: 150pt } p { margin: 0 }"
        + "table { border-spacing: 3px; width: 400px } tr { height: 15px } tr.second { background: #00A1B1; color: white; height: 22px }"
        + "td { background-color: #E5F6F7 } td.d { border-right: 3px dotted #38B6C2 }"
        + "table.bar { height: 100px; border-spacing: 0 } table.bar td { background-color: #008000 }"
        + ".holder { background-color: #FFC0C0; width: 400px } .holder:after { content: \" \"; visibility: hidden; display: block; height: 0; clear: both }"
        + ".fl { float: left; width: 40%; height: 100px } .fr { float: right; width: 40%; height: 60px }";

    private static Document Load(string body, double? margin = null)
    {
        var html = "<!DOCTYPE html><html><head><style>" + Sheet + "</style></head><body><div class=\"row\"><div>Left</div><div>Right</div></div>"
            + body + "<div class=\"narrow\"><p>Closing words.</p></div></body></html>";
        var options = new HtmlLoadOptions();
        if (margin is { } m) options.PageInfo.Margin = new MarginInfo(m, m, m, m);
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), options);
        var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    /// <summary>The rectangles the first page fills in a colour, top down then left to right.</summary>
    private static List<Rectangle> Fills(Document doc, int r, int g, int b)
    {
        var fills = new List<Rectangle>();
        var pending = new List<Rectangle>();
        var colour = (R: 0.0, G: 0.0, B: 0.0);
        foreach (Operator op in doc.Pages[1].Contents)
        {
            switch (op)
            {
                case Aspose.Pdf.Operators.SetRGBColor fill: colour = (fill.R, fill.G, fill.B); break;
                case Aspose.Pdf.Operators.Re re:
                    pending.Add(new Rectangle(Math.Min(re.X, re.X + re.Width), Math.Min(re.Y, re.Y + re.Height), Math.Max(re.X, re.X + re.Width), Math.Max(re.Y, re.Y + re.Height)));
                    break;
                case Aspose.Pdf.Operators.Fill:
                    if (Math.Abs(colour.R * 255 - r) < 1.5 && Math.Abs(colour.G * 255 - g) < 1.5 && Math.Abs(colour.B * 255 - b) < 1.5) fills.AddRange(pending);
                    pending.Clear();
                    break;
                case Aspose.Pdf.Operators.Stroke or Aspose.Pdf.Operators.EndPath or Aspose.Pdf.Operators.Clip: pending.Clear(); break;
            }
        }
        return fills.OrderByDescending(f => Math.Round(f.URY, 1)).ThenBy(f => f.LLX).ToList();
    }

    private const string Grid =
        "<table><tr class=\"second\"><th>Name</th><th>Tabel</th><th>Tarief</th></tr>"
        + "<tr><td>LOON</td><td class=\"d\">1.841,60</td><td></td></tr><tr><td></td><td class=\"d\"></td><td></td></tr></table>";

    [Fact]
    public void ARowsGroundIsItsCells()
    {
        using var doc = Load(Grid);
        var head = Fills(doc, 0x00, 0xA1, 0xB1);
        Assert.Equal(3, head.Count);
        Assert.All(head, cell => Assert.Equal(22 * PxPt, cell.Height, 0));
    }

    [Fact]
    public void AnEmptyCellIsFilledTheRowsBandHigh()
    {
        using var doc = Load(Grid);
        var cells = Fills(doc, 0xE5, 0xF6, 0xF7);
        Assert.Equal(6, cells.Count);
        // the row of three empty cells stands as high as the row its `tr` height floors, and each of its cells with it
        Assert.All(cells.Skip(3), cell => Assert.InRange(cell.Height, 15 * PxPt - 0.1, 15 * PxPt + 0.1));
        Assert.All(cells.Take(3), cell => Assert.Equal(cells[0].Height, cell.Height, 1));
    }

    [Fact]
    public void TheSheetsBorderSpacingStandsBetweenTheCells()
    {
        using var doc = Load(Grid);
        var cells = Fills(doc, 0xE5, 0xF6, 0xF7);
        Assert.Equal(3 * PxPt, cells[1].LLX - cells[0].URX, 1);
        Assert.Equal(3 * PxPt, cells[0].LLY - cells[3].URY, 1);
    }

    [Fact]
    public void ACellOfASeparatedTableDrawsItsOwnBorder()
    {
        using var doc = Load(Grid);
        var strokes = doc.Pages[1].Contents.Cast<Operator>().OfType<Aspose.Pdf.Operators.SetRGBColorStroke>()
            .Count(s => Math.Abs(s.R * 255 - 0x38) < 1.5 && Math.Abs(s.G * 255 - 0xB6) < 1.5 && Math.Abs(s.B * 255 - 0xC2) < 1.5);
        Assert.True(strokes >= 2, "the dotted right border of the two middle cells is stroked in its colour");
    }

    [Fact]
    public void AColElementSizesItsColumn()
    {
        using var doc = Load("<table><colgroup><col style=\"width: 120px\" /><col style=\"width: 200px\" /></colgroup>"
            + "<tr><td></td><td>second</td><td>third</td></tr></table>");
        var cells = Fills(doc, 0xE5, 0xF6, 0xF7);
        Assert.Equal(3, cells.Count);
        Assert.Equal(120 * PxPt, cells[0].Width, 1);
        Assert.Equal(200 * PxPt, cells[1].Width, 1);
    }

    [Fact]
    public void ATablesStatedHeightIsSharedByItsRows()
    {
        using var doc = Load("<table class=\"bar\"><tr><td>Pay</td><td>2.192,30</td></tr></table>");
        var cells = Fills(doc, 0x00, 0x80, 0x00);
        Assert.Equal(2, cells.Count);
        Assert.All(cells, cell => Assert.Equal(100 * PxPt, cell.Height, 1));
    }

    [Fact]
    public void AContainerClosedByAClearingPseudoElementHoldsItsFloats()
    {
        using var doc = Load("<div class=\"holder\"><div class=\"fl\">left float</div><div class=\"fr\">right float</div></div><p>after the floats</p>");
        var ground = Fills(doc, 0xFF, 0xC0, 0xC0);
        Assert.NotEmpty(ground);
        Assert.Equal(100 * PxPt, ground.Max(f => f.URY) - ground.Min(f => f.LLY), 1);
    }

    private const string RedPicture = "iVBORw0KGgoAAAANSUhEUgAAAAQAAAACCAIAAADwyuo0AAAAEElEQVR4nGP4z8AARwzIHABvqgf5gNwAKAAAAABJRU5ErkJggg==";   // 4 x 2 px
    private const string BluePicture = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAD0lEQVR4nGNgYPgPRmAKABf2A/1+6zfzAAAAAElFTkSuQmCC";    // 2 x 2 px

    [Fact]
    public void EachBackgroundPictureIsSeatedAndSizedByItsOwnEntry()
    {
        // a box of 400 x 200 px: the first picture half the box wide, 10 px in from the right and 20 px down;
        // the second 20 x 10 px in the bottom left corner
        using var doc = Load("<div style=\"width: 400px; height: 200px; background-color: #FFFF00; background-repeat: no-repeat;"
            + " background-image: url(data:image/png;base64," + RedPicture + "), url(data:image/png;base64," + BluePicture + ");"
            + " background-position: right 10px top 20px, left 0px bottom 0px; background-size: 50%, 20px 10px\"></div>");
        var box = Assert.Single(Fills(doc, 0xFF, 0xFF, 0x00));
        var absorber = new ImagePlacementAbsorber();
        doc.Pages[1].Accept(absorber);
        var pictures = absorber.ImagePlacements.Cast<ImagePlacement>().Select(p => p.Rectangle).OrderByDescending(r => r.Width).ToList();
        Assert.Equal(2, pictures.Count);
        var (wide, small) = (pictures[0], pictures[1]);
        Assert.Equal(200 * PxPt, wide.Width, 1);
        Assert.Equal(100 * PxPt, wide.Height, 1);
        Assert.Equal(box.URX - 10 * PxPt, wide.URX, 1);
        Assert.Equal(box.URY - 20 * PxPt, wide.URY, 1);
        Assert.Equal(20 * PxPt, small.Width, 1);
        Assert.Equal(10 * PxPt, small.Height, 1);
        Assert.Equal(box.LLX, small.LLX, 1);
        Assert.Equal(box.LLY, small.LLY, 1);
    }

    [Fact]
    public void UnderTheCallersMarginsTheSheetGrowsToItsContent()
    {
        using var doc = Load("<div style=\"width: 1190px; height: 40px; background-color: #FFFF00\">wide</div>", margin: 36);
        Assert.Equal(1190 * PxPt + 2 * 36, doc.Pages[1].Rect.Width, 1);
    }
}
