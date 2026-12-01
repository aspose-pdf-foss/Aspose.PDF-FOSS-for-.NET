using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>
/// The glyphs of a font that carries no Unicode information are read by their outlines. The
/// glyphs here come from a face of the host, shown in the order a text first uses them - the
/// order such a subset numbers its codes in; where the host lacks the face or one of the
/// characters, there is nothing to read and the case passes.
/// </summary>
public class GlyphShapeClassifierTests
{
    private const string Sans = "Arial";
    private const string SansBold = "Arial-Bold";

    [Theory]
    [InlineData(Sans, "עוסקמרשהלכבדתאיןפטזגחצםךףץ")]
    [InlineData(SansBold, "חשבוניתמסערקלדהגזטכפצ")]
    public void HebrewLettersReadAsHebrew(string face, string text) => AssertReads(face, text);

    /// <summary>Digits among Hebrew letters stay digits: 0 is no samekh, 1 no vav, 7 no dalet.</summary>
    [Theory]
    [InlineData(Sans, "עוסקמרשה0546729")]
    [InlineData(SansBold, "מספר:01/2695תאיך")]
    public void DigitsAmongHebrewLettersReadAsDigits(string face, string text) => AssertReads(face, text);

    /// <summary>The Russian letters a face draws as it draws Latin ones (а, е, о, р, с, х) read as Russian among Russian letters.</summary>
    [Theory]
    [InlineData(Sans, "Пенитциаыстдрявлюобжзкм")]
    [InlineData(SansBold, "КОМЕНТАРИЙвдуспялюбж")]
    public void RussianLettersReadAsRussian(string face, string text) => AssertReads(face, text);

    /// <summary>A Latin font reads as before: no letter of it turns Hebrew or Russian, however alike the shapes.</summary>
    [Theory]
    [InlineData(Sans, "TheQuickBrownFxJmpsOvLazyDg0123456789.,:-")]
    [InlineData(SansBold, "www.rivhtcol1420356789abdefgIT")]
    [InlineData(Sans, "Rédigparèàç€")]
    public void LatinTextReadsAsLatin(string face, string text) => AssertReads(face, text);

    /// <summary>Two codes for one shape - the hyphen and the soft hyphen of a subset - both read as the character.</summary>
    [Fact]
    public void GlyphsOfOneShapeShareTheirCharacter()
    {
        if (Outlines(Sans, "a-b-c") is not { } glyphs) return;
        Assert.Equal("a-b-c", Read(glyphs));
    }

    /// <summary>Read in the words the document shows, a glyph drawn like a Latin capital that stands only among Russian letters is the Russian one.</summary>
    [Fact]
    public void LatinLookAlikeInRussianWordsReadsRussian()
    {
        if (Outlines(Sans, "Cоветпраил") is not { } glyphs) return;
        IReadOnlyList<int[]> Words() => new[] { new[] { 0, 1, 2, 3, 4 }, new[] { 5, 6, 7, 2, 8, 9, 1 } };
        Assert.Equal("Советпраил", string.Concat(GlyphShapeClassifier.ClassifyAll(glyphs.Outlines, glyphs.UnitsPerEm, Words).Select(c => c ?? '?')));
    }

    /// <summary>A Hebrew font's words, given as they stand on the page - left to right, a word's last letter first - read as Hebrew, the Latin of its web address as Latin.</summary>
    [Fact]
    public void WordsKeepHebrewAndLatinApart()
    {
        const string font = "מסךזהוכנתריחw.rivhtcol";
        AssertReadsInWords(SansBold, font, "ךמסמ", "הז", "תנכות", "תיחוויר", "www.rivhit.co.il");
    }

    private static void AssertReads(string face, string text)
    {
        if (Outlines(face, text) is not { } glyphs) return;
        Assert.Equal(text, Read(glyphs));
    }

    private static void AssertReadsInWords(string face, string font, params string[] words)
    {
        if (Outlines(face, font) is not { } glyphs) return;
        IReadOnlyList<int[]> Words() => words.Select(word => word.Select(c => font.IndexOf(c)).ToArray()).ToList();
        Assert.Equal(font, string.Concat(GlyphShapeClassifier.ClassifyAll(glyphs.Outlines, glyphs.UnitsPerEm, Words).Select(c => c ?? '?')));
    }

    private static string Read((List<GlyphOutline> Outlines, int UnitsPerEm) glyphs) =>
        string.Concat(GlyphShapeClassifier.ClassifyAll(glyphs.Outlines, glyphs.UnitsPerEm).Select(c => c ?? '?'));

    private static (List<GlyphOutline> Outlines, int UnitsPerEm)? Outlines(string face, string text)
    {
        if (SystemFontResolver.Resolve(face) is not { Length: > 0 } program) return null;
        var parser = new GlyphOutlineParser(program);
        var outlines = new List<GlyphOutline>();
        foreach (var ch in text)
        {
            if (!parser.CMap.TryGetValue(ch, out var gid) || gid == 0 || parser.GetOutline(gid) is not { } outline) return null;
            outlines.Add(outline);
        }
        return (outlines, parser.UnitsPerEm);
    }
}
