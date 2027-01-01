using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>The page's sheet reaches into its inline drawings: a rule that names a class or an id a drawing holds
/// styles the drawing's elements, as a diagram library's sheet does its links - and that sheet's empty layers
/// leave the page its flow.</summary>
public class HtmlToPdfInlineSvgSheetTests
{
    private const string Green = "0 1 0 rg";
    private const string Red = "1 0 0 rg";
    private const string RedStroke = "1 0 0 RG";
    private const string Black = "0 0 0 rg";
    private const string Layers = ".back, .grid { position: absolute; top: 0; left: 0; right: 0; bottom: 0 }";
    private const string WideDrawing = "<svg width=\"860\" height=\"100\"><rect width=\"10\" height=\"10\"/></svg>";

    private static Document Load(string sheet, string body)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            "<html><head><style>" + sheet + "</style></head><body><p>before</p>" + body + "<p>after</p></body></html>")), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static string DrawingContent(string sheet, string drawing)
    {
        using var doc = Load(sheet, "<div>" + drawing + "</div>");
        return Encoding.ASCII.GetString(Assert.Single(doc.Pages[1].Resources.Forms).DecodedBytes);
    }

    private static string Drawing(string inside) => "<svg width=\"200\" height=\"100\">" + inside + "</svg>";

    [Theory]
    [InlineData(".c { fill: #00ff00 }", "<rect class=\"c\" width=\"10\" height=\"10\"/>")]
    [InlineData("#only { fill: #00ff00 }", "<rect id=\"only\" width=\"10\" height=\"10\"/>")]
    [InlineData("p { color: red } .link .c, .other { fill: #00ff00 !important; cursor: move }", "<g class=\"link\"><rect class=\"c\" width=\"10\" height=\"10\"/></g>")]
    [InlineData("/* .c { fill: red } */ rect.c { fill: #00ff00 }", "<rect class='c' width=\"10\" height=\"10\"/>")]
    public void APageRuleThatNamesADrawingsClassOrId_StylesThatElement(string sheet, string inside)
    {
        var content = DrawingContent(sheet, Drawing(inside));
        Assert.Contains(Green, content);
        Assert.DoesNotContain(Black, content);
    }

    [Theory]
    [InlineData(".c:hover { fill: #00ff00 }")]
    [InlineData(".d { fill: #00ff00 }")]
    [InlineData("@media print { .c { fill: #00ff00 } }")]
    [InlineData(".c { width: 300px; display: block }")]
    public void APageRuleThatDoesNotReachTheDrawing_LeavesItAsItIs(string sheet)
    {
        var content = DrawingContent(sheet, Drawing("<rect class=\"c\" width=\"10\" height=\"10\"/>"));
        Assert.Contains(Black, content);
        Assert.DoesNotContain(Green, content);
    }

    [Fact]
    public void ALinksSheet_LeavesItsPathUnfilledAndHidesItsHandles()
    {
        var content = DrawingContent(
            ".link .connection { fill: none } .handles { opacity: 0 } .link .options { display: none }",
            Drawing("<g class=\"link\"><path class=\"connection\" stroke=\"#ff0000\" d=\"M10 10 L100 60 L10 90\"/>"
                    + "<g class=\"handles\"><circle fill=\"#00ff00\" opacity=\"0.1\" cx=\"50\" cy=\"50\" r=\"9\"/></g>"
                    + "<g class=\"options\"><circle fill=\"#00ff00\" cx=\"80\" cy=\"50\" r=\"9\"/></g></g>"));
        Assert.Contains(RedStroke, content);
        Assert.DoesNotContain(Black, content);
        Assert.DoesNotContain(Green, content);
    }

    [Fact]
    public void TheDrawingsOwnSheet_OutweighsThePages()
    {
        var content = DrawingContent(".c { fill: #ff0000 }",
            Drawing("<style>.c { fill: #00ff00 }</style><rect class=\"c\" width=\"10\" height=\"10\"/>"));
        Assert.Contains(Green, content);
        Assert.DoesNotContain(Red, content);
    }

    [Fact]
    public void EmptyLayersSpreadOverTheirBox_LeaveThePageTheFlowItHasWithoutThem()
    {
        const string body = "<div style=\"position: relative; width: 860px; height: 100px\"><div class=\"back\"></div><div class=\"grid\"></div>"
                            + WideDrawing + "</div>";
        using var plain = Load("", body);
        using var layered = Load(Layers, body);
        Assert.Equal(plain.Pages[1].Rect!.Width, layered.Pages[1].Rect!.Width, 2);
        Assert.Equal(Assert.Single(plain.Pages[1].Resources.Forms).BBox!.URX, Assert.Single(layered.Pages[1].Resources.Forms).BBox!.URX, 2);
        Assert.Equal(TopOf(plain, "after"), TopOf(layered, "after"), 2);
    }

    private static double TopOf(Document doc, string word)
    {
        var absorber = new Aspose.Pdf.Text.TextFragmentAbsorber(word);
        doc.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments!.Cast<Aspose.Pdf.Text.TextFragment>()).Rectangle!.URY;
    }
}
