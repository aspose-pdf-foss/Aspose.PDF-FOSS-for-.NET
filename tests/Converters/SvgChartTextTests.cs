using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Converters;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>What a chart library's SVG draws with: labels of several tspans, colours that state their own alpha.</summary>
public class SvgChartTextTests
{
    private static Document Reopened(string svg)
    {
        using var doc = SvgToPdfConverter.Convert(Encoding.UTF8.GetBytes(svg));
        var saved = new MemoryStream();
        doc.Save(saved);
        return new Document(new MemoryStream(saved.ToArray()));
    }

    private static string PageContent(string svg)
    {
        using var doc = SvgToPdfConverter.Convert(Encoding.UTF8.GetBytes(svg));
        var page = doc.Pages[1];
        var reader = page.Reader;
        var contents = reader.Resolve(page.Dict.Get("Contents"));
        var text = new StringBuilder();
        if (contents is Core.PdfStream s) text.Append(Compat.Latin1.GetString(reader.DecodeStream(s)));
        else if (contents is Core.PdfArray parts)
            foreach (var part in parts)
                if (reader.ResolveStream(part) is { } ps) text.Append(Compat.Latin1.GetString(reader.DecodeStream(ps)));
        return text.ToString();
    }

    private static Rectangle Found(Document doc, string phrase)
    {
        var absorber = new TextFragmentAbsorber(phrase);
        doc.Pages[1].Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().First().Rectangle!;
    }

    [Fact]
    public void AMiddleAnchoredTextOfTwoRuns_IsCentredAsOneLine_TheSecondRunAfterTheFirst()
    {
        using var doc = Reopened("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"400\" height=\"100\">"
            + "<text x=\"200\" y=\"50\" text-anchor=\"middle\" font-size=\"12\"><tspan>Source: </tspan><tspan dx=\"0\">netmarketshare.com</tspan></text></svg>");
        var source = Found(doc, "Source:");
        var site = Found(doc, "netmarketshare.com");
        Assert.True(site.LLX > source.URX, $"the second run {site} does not follow the first {source}");
        var centre = (source.LLX + site.URX) / 2;
        var middle = (doc.Pages[1].Rect.LLX + doc.Pages[1].Rect.URX) / 2;
        Assert.True(System.Math.Abs(centre - middle) < 4, $"the line {source.LLX}..{site.URX} is not centred on {middle}");
    }

    [Theory]
    [InlineData("<text x=\"5\" y=\"0.8em\" font-size=\"10\">Em</text>", "<text x=\"5\" y=\"8\" font-size=\"10\">Em</text>")]
    [InlineData("<text x=\"5\" y=\"20\" font-size=\"10\"><tspan dy=\"1.5em\" dx=\"2em\">Em</tspan></text>", "<text x=\"5\" y=\"20\" font-size=\"10\"><tspan dy=\"15\" dx=\"20\">Em</tspan></text>")]
    [InlineData("<text x=\"5\" y=\"20\" font-size=\"10\"><tspan font-size=\"30\" dy=\"1em\">Em</tspan></text>", "<text x=\"5\" y=\"20\" font-size=\"10\"><tspan font-size=\"30\" dy=\"30\">Em</tspan></text>")]
    [InlineData("<text x=\"5\" y=\"2ex\" style=\"font-size: 20px\">Em</text>", "<text x=\"5\" y=\"20\" style=\"font-size: 20px\">Em</text>")]
    [InlineData("<g font-size=\"8\"><text x=\"1em\" y=\"3em\">Em</text></g>", "<g font-size=\"8\"><text x=\"8\" y=\"24\">Em</text></g>")]
    public void ATextPositionInEms_IsThatManyOfTheTextsOwnFontSize(string inEms, string inPixels)
    {
        const string open = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"300\" height=\"100\">";
        using var ems = Reopened(open + inEms + "</svg>");
        using var pixels = Reopened(open + inPixels + "</svg>");
        var (a, b) = (Found(ems, "Em"), Found(pixels, "Em"));
        Assert.Equal(b.LLX, a.LLX, 2);
        Assert.Equal(b.LLY, a.LLY, 2);
    }

    [Fact]
    public void ASpaceThatOpensATspan_IsKept_TheTextsOwnEndsAreTrimmed()
    {
        var content = PageContent("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"300\" height=\"100\">"
            + "<text x=\"5\" y=\"16\">  <tspan>MSIE 6.0:</tspan><tspan> 1.06%</tspan>  </text></svg>");
        Assert.Contains("(MSIE 6.0:) Tj", content);
        Assert.Contains("( 1.06%) Tj", content);
    }

    [Fact]
    public void AStrokeWhoseColourStatesAnAlpha_IsDrawnThatTransparent()
    {
        const string Opaque = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"100\">"
            + "<path d=\"M 10 50 L 90 50\" fill=\"none\" stroke=\"rgb(192,192,192)\" stroke-width=\"20\"/></svg>";
        Assert.DoesNotContain(" gs", PageContent(Opaque));
        Assert.Contains(" gs", PageContent(Opaque.Replace("rgb(192,192,192)", "rgba(192,192,192,0.0001)")));
        Assert.Contains(" gs", PageContent(Opaque.Replace("rgb(192,192,192)", "#c0c0c040")));
    }
}
