using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

public class GlyphIndexNamesTests
{
    private static string TextOf(string fontDict, string hex)
    {
        var content = Encoding.ASCII.GetBytes($"BT /F1 12 Tf 72 700 Td <{hex}> Tj ET");
        using var doc = Document.Open(PdfBuilder.BuildWithFontDict(content, fontDict));
        var absorber = new TextAbsorber();
        absorber.Visit(doc.Pages[1]);
        return absorber.Text;
    }

    [Fact]
    public void GlyphsNamedByTheirIndexInTheFaceReadAsTheCharactersTheyShow()
    {
        // Codes are the glyph indices of the face the subset was cut from: 3 the space, 21 "2",
        // 55 "T", 72 "e", 75 "h", 82 "o", 86 "s", 102 the N with a tilde.
        var fontDict = "/Encoding << /BaseEncoding /MacRomanEncoding /Differences "
            + "[3 /G3 21 /G21 55 /G55 72 /G72 75 /G75 82 /G82 86 /G86 102 /G102] >>";

        var text = TextOf(fontDict, "374B52564803156603");

        Assert.Contains("Those 2Ñ", text);
    }

    [Fact]
    public void GlyphsNamedByTheirCharacterCodeKeepThatReading()
    {
        // No name stands below the first character code: /G65 is the code of "A".
        var fontDict = "/Encoding << /Differences [65 /G65 /G66 /G67] >>";

        Assert.Contains("ABC", TextOf(fontDict, "414243"));
    }

    [Fact]
    public void NamesThatAreNotTheirOwnCodesKeepTheCharacterCodeReading()
    {
        // Code 3 shows /G65: the number is not the code, so it is no glyph index of the face.
        var fontDict = "/Encoding << /Differences [3 /G65 /G66] >>";

        Assert.Contains("AB", TextOf(fontDict, "0304"));
    }

    [Fact]
    public void DigitsOfDifferingWidthsAreNotReadAsGlyphIndices()
    {
        // Under the glyph-index reading codes 19 and 20 are "0" and "1", yet one is nearly
        // twice as wide as the other - these are not a face's digits.
        var fontDict = "/FirstChar 3 /Widths [250 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 500 900] "
            + "/Encoding << /Differences [3 /G3 19 /G19 /G20] >>";

        Assert.DoesNotContain("01", TextOf(fontDict, "131403"));
    }

    [Fact]
    public void DigitsOfOneWidthAreReadAsGlyphIndices()
    {
        var fontDict = "/FirstChar 3 /Widths [250 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 507 500] "
            + "/Encoding << /Differences [3 /G3 19 /G19 /G20] >>";

        Assert.Contains("01", TextOf(fontDict, "131403"));
    }
}
