using System;
using System.IO;
using System.Linq;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Forms;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>
/// A dynamic form laid out as its reader lays it out: a text box that says it may be divided is cut between its
/// lines at the foot of the page, where it used to open the next page whole and leave the foot empty; and a draw
/// whose value is an arc paints its ellipse, where a designer's numbered marks - a filled disc under a white digit
/// - came out as nothing.
/// </summary>
public class XfaLaidOutFormTests
{
    private static Document Flattened(byte[] form)
    {
        var saved = new MemoryStream();
        using (var doc = new Document(new MemoryStream(form)))
        {
            doc.Flatten();
            doc.Save(saved);
        }
        return new Document(new MemoryStream(saved.ToArray()));
    }

    private static string Text(Document doc, int page)
    {
        var absorber = new TextAbsorber();
        doc.Pages[page].Accept(absorber);
        return absorber.Text;
    }

    /// <summary>A letter that fills 270 of a content area's 300 points and closes with four lines of 12 point
    /// text, said to be divisible or not: two of the lines fit the foot of the page.</summary>
    private static byte[] LetterWithClosingLines(string keep) =>
        XfaFormFile.Dynamic(
            "<subform name=\"letter\" layout=\"tb\" w=\"540pt\">"
            + "<draw w=\"400pt\" h=\"270pt\"><value><text>BODY</text></value></draw>"
            + "<draw w=\"400pt\" minH=\"56pt\"><value><exData contentType=\"text/html\"><body xmlns=\"http://www.w3.org/1999/xhtml\">"
            + "<p>CLOSING ONE</p><p>CLOSING TWO</p><p>CLOSING THREE</p><p>CLOSING FOUR</p></body></exData></value>"
            + "<font typeface=\"Arial\" size=\"12pt\"/>" + keep + "</draw></subform>",
            pageSet: XfaFormFile.PageSet(300));

    [Fact]
    public void ATextBoxThatSaysItMayBeDividedIsCutBetweenItsLinesAtTheFootOfThePage()
    {
        using var doc = Flattened(LetterWithClosingLines("<keep intact=\"none\"/>"));

        Assert.Equal(2, doc.Pages.Count);
        var first = Text(doc, 1);
        var second = Text(doc, 2);
        Assert.True(first.Contains("CLOSING ONE"), "page 1: [" + first.Trim() + "] page 2: [" + second.Trim() + "]");
        Assert.DoesNotContain("CLOSING FOUR", first);
        Assert.Contains("CLOSING FOUR", second);
        Assert.DoesNotContain("CLOSING ONE", second);
        // No line is on both pages, and none is lost.
        foreach (var line in new[] { "CLOSING ONE", "CLOSING TWO", "CLOSING THREE", "CLOSING FOUR" })
            Assert.True(first.Contains(line) ^ second.Contains(line), line);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<keep intact=\"contentArea\"/>")]
    public void ATextBoxThatDoesNotSaySoMovesWhole(string keep)
    {
        using var doc = Flattened(LetterWithClosingLines(keep));

        Assert.Equal(2, doc.Pages.Count);
        Assert.DoesNotContain("CLOSING", Text(doc, 1));
        Assert.Contains("CLOSING ONE", Text(doc, 2));
    }

    /// <summary>The colour of the page at a point given in points from its top left corner.</summary>
    private static (int R, int G, int B) ColourAt(Document doc, double x, double y)
    {
        var saved = new MemoryStream();
        doc.Save(saved);
        var render = new SoftwarePageRenderer().RenderPage(saved.ToArray(), 1, 72);
        var at = ((int)y * render.Width + (int)x) * 4;
        return (render.Data[at], render.Data[at + 1], render.Data[at + 2]);
    }

    private static byte[] FormWithArc(string arc, string box = "w=\"40pt\" h=\"40pt\"") =>
        XfaFormFile.Dynamic("<subform name=\"body\" w=\"540pt\" h=\"200pt\">"
            + $"<draw name=\"mark\" x=\"100pt\" y=\"50pt\" {box}><value>{arc}</value></draw></subform>");

    // The content area starts 36 points in: the draw's box is at 136..176 across and 86..126 down the page.
    private const double BoxLeft = 136, BoxTop = 86, BoxSide = 40;

    [Fact]
    public void AFilledArcIsADiscInItsBox()
    {
        using var doc = Flattened(FormWithArc("<arc><edge presence=\"hidden\"/><fill><color value=\"39,194,255\"/></fill></arc>"));

        Assert.Equal((39, 194, 255), ColourAt(doc, BoxLeft + BoxSide / 2, BoxTop + BoxSide / 2));
        // The corner of the box lies outside the disc.
        Assert.Equal((255, 255, 255), ColourAt(doc, BoxLeft + 2, BoxTop + 2));
        Assert.Equal((255, 255, 255), ColourAt(doc, BoxLeft + BoxSide + 4, BoxTop + BoxSide / 2));
    }

    [Fact]
    public void AnArcWithAnEdgeIsStrokedAndNotFilled()
    {
        using var doc = Flattened(FormWithArc("<arc><edge thickness=\"4pt\"><color value=\"255,0,0\"/></edge></arc>"));

        // On the ellipse, at three o'clock; its middle stays paper.
        Assert.Equal((255, 0, 0), ColourAt(doc, BoxLeft + BoxSide - 0.5, BoxTop + BoxSide / 2));
        Assert.Equal((255, 255, 255), ColourAt(doc, BoxLeft + BoxSide / 2, BoxTop + BoxSide / 2));
    }

    [Fact]
    public void AnArcOfAQuarterTurnIsStrokedAlongThatQuarterAlone()
    {
        // From three o'clock counter-clockwise to twelve.
        using var doc = Flattened(FormWithArc("<arc startAngle=\"0\" sweepAngle=\"90\"><edge thickness=\"4pt\"><color value=\"255,0,0\"/></edge></arc>"));

        var middle = BoxSide / 2;
        var reach = middle * Math.Sqrt(0.5);
        Assert.Equal((255, 0, 0), ColourAt(doc, BoxLeft + middle + reach, BoxTop + middle - reach));
        Assert.Equal((255, 255, 255), ColourAt(doc, BoxLeft + middle - reach, BoxTop + middle + reach));
    }

    [Fact]
    public void ACircularArcIsACircleOfTheBoxsShorterSide()
    {
        using var doc = Flattened(FormWithArc("<arc circular=\"1\"><edge presence=\"hidden\"/><fill><color value=\"0,0,255\"/></fill></arc>",
            box: "w=\"80pt\" h=\"40pt\""));

        // The box is 80 wide: the circle of 40 stands in its middle, 20 in from either side.
        Assert.Equal((0, 0, 255), ColourAt(doc, BoxLeft + 40, BoxTop + 20));
        Assert.Equal((255, 255, 255), ColourAt(doc, BoxLeft + 8, BoxTop + 20));
    }
}
