using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>Rules of a sheet that reach their element: a link's ink within its sentence, a case transform, an alignment
/// marked important, a class's cell padding, and the rules a sheet draws under the rows or round the cells of a grid.</summary>
public class HtmlToPdfSheetRuleReachTests
{
    private static Document Load(string sheet, string body)
    {
        var html = "<!DOCTYPE html><html><head><style>" + sheet + "</style></head><body>" + body + "</body></html>";
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static TextFragment Fragment(Document doc, string text)
    {
        var absorber = new TextFragmentAbsorber(text);
        doc.Pages.Accept(absorber);
        return absorber.TextFragments!.Cast<TextFragment>().First();
    }

    private static bool SetsColour(Page page, string op, int r, int g, int b)
        => page.Contents.Cast<Operator>().Select(o => o.ToString()!.Trim().Split(' '))
            .Any(o => o is [var rs, var gs, var bs, var name] && name == op && Near(rs, r) && Near(gs, g) && Near(bs, b));

    private static bool Near(string value, int channel)
        => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && System.Math.Abs(v - channel / 255.0) < 0.005;

    [Fact]
    public void ALinkTheSheetColoursStaysInItsSentence()
    {
        using var doc = Load("a { color: #013f78 }", "<p>Words before <a href=\"https://example.org/\">the link</a> and after.</p>");
        var before = Fragment(doc, "Words before");
        var link = Fragment(doc, "the link");
        var after = Fragment(doc, "and after");
        Assert.Equal(before.Position!.YIndent, link.Position!.YIndent, 1);
        Assert.Equal(before.Position.YIndent, after.Position!.YIndent, 1);
        Assert.True(link.Rectangle!.LLX > before.Rectangle!.URX && after.Rectangle!.LLX > link.Rectangle.URX);
        Assert.True(SetsColour(doc.Pages[1], "rg", 0x01, 0x3f, 0x78), "the link is in the sheet's ink");
    }

    [Theory]
    [InlineData("uppercase", "AMBER BASALT")]
    [InlineData("capitalize", "Amber Basalt")]
    [InlineData("uppercase !important", "AMBER BASALT")]
    public void ATextTransformReachesItsTextBesideALayoutRule(string transform, string drawn)
    {
        using var doc = Load(".side { float: left; width: 30% } .head { text-transform: " + transform + " }",
            "<div class=\"side\">Side</div><p class=\"head\">amber basalt</p>");
        var absorber = new TextAbsorber();
        doc.Pages.Accept(absorber);
        Assert.Contains(drawn, absorber.Text);
    }

    private const string SmallGridSheet = "table { border-collapse: collapse } td { border: 1px solid black } .t { font-size: 8pt; width: 100% }";

    private static string TwoRows(string cell)
        => "<table class=\"t\"><tr><td " + cell + ">Alpha</td></tr><tr><td " + cell + ">Beta</td></tr></table>";

    [Fact]
    public void AnImportantAlignmentOfACellsClassAligns()
    {
        using var left = Load(SmallGridSheet + " .c { text-align: left }", TwoRows("class=\"c\""));
        using var plain = Load(SmallGridSheet + " .c { text-align: center }", TwoRows("class=\"c\""));
        using var important = Load(SmallGridSheet + " .c { text-align: center !important }", TwoRows("class=\"c\""));
        Assert.Equal(Fragment(plain, "Alpha").Rectangle!.LLX, Fragment(important, "Alpha").Rectangle!.LLX, 1);
        Assert.True(Fragment(important, "Alpha").Rectangle!.LLX > Fragment(left, "Alpha").Rectangle!.LLX + 50);
    }

    [Fact]
    public void ACellClassesPaddingReplacesTheGridsOwn()
    {
        static double Pitch(Document doc) => Fragment(doc, "Alpha").Position!.YIndent - Fragment(doc, "Beta").Position!.YIndent;
        using var byClass = Load(SmallGridSheet + " .c { padding: 4px }", TwoRows("class=\"c\""));
        using var byTag = Load(SmallGridSheet + " td { padding: 4px }", TwoRows(""));
        Assert.Equal(Pitch(byTag), Pitch(byClass), 1);
    }

    [Theory]
    [InlineData("border-bottom: 1pt solid #013f78")]
    [InlineData("border-bottom-color: rgb(1, 63, 120); border-bottom-style: solid; border-bottom-width: 1pt")]
    public void ASheetThatRulesItsRowsKeepsTheGridThatDrawsThem(string headRule)
    {
        var sheet = "table { width: 100%; border-collapse: collapse } thead { display: table-header-group } tbody { orphans: 3; widows: 3 } "
            + "thead tr { " + headRule + " } td { text-align: right; padding: 3pt } td:first-child { text-align: left }";
        using var doc = Load(sheet, "<p>Before</p><table><thead><tr><td>Name</td><td>Amount</td></tr></thead>"
            + "<tbody><tr><td>Alpha</td><td>123</td></tr></tbody></table>");
        Assert.True(SetsColour(doc.Pages[1], "RG", 0x01, 0x3f, 0x78), "the head row is ruled");
        Assert.Equal(Fragment(doc, "Amount").Rectangle!.URX, Fragment(doc, "123").Rectangle!.URX, 0);
        Assert.True(Fragment(doc, "123").Rectangle!.URX > doc.Pages[1].Rect!.Width / 2, "the grid spans the page's content");
    }

    private const string FiguresSheet = "table { width: 100%; border-collapse: collapse } thead tr { border-bottom: 1pt solid black } "
        + "td { text-align: right; padding: 3pt } td:first-child { text-align: left } span[prefix] { float: left } .gone { visibility: hidden }";

    private static string Figures(string cell)
        => "<p>Before</p><table><thead><tr><td>Name</td><td>Amount</td></tr></thead><tbody><tr><td>Alpha</td><td>" + cell
            + "</td></tr><tr><td>Beta</td><td>99%</td></tr></tbody></table>";

    [Fact]
    public void ASpanTheSheetFloatsLeftStandsAtItsCellsLeftEdge()
    {
        using var doc = Load(FiguresSheet, Figures("<span prefix=\"\">$</span>1,234"));
        var sign = Fragment(doc, "$");
        var figure = Fragment(doc, "1,234");
        Assert.Equal(Fragment(doc, "99%").Rectangle!.URX, figure.Rectangle!.URX, 0);
        Assert.True(sign.Rectangle!.URX < Fragment(doc, "Amount").Rectangle!.LLX, "the sign is at its cell's left edge");
        Assert.Equal(sign.Position!.YIndent, figure.Position!.YIndent, 1);
    }

    [Fact]
    public void TextHiddenInPlaceKeepsItsWidthOnTheLine()
    {
        using var doc = Load(FiguresSheet, Figures("12<span class=\"gone\">%</span>"));
        var text = new TextAbsorber();
        doc.Pages.Accept(text);
        Assert.DoesNotContain("12%", text.Text);
        Assert.Equal(Fragment(doc, "99").Rectangle!.URX, Fragment(doc, "12").Rectangle!.URX, 0);
    }

    [Fact]
    public void ARowClassesPlaceRuleStylesTheCellAtThatPlace()
    {
        using var doc = Load(FiguresSheet + " tr.item td:first-child { font-weight: bold }",
            "<p>Before</p><table><thead><tr><td>Name</td><td>Amount</td></tr></thead><tbody>"
            + "<tr class=\"item\"><td>Alpha</td><td>123</td></tr><tr><td>Beta</td><td>456</td></tr></tbody></table>");
        Assert.Contains("Bold", Fragment(doc, "Alpha").TextState!.Font!.FontName);
        Assert.DoesNotContain("Bold", Fragment(doc, "123").TextState!.Font!.FontName);
        Assert.DoesNotContain("Bold", Fragment(doc, "Beta").TextState!.Font!.FontName);
    }
}
