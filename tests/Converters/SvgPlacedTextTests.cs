using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Converters;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>What a drawing written by a program states that one drawn by hand seldom does: a place for every
/// character of a line, and a clip path moved by its own transform.</summary>
public class SvgPlacedTextTests
{
    private static string PageContent(string inside)
    {
        using var doc = SvgToPdfConverter.Convert(Encoding.UTF8.GetBytes(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"400\" height=\"100\">" + inside + "</svg>"));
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

    private static string Shown(string run, double x) =>
        "1 0 0 -1 " + x.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 50 Tm (" + run + ") Tj";

    [Theory]
    [InlineData("<text y=\"50\" font-size=\"10\"><tspan x=\"10 40 70\">ABC</tspan></text>")]
    [InlineData("<text x=\"10 40 70\" y=\"50\" font-size=\"10\">ABC</text>")]
    [InlineData("<text x=\"10,40,70\" y=\"50\" font-size=\"10\"><tspan fill=\"red\">ABC</tspan></text>")]
    public void ACharacterWithAStatedX_StandsAtIt(string text)
    {
        var content = PageContent(text);
        Assert.Contains(Shown("A", 10), content);
        Assert.Contains(Shown("B", 40), content);
        Assert.Contains(Shown("C", 70), content);
    }

    [Fact]
    public void CharactersStatedWhereThePenStands_AreDrawnAsOneRun()
    {
        // An A and a B of the standard sans face are 0.667 of the size wide each.
        var content = PageContent("<text y=\"50\" font-size=\"10\"><tspan x=\"10 16.67 23.34 60\">ABCD</tspan></text>");
        Assert.Contains(Shown("ABC", 10), content);
        Assert.Contains(Shown("D", 60), content);
    }

    [Fact]
    public void TheCharactersPastTheStatedPlaces_FollowTheLastPlacedOne()
    {
        var content = PageContent("<text y=\"50\" font-size=\"10\"><tspan x=\"10 40\">ABC</tspan></text>");
        Assert.Contains(Shown("A", 10), content);
        Assert.Contains(Shown("BC", 40), content);
    }

    [Fact]
    public void ASpaceBetweenPlacedCharacters_DrawsNothing()
    {
        var content = PageContent("<text y=\"50\" font-size=\"10\" xml:space=\"preserve\"><tspan x=\"10 20 60\">A B</tspan></text>");
        Assert.Contains(Shown("A", 10), content);
        Assert.Contains(Shown("B", 60), content);
        Assert.DoesNotContain("( ) Tj", content);
        Assert.DoesNotContain("(A ) Tj", content);
    }

    [Fact]
    public void APlacedCharacterOfAMiddleAnchoredText_IsCentredOnItsOwnPlace()
    {
        var content = PageContent("<text y=\"50\" font-size=\"10\" text-anchor=\"middle\"><tspan x=\"10 40\">AB</tspan></text>");
        var half = "q 1 0 0 1 -3.335 0 cm";
        var first = content.IndexOf(half, System.StringComparison.Ordinal);
        Assert.True(first >= 0, content);
        Assert.True(content.IndexOf(half, first + 1, System.StringComparison.Ordinal) > first, content);
        Assert.Contains(Shown("A", 10), content);
        Assert.Contains(Shown("B", 40), content);
    }

    [Theory]
    [InlineData("<text y=\"50\" font-size=\"10\"><tspan x=\"10\">ABC</tspan></text>", "ABC")]
    [InlineData("<text x=\"10 40 70\" y=\"50\" font-size=\"10\" textLength=\"90\">ABC</text>", "ABC")]
    [InlineData("<text y=\"50\" font-size=\"10\"><tspan x=\"10 40 70 100\">A</tspan><tspan>BCD</tspan></text>", "BCD")]
    public void ATextWithNoPlacesForItsCharacters_KeepsItsRunWhole(string text, string run)
    {
        Assert.Contains("(" + run + ") Tj", PageContent(text));
    }

    [Theory]
    [InlineData("<clipPath id=\"c\" transform=\"translate(100 20)\"><rect width=\"10\" height=\"10\"/></clipPath>", "100 20 m 110 20 l 110 30 l 100 30 l h W n")]
    [InlineData("<clipPath id=\"c\"><rect transform=\"scale(2)\" width=\"10\" height=\"10\"/></clipPath>", "0 0 m 20 0 l 20 20 l 0 20 l h W n")]
    [InlineData("<clipPath id=\"c\" transform=\"translate(100 0)\"><path transform=\"scale(2)\" d=\"M0 0 L10 0 L10 10 Z\"/></clipPath>", "100 0 m 120 0 l 120 20 l h W n")]
    [InlineData("<clipPath id=\"c\" transform=\"matrix(0 1 -1 0 50 0)\"><rect x=\"1\" y=\"2\" width=\"10\" height=\"20\"/></clipPath>", "48 1 m 48 11 l 28 11 l 28 1 l h W n")]
    [InlineData("<clipPath id=\"c\"><rect width=\"10\" height=\"10\"/></clipPath>", "0 0 10 10 re W n")]
    public void AClipPath_ClipsWhereItsOwnAndItsShapesTransformsPutIt(string clip, string path)
    {
        var content = PageContent("<defs>" + clip + "</defs><rect clip-path=\"url(#c)\" width=\"200\" height=\"100\"/>");
        Assert.Contains(path, content);
    }

    private static readonly string[] InstalledSans = { "Arial", "Liberation Sans", "DejaVu Sans", "Helvetica" };

    private const int PrivateUseFirst = 0xE000;
    private const int PrivateUseCount = 0x1900;

    /// <summary>A line of three placed characters in a face the drawing carries as data, the middle one given.</summary>
    private static string PlacedInItsOwnFace(byte[] face, char middle) =>
        "<defs><style type=\"text/css\">@font-face { font-family: \"Carried\"; src: url(data:font/opentype;base64,"
        + System.Convert.ToBase64String(face) + "); }</style></defs>"
        + "<text y=\"50\" font-family=\"Carried\" font-size=\"10\"><tspan x=\"10 40 70\">A" + middle + "B</tspan></text>";

    private static int Shows(string content) => content.Split(new[] { " Tj" }, System.StringSplitOptions.None).Length - 1;

    /// <summary>A program that redraws a document writes each glyph as a private-use character of the face it
    /// carries along, the blank ones too - and those the face has no glyph for. Such a character draws nothing:
    /// the face's missing-glyph box does not stand in its place. A character the face has is drawn as ever.</summary>
    [Fact]
    public void APlacedPrivateUseCharacterItsFaceHasNoGlyphFor_DrawsNothing()
    {
        var face = InstalledSans.Select(name => Aspose.Pdf.Text.FontRepository.TryFindFont(name)?.SourceFontData?.TtfData).FirstOrDefault(data => data is not null);
        if (face is null) return;
        var glyphs = new Aspose.Pdf.Text.GlyphOutlineParser(face);
        var lacking = (char)Enumerable.Range(PrivateUseFirst, PrivateUseCount).First(cp => glyphs.GlyphIdOrLookAlike(cp) == 0);
        Assert.Equal(2, Shows(PageContent(PlacedInItsOwnFace(face, lacking))));
        Assert.Equal(3, Shows(PageContent(PlacedInItsOwnFace(face, 'C'))));
    }
}
