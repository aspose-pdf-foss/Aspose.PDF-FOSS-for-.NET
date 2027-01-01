using System;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>The faces, generated boxes and table rows of a page the column formatter lays out (it holds a flex row).</summary>
public class HtmlToPdfColumnFlowFaceTests
{
    private const double PxPt = 0.75;

    private static Document Load(string sheet, string body)
    {
        var html = "<!DOCTYPE html><html><head><style>html { font-family: sans-serif } body { margin: 0 }"
            + ".rowx { display: flex } .rowx div { width: 50% } .narrow { width: 150pt } p { margin: 0 }" + sheet + "</style></head><body>"
            + "<div class=\"rowx\"><div>Left</div><div>Right</div></div>" + body + "<div class=\"narrow\"><p>Closing words.</p></div></body></html>";
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());
        var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static TextFragment Fragment(Document doc, string text)
    {
        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        var fragment = absorber.TextFragments!.Cast<TextFragment>().FirstOrDefault(f => f.Text.Contains(text, StringComparison.Ordinal));
        Assert.True(fragment is not null, "the page shows '" + text + "'");
        return fragment!;
    }

    private static string Face(Document doc, string text) => Fragment(doc, text).TextState!.Font!.FontName.Replace(" ", "").Replace("-", "");

    private static double Baseline(Document doc, string text)
    {
        var fragment = Fragment(doc, text);
        return (fragment.BaselinePosition ?? fragment.Position)!.YIndent;
    }

    /// <summary>Whether the system this test runs on has the family (a face it lacks falls through, by design).</summary>
    private static bool Installed(string family) => FontRepository.FaceInstalled(family);

    [Fact]
    public void TheHtmlElementsFamilyIsTheBodysToInherit()
    {
        using var doc = Load("", "<p>Plain words</p>");
        Assert.Contains("Arial", Face(doc, "Plain words"));
    }

    [Fact]
    public void AnInstalledFamilyIsDrawnInItsOwnProgramSlantedAndBold()
    {
        if (!Installed("Verdana")) return;
        using var doc = Load("h3 { font-family: Verdana; font-size: 12pt; font-style: italic; font-weight: bold }", "<h3>Slanted heading</h3>");
        var face = Face(doc, "Slanted heading");
        Assert.Contains("Verdana", face);
        Assert.Contains("BoldItalic", face);
    }

    [Fact]
    public void AGenericScriptFamilyIsTheSystemsScriptFace()
    {
        if (!Installed("Comic Sans MS")) return;
        using var doc = Load("h2 { font-family: cursive; font-weight: normal }", "<h2>Script heading</h2>");
        Assert.Contains("ComicSans", Face(doc, "Script heading"));
    }

    [Fact]
    public void SlantedTextOfABuiltInFaceIsDrawnInItsItalicProgram()
    {
        if (!Installed("Arial")) return;
        using var doc = Load("", "<p>Upright <i>slanted</i> upright again</p>");
        Assert.Contains("Italic", Face(doc, "slanted"));
        Assert.DoesNotContain("Italic", Face(doc, "upright again"));
    }

    [Fact]
    public void AnEmptyContentStringStillMakesTheClearingBox()
    {
        // each block's floats are cleared by its pseudo-element of `content: ''`: the heading after them starts at the
        // left edge on a line of its own, where it stood in the two fifths of the width the floats left free
        using var doc = Load(".wrap { width: 400px } .wrap:after { content: ''; display: block; clear: both }"
            + ".l { float: left; width: 20%; height: 60px } .r { float: left; width: 40%; height: 60px }",
            "<div class=\"wrap\"><div class=\"l\">1.1</div><div class=\"r\">Answer text</div></div>"
            + "<div class=\"wrap\"><p>Next heading words</p></div>");
        var heading = Fragment(doc, "Next heading words");
        Assert.Equal(Fragment(doc, "1.1").Rectangle!.LLX, heading.Rectangle!.LLX, 1);
        Assert.True(Baseline(doc, "1.1") - Baseline(doc, "Next heading words") >= 60 * PxPt - 1, "the heading stands below the floats");
    }

    [Fact]
    public void HeadingCellsWrittenStraightIntoTheRowGroupAreARow()
    {
        using var doc = Load("table { width: 400px }",
            "<table><thead><th>Head one</th><th>Head two</th></thead><tbody><tr><td>cell one</td><td>cell two</td></tr></tbody></table>");
        Assert.Equal(Baseline(doc, "Head one"), Baseline(doc, "Head two"), 1);
        Assert.True(Baseline(doc, "Head one") > Baseline(doc, "cell one") + 5, "the heading row stands over the data row");
        Assert.True(Fragment(doc, "Head two").Rectangle!.LLX > Fragment(doc, "Head one").Rectangle!.URX, "its cells side by side");
    }

    [Fact]
    public void ABlocksFirstLetterRuleSetsTheCaseOfItsFirstLetter()
    {
        using var doc = Load(".cc { text-transform: lowercase } .cc::first-letter { text-transform: uppercase } td span { display: inline-block }",
            "<table><tr><th class=\"cc\">BOAT Mooring RECORDS</th><td><span class=\"cc\">lease</span></td><td><i class=\"cc\">Plain Inline</i></td></tr></table>");
        var absorber = new TextAbsorber();
        doc.Pages[1].Accept(absorber);
        Assert.Contains("Boat mooring records", absorber.Text);
        Assert.Contains("Lease", absorber.Text);
        Assert.Contains("plain inline", absorber.Text);
    }
}
