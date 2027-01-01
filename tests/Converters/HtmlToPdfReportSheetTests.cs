using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A plain report page whose sheet sets its text in columns, quotes in italics, a listing on a grey band and
/// its tables in a face of their own: the page keeps every rule of its sheet.</summary>
public class HtmlToPdfReportSheetTests
{
    private const string Paragraph = "The library opened on 302 days in 2025, eleven more than the year before, and for the "
        + "first time kept the reading room open until nine in the evening from Monday to Thursday.";

    private static Document Load(string html, bool sheetPageRule)
    {
        var options = new HtmlLoadOptions { IsPriorityCssPageRule = sheetPageRule };
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), options);
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static string Page(string css, string body) => "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>"
        + "body { font-family: Georgia, \"Times New Roman\", serif; font-size: 12.5px; }" + css
        + "</style></head><body>" + body + "</body></html>";

    private static TextFragment Fragment(Document doc, string text)
    {
        var absorber = new TextFragmentAbsorber(text);
        doc.Pages.Accept(absorber);
        return absorber.TextFragments!.Cast<TextFragment>().First();
    }

    private static string[] Operators(Document doc)
        => doc.Pages.Cast<Page>().SelectMany(p => p.Contents.Cast<Operator>()).Select(o => o.ToString()!.Trim()).ToArray();

    /// <summary>Whether a colour operator (`rg` fill, `RG` stroke) sets this colour, however its numbers are written.</summary>
    private static bool SetsColour(Document doc, string op, double r, double g, double b)
        => Operators(doc).Any(o => o.Split(' ') is [var rs, var gs, var bs, var name] && name == op
            && Near(rs, r) && Near(gs, g) && Near(bs, b));

    private static bool Near(string value, double expected)
        => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            && System.Math.Abs(v - expected) < 0.005;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AColumnsRuleLeavesTheRestOfTheSheetStanding(bool sheetPageRule)
    {
        // `column-count` took a page whose columns are followed by more than paragraphs off the flow that reads its
        // sheet: the body's 12.5 px came out 11 pt and the cells' rules were not drawn
        using var doc = Load(Page(".columns { column-count: 2; column-gap: 24px; } td { border-bottom: 1px solid #ff0000; }",
            "<div class=\"columns\"><p>" + Paragraph + "</p></div><div class=\"figures\"><table><tr><td>Visits</td><td>71,305</td></tr></table></div>"),
            sheetPageRule);
        Assert.InRange(Fragment(doc, "The library opened").TextState!.FontSize, 9.3, 9.5);
        Assert.True(SetsColour(doc, "RG", 1, 0, 0) || SetsColour(doc, "rg", 1, 0, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APreRuleBackgroundIsPaintedUnderTheListing(bool sheetPageRule)
    {
        using var doc = Load(Page("pre { font-family: \"Courier New\", monospace; font-size: 11px; background: #00ff00; padding: 8px 10px; }",
            "<p>" + Paragraph + "</p><pre>record  2025-04417\ntitle   The Salt Road</pre>"), sheetPageRule);
        Assert.True(SetsColour(doc, "rg", 0, 1, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATableRuleFacesItsCells(bool sheetPageRule)
    {
        using var doc = Load(Page("table { border-collapse: collapse; font-family: Arial, Helvetica, sans-serif; font-size: 11.5px; }",
            "<p>" + Paragraph + "</p><table><tr><th>Measure</th><th>2025</th></tr><tr><td>Visits</td><td>71,305</td></tr></table>"),
            sheetPageRule);
        var cell = Fragment(doc, "Visits").TextState!.Font!.FontName;
        Assert.DoesNotContain("Georgia", cell);
        Assert.DoesNotContain("Times", cell);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuoteTheSheetSlantsDrawsInTheItalicOfItsFace(bool sheetPageRule)
    {
        using var doc = Load(Page("blockquote { font-style: italic; }",
            "<p>" + Paragraph + "</p><blockquote>\"I come for the quiet.\"</blockquote>"), sheetPageRule);
        var prose = Fragment(doc, "The library opened").TextState!.Font!.FontName;
        // (only where the body's face and its italic are installed: elsewhere the page draws in a fallback face)
        if (!prose.Contains("Georgia")) return;
        Assert.Contains("Italic", Fragment(doc, "I come for the quiet").TextState!.Font!.FontName);
    }

    [Fact]
    public void APagesOwnPageRuleKeepsItsSheetAndItsBodysMargin()
    {
        // under the page's own `@page` margins the page was laid out as if the caller had set them: a calendar built of
        // classed cells lost their backgrounds, their spans' size and colour, and the body's margin inside the page box
        using var doc = Load("<!DOCTYPE html><html><head><style>@page { size: A4; margin: 72pt 90pt; }"
            + "body { font-family: Arial, Helvetica, sans-serif; margin: 28px; }"
            + "table.month { border-collapse: collapse; font-size: 12px; } td.weekend { border: 1px solid #dadce0; background: #ff0000; }"
            + "span.week { color: #00ff00; font-size: 10px; }</style></head><body><h1>First quarter</h1>"
            + "<table class=\"month\" cellpadding=\"4\" cellspacing=\"0\"><tr><th>Mon</th><th>Sat</th></tr>"
            + "<tr><td class=\"day\"><b>4</b><span class=\"week\"> week 1</span></td><td class=\"weekend\"><b>9</b></td></tr></table></body></html>", true);
        Assert.True(SetsColour(doc, "rg", 1, 0, 0));
        var week = Fragment(doc, "week 1");
        Assert.InRange(week.TextState!.FontSize, 7.4, 7.6);
        Assert.True(SetsColour(doc, "rg", 0, 1, 0));
        Assert.InRange(Fragment(doc, "First quarter").Position!.XIndent, 110.5, 111.5);
    }
}
