using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A page drawn as svg under a text layer of transparent, absolutely positioned words (a browser
/// viewer's way of showing a PDF): the drawing stays a vector drawing, the words are invisible text a reader copies, and a drawing
/// the page hides from assistive technology adds no text of its own.</summary>
public class HtmlToPdfTextLayerTests
{
    private const string Sheet = "body { margin: 0; } svg { display: block; max-width: 100%; height: auto; }"
        + ".sheet { page-break-after: always; position: relative; } .sheet:last-child { page-break-after: auto; }"
        + ".words { position: absolute; left: 0; top: 0; right: 0; bottom: 0; overflow: hidden; line-height: 1; }"
        + ".words span { color: transparent; position: absolute; white-space: pre; transform-origin: 0% 0%; }";

    private static Document Load(string html)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions { IsPriorityCssPageRule = true });
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static string Page(int sheets, string svgAttributes, string widthPx, string heightPx)
    {
        var svg = "<svg width=\"" + widthPx + "px\" height=\"" + heightPx + "px\" viewBox=\"0 0 " + widthPx + " " + heightPx + "\"" + svgAttributes + ">"
            + "<rect x=\"10\" y=\"10\" width=\"200\" height=\"100\" fill=\"#ddeeff\"/>"
            + "<text transform=\"translate(40 80) scale(1, -1)\"><tspan font-family=\"Arial\" font-size=\"20px\" y=\"0\" x=\"0 12 24 36 48\">Drawn</tspan></text></svg>";
        var words = "<div class=\"words\"><span style=\"left: 40px; top: 160px; font-size: 20px; font-family: sans-serif;\">Layer words</span></div>";
        var body = string.Concat(Enumerable.Repeat("<div class=\"sheet\">" + svg + words + "</div>", sheets));
        return "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>" + Sheet + "</style></head><body><div id=\"pages\">" + body + "</div></body></html>";
    }

    private static string Text(Document doc)
    {
        var absorber = new TextAbsorber();
        doc.Pages.Accept(absorber);
        return absorber.Text;
    }

    [Fact]
    public void TheLayersTransparentWordsAreInvisibleTextOverTheDrawing()
    {
        using var doc = Load(Page(1, "", "400", "300"));
        Assert.Contains("Layer words", Text(doc));
        var ops = doc.Pages[1].Contents.Cast<Operator>().Select(o => o.ToString()!.Trim()).ToList();
        Assert.Contains("3 Tr", ops);
    }

    [Fact]
    public void ADrawingTheSizeOfThePageLeavesNoBlankPageAfterItsSheet()
    {
        // (`svg { display: block }` reaches the drawing's placeholder: it stands on no line, whose descender spilled
        //  each sheet onto a blank page)
        using var doc = Load(Page(3, "", "857.5626666666667", "1122.6666666666665"));
        Assert.Equal(3, doc.Pages.Count);
    }

    [Fact]
    public void TheDrawingIsStampedAsVectorArtNotAsAPicture()
    {
        using var doc = Load(Page(1, "", "400", "300"));
        Assert.Equal(0, doc.Pages[1].Resources.Images.Count);
        Assert.NotEqual(0, doc.Pages[1].Resources.Forms.Count);
    }

    [Fact]
    public void ADrawingHiddenFromAssistiveTechnologyAddsNoTextOfItsOwn()
    {
        using var shown = Load(Page(1, "", "400", "300"));
        using var hidden = Load(Page(1, " aria-hidden=\"true\"", "400", "300"));
        // (the drawing's label is text where the page shows it to everyone: only then is the test's face installed)
        //  (the reader spaces a label set glyph by glyph: compare without spaces)
        if (!Text(shown).Replace(" ", "").Contains("Drawn")) return;
        var text = Text(hidden).Replace(" ", "");
        Assert.DoesNotContain("Drawn", text);
        Assert.Contains("Layerwords", text);
    }
}
