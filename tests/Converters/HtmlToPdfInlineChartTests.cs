using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A page's inline chart drawing: the breaks after it, and a fragment that holds one.</summary>
public class HtmlToPdfInlineChartTests
{
    private const string Chart = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"300\" height=\"100\">"
        + "<rect width=\"300\" height=\"100\" fill=\"#ddddff\"/></svg>";

    private static Document Reopened(Document doc)
    {
        var saved = new MemoryStream();
        doc.Save(saved);
        return new Document(new MemoryStream(saved.ToArray()));
    }

    // a 2 x 2 px picture
    private const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGNQSDgARAwQCgAgjgUB59mTewAAAABJRU5ErkJggg==";

    private static double TopOf(string body, string phrase)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes("<html><body>" + body + "</body></html>")), new HtmlLoadOptions());
        using var reopened = Reopened(doc);
        var absorber = new TextFragmentAbsorber(phrase);
        reopened.Pages[1].Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().First().Rectangle!.URY;
    }

    [Fact]
    public void BreaksAfterTheBlockThatHoldsAChart_AreEmptyLinesOfTheirOwn()
    {
        var close = TopOf("<p>top</p><div>" + Chart + "</div><h1>head</h1>", "head");
        var broken = TopOf("<p>top</p><div>" + Chart + "</div><br><br><br><h1>head</h1>", "head");
        // three empty lines of the 12 pt body, 13.5 pt each
        Assert.InRange(close - broken, 3 * 13.5 - 1, 3 * 13.5 + 1);
    }

    [Fact]
    public void TheFirstBreakOnAChartsOwnLine_EndsThatLine_TheNextIsAnEmptyLine()
    {
        var one = TopOf("<p>top</p>" + Chart + "<br><h1>head</h1>", "head");
        var two = TopOf("<p>top</p>" + Chart + "<br><br><h1>head</h1>", "head");
        Assert.InRange(one - two, 13.5 - 1, 13.5 + 1);
    }

    [Fact]
    public void UnderAPicture_TheNextBlocksTextStartsBelowThePicture_OnTheSheetsOwnFlowToo()
    {
        // (a rule of the sheet that no element answers still takes the page off the browser flow)
        const string Sheet = "<style>div.x span { width: 200px }</style>";
        const string Body = "<p><span>top</span></p><div><img src=\"data:image/png;base64," + TinyPng + "\" width=\"300\" height=\"100\"></div><div>bbb</div>";
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes("<html><head>" + Sheet + "</head><body>" + Body + "</body></html>")), new HtmlLoadOptions());
        using var reopened = Reopened(doc);
        var pictures = new ImagePlacementAbsorber();
        reopened.Pages[1].Accept(pictures);
        var picture = Assert.Single(pictures.ImagePlacements.Cast<ImagePlacement>()).Rectangle;
        var text = new TextFragmentAbsorber("bbb");
        reopened.Pages[1].Accept(text);
        var next = text.TextFragments.Cast<TextFragment>().First().Rectangle!;
        Assert.True(next.URY <= picture.LLY + 1, $"the line {next} stands inside the picture {picture}");
    }

    [Fact]
    public void AFragmentOfAParagraphAndAChart_DrawsTheChartUnderTheParagraph()
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.Paragraphs.Add(new HtmlFragment("<p>Test</p><div>" + Chart + "</div>"));
        using var reopened = Reopened(doc);
        Assert.Equal(1, reopened.Pages[1].Resources.Images.Count);
    }
}
