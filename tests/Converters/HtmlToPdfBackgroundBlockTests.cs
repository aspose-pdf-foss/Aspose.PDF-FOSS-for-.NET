using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A small page with a coloured background block and a heading in a web font the converter cannot fetch.</summary>
public class HtmlToPdfBackgroundBlockTests
{
    private static Document Load(string html)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static string Page(string css) => "<!DOCTYPE html><html><head><style>" + css
        + ".box { background-color: yellow; padding: 10px; }"
        + "</style></head><body><h1>Quarterly report</h1>"
        + "<div class=\"box\">Highlighted block of text.</div></body></html>";

    private const string WebFontHeading =
        "@font-face { font-family: 'Open Sans'; src: url('https://fonts.example.invalid/OpenSans-Regular.woff2') format('woff2'); }"
        + "h1 { font-family: 'Open Sans', sans-serif; }";

    private static string HeadingFont(Document doc)
    {
        var absorber = new TextFragmentAbsorber("Quarterly report");
        doc.Pages[1].Accept(absorber);
        var heading = Assert.Single(absorber.TextFragments!.Cast<TextFragment>());
        return heading.TextState!.Font!.FontName;
    }

    [Fact]
    public void TheSmallPageStaysOnOnePage()
    {
        using var doc = Load(Page(WebFontHeading));
        Assert.Equal(1, doc.Pages.Count);
    }

    [Fact]
    public void TheBlocksYellowBackgroundIsPainted()
    {
        using var doc = Load(Page(WebFontHeading));
        var ops = doc.Pages[1].Contents.Cast<Operator>().Select(o => o.ToString()!.Trim()).ToList();
        Assert.Contains(ops, o => o is "1 1 0 rg");
    }

    [Theory]
    [InlineData(WebFontHeading)]
    [InlineData("h1 { font-family: 'Open Sans', sans-serif; }")]
    [InlineData("h1 { font-family: \"Open Sans\", Arial, sans-serif; }")]
    public void AHeadingWhoseFirstFaceIsMissingDrawsInTheNextFaceOfItsStack(string css)
    {
        using var doc = Load(Page(css));
        var name = HeadingFont(doc);
        Assert.True(name.Contains("Arial") || name.Contains("Helvetica"), name);
    }

    [Theory]
    [InlineData("h1 { font-family: sans-serif; }")]
    [InlineData("h1 { font-family: Arial; }")]
    [InlineData("h1 { font-family: Helvetica, serif; }")]
    public void AHeadingInAnInstalledOrGenericSansFaceStillDrawsInIt(string css)
    {
        using var doc = Load(Page(css));
        var name = HeadingFont(doc);
        Assert.True(name.Contains("Arial") || name.Contains("Helvetica"), name);
    }

    [Fact]
    public void AFullyQuotedFamilyWithCommasIsStillOneName()
    {
        // One literal name, not a stack: the fallback does not split it into a resolvable ARIAL.
        using var doc = Load(Page("h1 { font-family: \"ARIAL,HELVETICA,SANS-SERIFF\"; }"));
        Assert.Contains("SANS-SERIFF", HeadingFont(doc));
    }
}
