using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>An inline drawing as a viewer written in script leaves it on the page: its pictures and its faces
/// carried inside it as data, and a drawing the size of the page itself.</summary>
public class HtmlToPdfInlineSvgPayloadTests
{
    private const int NoiseSide = 32;
    private const string FaceName = "CarriedFace";
    private static readonly string[] InstalledSans = { "Arial", "Liberation Sans", "DejaVu Sans" };

    private static Document Load(string html, bool itsOwnPageRule = false)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions { IsPriorityCssPageRule = itsOwnPageRule });
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static string DrawingContent(Document doc) =>
        Encoding.ASCII.GetString(Assert.Single(doc.Pages[1].Resources.Forms).DecodedBytes);

    /// <summary>A picture no compression shortens, so its data is long enough to be kept aside of the markup.</summary>
    private static string NoisePng()
    {
        var pixels = new byte[NoiseSide * NoiseSide * 3];
        uint state = 1;
        for (var i = 0; i < pixels.Length; i++)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            pixels[i] = (byte)(state >> 24);
        }
        return System.Convert.ToBase64String(Aspose.Pdf.IO.PngEncoder.Encode(pixels, NoiseSide, NoiseSide));
    }

    [Fact]
    public void APictureCarriedAsLongDataInAnInlineDrawing_IsDrawn()
    {
        using var doc = Load("<html><body><p>before</p><svg width=\"200\" height=\"100\">"
            + "<image width=\"64\" height=\"64\" href=\"data:image/png;base64," + NoisePng() + "\"/></svg></body></html>");
        Assert.Contains(" Do", DrawingContent(doc));
    }

    [Fact]
    public void AFaceCarriedAsDataInAnInlineDrawingsOwnSheet_DrawsTheDrawingsText()
    {
        var face = InstalledSans.Select(name => Aspose.Pdf.Text.FontRepository.TryFindFont(name)?.SourceFontData?.TtfData).FirstOrDefault(data => data is not null);
        if (face is null) return;
        using var doc = Load("<html><body><p>before</p><svg width=\"200\" height=\"100\"><defs><style type=\"text/css\">"
            + "@font-face { font-family: \"" + FaceName + "\"; src: url(data:font/opentype;base64," + System.Convert.ToBase64String(face) + "); }"
            + "</style></defs><text x=\"10\" y=\"50\" font-family=\"" + FaceName + "\" font-size=\"20\">Carried</text></svg></body></html>");
        var content = DrawingContent(doc);
        Assert.Contains("/C0_0 20 Tf", content);
        Assert.DoesNotContain("/F1 20 Tf", content);
    }

    [Theory]
    [InlineData("793.3333333333333", "1122.6666666666665", "595pt 842pt")]
    [InlineData("793.33", "1122.67", "595pt 842pt")]
    [InlineData("1122.52", "793.7066666666667", "841.89pt 595.28pt")]
    public void ADrawingTheSizeOfItsPage_StaysADrawingOnThatPage(string width, string height, string page)
    {
        using var doc = Load("<html><head><style>@page { size: " + page + "; margin: 0 } body { margin: 0 } svg { display: block }</style></head><body>"
            + "<svg width=\"" + width + "px\" height=\"" + height + "px\"><text x=\"100\" y=\"100\" font-size=\"20\">Whole page</text></svg></body></html>", itsOwnPageRule: true);
        Assert.Equal(1, doc.Pages.Count);
        Assert.Equal(System.Math.Round(double.Parse(width, System.Globalization.CultureInfo.InvariantCulture) * 0.75), System.Math.Round(doc.Pages[1].Rect.Width));
        Assert.Contains("(Whole page) Tj", DrawingContent(doc));
        Assert.Equal(0, doc.Pages[1].Resources.Images.Count);
    }

    [Fact]
    public void TwoDrawingsEachTheSizeOfThePage_AreTwoPagesOfDrawings()
    {
        const string sheet = "<div class=\"sheet\"><svg width=\"793.3333333333333px\" height=\"1122.6666666666665px\"><text x=\"100\" y=\"100\" font-size=\"20\">Whole page</text></svg></div>";
        using var doc = Load("<html><head><style>@page { size: 595pt 842pt; margin: 0 } body { margin: 0 } svg { display: block } "
            + ".sheet { page-break-after: always } .sheet:last-child { page-break-after: auto }</style></head><body>" + sheet + sheet + "</body></html>", itsOwnPageRule: true);
        Assert.Equal(2, doc.Pages.Count);
        foreach (var page in doc.Pages)
        {
            Assert.Single(page.Resources.Forms);
            Assert.Equal(0, page.Resources.Images.Count);
        }
    }
}
