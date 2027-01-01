using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A page wider than the sheet, asked to be scaled to the sheet's width: laid out at its own width and drawn at the scale that fits it.</summary>
public class HtmlToPdfScaleToPageWidthTests
{
    private const double BoxWidthPt = 1190 * 0.75;
    private const double BandHeightPt = 300 * 0.75;
    private const double SheetWidthPt = 595;
    private const double SheetHeightPt = 842;

    // a box of 1190 px: a flex row of two cells, then eight bands of 300 px, the first red
    private static string Page()
    {
        var bands = string.Concat(Enumerable.Range(0, 8).Select(i =>
            "<div class=\"b\" style=\"background:" + (i == 0 ? "#ff0000" : i % 2 == 0 ? "#00aa00" : "#0000cc") + "\">Band " + (i + 1) + "</div>"));
        return "<!DOCTYPE html><html><head><style>body { font-family: Arial; font-size: 13px; margin: 0 } .page { width: 1190px }"
            + ".row { display: flex } .row div { width: 50% } .b { height: 300px; color: white }</style></head><body><div class=\"page\">"
            + "<div class=\"row\"><div>Left</div><div>Right</div></div>" + bands + "</div></body></html>";
    }

    private static Document Convert(double margin, bool scaled)
    {
        var options = new HtmlLoadOptions();
        if (scaled) options.PageLayoutOption = HtmlPageLayoutOption.ScaleToPageWidth;
        options.PageInfo.Margin = new MarginInfo(margin, margin, margin, margin);
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(Page())), options);
        var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    /// <summary>The red band as the page shows it: its box through the matrix the sheet is drawn at.</summary>
    private static (double Width, double Height, double Left) RedBand(Document doc)
    {
        var scale = 1.0;
        var red = false;
        foreach (Operator op in doc.Pages[1].Contents)
        {
            switch (op)
            {
                case Aspose.Pdf.Operators.ConcatenateMatrix cm when scale == 1.0 && Math.Abs(cm.Matrix.A - cm.Matrix.D) < 1e-6 && cm.Matrix.A < 1:
                    scale = cm.Matrix.A;
                    break;
                case Aspose.Pdf.Operators.SetRGBColor fill:
                    red = fill.R > 0.99 && fill.G < 0.01 && fill.B < 0.01;
                    break;
                case Aspose.Pdf.Operators.Re re when red:
                    return (Math.Abs(re.Width) * scale, Math.Abs(re.Height) * scale, Math.Min(re.X, re.X + re.Width) * scale);
            }
        }
        throw new InvalidOperationException("the red band is not painted");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(36)]
    public void TheSheetIsTheCallersAndThePageFitsItsContentBox(double margin)
    {
        using var doc = Convert(margin, scaled: true);
        var content = SheetWidthPt - 2 * margin;
        var scale = content / BoxWidthPt;
        var band = RedBand(doc);
        Assert.Equal(SheetWidthPt, doc.Pages[1].Rect.Width, 1);
        Assert.Equal(SheetHeightPt, doc.Pages[1].Rect.Height, 1);
        Assert.Equal(content, band.Width, 0);
        Assert.Equal(BandHeightPt * scale, band.Height, 0);
        Assert.Equal(margin, band.Left, 0);
    }

    [Fact]
    public void ASheetHoldsItsContentHeightOverTheScale()
    {
        // eight bands and a line at 2/3: 1215 pt of the sheet's 842 a page - two sheets, where the unscaled page takes more
        using var scaled = Convert(0, scaled: true);
        Assert.Equal(2, scaled.Pages.Count);
    }

    [Fact]
    public void APageThatFitsIsNotScaled()
    {
        var html = Page().Replace("1190px", "400px");
        var options = new HtmlLoadOptions { PageLayoutOption = HtmlPageLayoutOption.ScaleToPageWidth };
        options.PageInfo.Margin = new MarginInfo(36, 36, 36, 36);
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), options);
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        using var back = new Document(saved);
        var band = RedBand(back);
        Assert.Equal(400 * 0.75, band.Width, 0);
        Assert.Equal(BandHeightPt, band.Height, 0);
    }
}
