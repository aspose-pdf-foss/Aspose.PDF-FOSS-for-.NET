using System;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>
/// An SVG picture added to a page as a paragraph is drawn as what it is - lines, curves and text, sharp at any zoom -
/// where it went in as a bitmap of itself: zoomed in, a logo showed its pixels, and the file carried an image many
/// times the size of the drawing.
/// </summary>
public class SvgPictureKeptVectorTests
{
    // The page's default margins, as the flow seats its first paragraph: left 90, top 72 on an A4 page 842 tall.
    private const double Left = 90, PageHeight = 842, Top = 72;

    /// <summary>A drawing twice as wide as tall: a red left half and a blue right half.</summary>
    private const string TwoHalves =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"50\" viewBox=\"0 0 100 50\">"
        + "<rect x=\"0\" y=\"0\" width=\"50\" height=\"50\" fill=\"#ff0000\"/>"
        + "<rect x=\"50\" y=\"0\" width=\"50\" height=\"50\" fill=\"#0000ff\"/></svg>";

    private static Aspose.Pdf.Image Picture(string svg, double fixWidth = 0, double fixHeight = 0)
    {
        var image = new Aspose.Pdf.Image { FileType = ImageFileType.Svg, ImageStream = new MemoryStream(Encoding.UTF8.GetBytes(svg)) };
        if (fixWidth > 0) image.FixWidth = fixWidth;
        if (fixHeight > 0) image.FixHeight = fixHeight;
        return image;
    }

    private static byte[] Saved(Action<Page> fill)
    {
        using var document = new Document();
        fill(document.Pages.Add());
        var saved = new MemoryStream();
        document.Save(saved);
        return saved.ToArray();
    }

    /// <summary>The colour of the page at a point given from its left and its top edge, as "r,g,b".</summary>
    private static Func<double, double, string> Colours(byte[] file, int pageNumber = 1)
    {
        using var document = new Document(new MemoryStream(file));
        var render = new SoftwarePageRenderer().RenderPage(document.Pages[pageNumber], 72);
        var (data, width) = (render.Data, render.Width);
        return (x, y) =>
        {
            var at = ((int)y * width + (int)x) * 4;
            return $"{data[at]},{data[at + 1]},{data[at + 2]}";
        };
    }

    private const string Red = "255,0,0", Blue = "0,0,255", White = "255,255,255";

    [Fact]
    public void AnSvgPictureIsDrawnAsItsOwnShapesNotAsAnImage()
    {
        var file = Saved(page => page.Paragraphs.Add(Picture(TwoHalves)));

        using var document = new Document(new MemoryStream(file));
        Assert.Equal(0, document.Pages[1].Resources.Images.Count);
        Assert.DoesNotContain("/Subtype /Image", Encoding.GetEncoding("ISO-8859-1").GetString(file).Replace("/Subtype/Image", "/Subtype /Image"));
        // At its own size, 100 by 50 points from the page's margins: red on the left, blue on the right.
        var colour = Colours(file);
        Assert.Equal(Red, colour(Left + 25, Top + 25));
        Assert.Equal(Blue, colour(Left + 75, Top + 25));
        Assert.Equal(White, colour(Left + 110, Top + 25));
        Assert.Equal(White, colour(Left + 25, Top + 60));
    }

    [Fact]
    public void InAFixBoxTheDrawingKeepsItsProportionsInTheMiddleOfTheBox()
    {
        // 100 by 50 in a box of 200 by 200: drawn 200 by 100, with a band of 50 free above and below it.
        var colour = Colours(Saved(page => page.Paragraphs.Add(Picture(TwoHalves, 200, 200))));

        Assert.Equal(White, colour(Left + 50, Top + 25));
        Assert.Equal(Red, colour(Left + 50, Top + 100));
        Assert.Equal(Blue, colour(Left + 150, Top + 100));
        Assert.Equal(White, colour(Left + 150, Top + 175));
    }

    [Fact]
    public void TheTextOfAnSvgPictureStaysText()
    {
        const string labelled =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"40\" viewBox=\"0 0 200 40\">"
            + "<text x=\"10\" y=\"25\" font-family=\"Helvetica\" font-size=\"14\">Quarterly total</text></svg>";
        var file = Saved(page => page.Paragraphs.Add(Picture(labelled)));

        using var document = new Document(new MemoryStream(file));
        var absorber = new TextAbsorber();
        document.Pages[1].Accept(absorber);
        Assert.Contains("Quarterly total", absorber.Text);
    }

    [Fact]
    public void ADrawingMovedToTheNextPageIsVectorThereToo()
    {
        // A picture too tall for what is left of the first page goes to the second, bound to it when the page is made.
        var file = Saved(page =>
        {
            page.Paragraphs.Add(Picture(TwoHalves, 400, 500));
            page.Paragraphs.Add(Picture(TwoHalves, 400, 500));
        });

        using var document = new Document(new MemoryStream(file));
        Assert.Equal(2, document.Pages.Count);
        Assert.Equal(0, document.Pages[2].Resources.Images.Count);
        // 100 by 50 in 400 by 500: drawn 400 by 200, with 150 free above it.
        var colour = Colours(file, pageNumber: 2);
        Assert.Equal(White, colour(Left + 100, Top + 75));
        Assert.Equal(Red, colour(Left + 100, Top + 250));
        Assert.Equal(Blue, colour(Left + 300, Top + 250));
    }

    [Fact]
    public void ARasterPictureIsStillAnImage()
    {
        // A 2 by 2 PNG: one image on the page, as before.
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEklEQVR4nGP4z8DAAMIM/xkYAA/6Av5sWgKRAAAAAElFTkSuQmCC");
        var file = Saved(page => page.Paragraphs.Add(new Aspose.Pdf.Image { ImageStream = new MemoryStream(png), FixWidth = 50, FixHeight = 50 }));

        using var document = new Document(new MemoryStream(file));
        Assert.Equal(1, document.Pages[1].Resources.Images.Count);
    }
}
