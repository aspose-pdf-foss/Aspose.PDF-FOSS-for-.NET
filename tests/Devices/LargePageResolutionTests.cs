using System.IO;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>A page is drawn at the resolution asked for, however large its picture: a tall sheet at 320 dpi
/// is the 320 dpi pixel count and is tagged 320 dpi, where a picture of more than forty million pixels came
/// back at half the resolution without a word. A picture no image can hold is refused with an error that
/// says so, never drawn smaller.</summary>
public class LargePageResolutionTests
{
    // A sheet three times as tall as it is wide, 850 x 2551 points: 3777 x 11337 pixels at 320 dpi, some forty-three million.
    private const double SheetWidth = 850;
    private const double SheetHeight = 2551;
    private const int AskedDpi = 320;

    private static Document TallSheet()
    {
        var document = new Document();
        document.Pages.Add().SetPageSize(SheetWidth, SheetHeight);
        return document;
    }

    [Fact]
    public void ALargePage_IsDrawnAtTheResolutionAskedFor()
    {
        using var document = TallSheet();

        var picture = new PngDevice(new Resolution(AskedDpi)).Render(document.Pages[1]);

        Assert.Equal(((int)(SheetWidth * AskedDpi / 72), (int)(SheetHeight * AskedDpi / 72)), (picture.Width, picture.Height));
    }

    [Fact]
    public void ALargePagesJpeg_IsTaggedWithTheResolutionAskedFor()
    {
        using var document = TallSheet();
        using var output = new MemoryStream();

        new JpegDevice(new Resolution(AskedDpi)).Process(document.Pages[1], output);

        Assert.Equal((AskedDpi, AskedDpi), JfifDensity(output.ToArray()));
    }

    [Fact]
    public void APictureNoImageCanHold_IsRefusedWithAnErrorThatSaysSo()
    {
        using var document = new Document();
        document.Pages.Add().SetPageSize(612, 792);
        using var output = new MemoryStream();

        // A letter page at 3333 dpi is over a thousand million pixels.
        var error = Assert.Throws<PdfException>(() => new PngDevice(new Resolution(3333)).Process(document.Pages[1], output));

        Assert.Contains("28330 x 36663 pixels", error.Message);
        Assert.Contains("lower resolution", error.Message);
        Assert.Equal(0, output.Length);
    }

    // The density of a JFIF header: units at offset 13 (1 = dots per inch), then X and Y, two bytes each.
    private static (int X, int Y) JfifDensity(byte[] jpeg)
    {
        Assert.Equal((byte)'J', jpeg[6]);
        Assert.Equal(1, jpeg[13]);
        return ((jpeg[14] << 8) | jpeg[15], (jpeg[16] << 8) | jpeg[17]);
    }
}
