using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>A large page is drawn strip by strip, so the layers and masks its content needs are a
/// strip's size and not the page's: the picture is the one the page gives drawn at one go - the same
/// size, what crosses from one strip into the next meets itself there, and no sample is further from
/// its value than a rounding step.</summary>
public class PageDrawnInStripsTests
{
    private const int Dpi = 150;
    private const int SamplesPerRoundingSlip = 100_000;

    // Fills, a clipped fill, strokes at a slant, a curve and lines of text, all over the page's height.
    private static byte[] BusyPage()
    {
        var content = new StringBuilder();
        content.Append("0.2 0.4 0.8 rg 40 30 200 730 re f\n");
        content.Append("q 300 100 250 600 re W n 0.9 0.5 0.1 rg 0 0 612 792 re f Q\n");
        content.Append("0 0 0 RG 3 w 20 20 m 590 770 l S 1.5 w 590 20 m 20 770 l S\n");
        content.Append("0.1 0.6 0.2 RG 5 w 60 700 m 200 100 400 900 560 90 c S\n");
        for (var line = 0; line < 30; line++)
            content.Append($"BT /F1 14 Tf 0 g 70 {760 - line * 25} Td (Line {line} of a page drawn in strips) Tj ET\n");
        return PdfBuilder.BuildWithTextContent(Encoding.ASCII.GetBytes(content.ToString()));
    }

    private static RgbaBuffer Draw(byte[] pdf, long? stripPixels)
    {
        using var document = Document.Open(pdf);
        var renderer = new SoftwarePageRenderer();
        if (stripPixels is { } pixels) renderer.StripPixels = pixels;
        return renderer.RenderPage(document.Pages[1], Dpi);
    }

    [Theory]
    [InlineData(1_000_000)] // two strips
    [InlineData(300_000)]   // seven strips, the last one shorter
    [InlineData(1_275)]     // a strip a row
    public void APageDrawnInStrips_IsThePictureOfThePageDrawnAtOneGo(long stripPixels)
    {
        var pdf = BusyPage();

        var whole = Draw(pdf, stripPixels: null);
        var inStrips = Draw(pdf, stripPixels);

        Assert.Equal((whole.Width, whole.Height), (inStrips.Width, inStrips.Height));
        var differing = 0; var largest = 0;
        for (var i = 0; i < whole.Data.Length; i++)
        {
            var step = System.Math.Abs(whole.Data[i] - inStrips.Data[i]);
            if (step > 0) differing++;
            if (step > largest) largest = step;
        }
        // A strip's rows are placed by the same arithmetic on a shifted box, so a sample on the edge of a
        // rounding step may fall on its other side: a few in a million, by one step.
        Assert.InRange(largest, 0, 1);
        Assert.InRange(differing, 0, whole.Data.Length / SamplesPerRoundingSlip);
    }

    [Fact]
    public void APageWithBareTransparentPaper_KeepsItInEveryStrip()
    {
        var pdf = PdfBuilder.BuildWithTextContent(Encoding.ASCII.GetBytes("1 0 0 rg 100 100 50 600 re f"));
        using var document = Document.Open(pdf);
        var renderer = new SoftwarePageRenderer { TransparentBackground = true, StripPixels = 300_000 };

        var picture = renderer.RenderPage(document.Pages[1], Dpi);

        // Left of the red bar the paper is clear on every row; inside it the red is opaque.
        for (var y = 400; y < 1200; y += 100)
        {
            Assert.Equal(0, picture.Data[(y * picture.Width + 20) * 4 + 3]);
            Assert.Equal(byte.MaxValue, picture.Data[(y * picture.Width + 250) * 4 + 3]);
        }
    }
}
