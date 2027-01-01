using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A run whose character spacing the kerns pull back everywhere but between two of its glyphs: the gap
/// left there is a word gap, and the run's words are found as words.</summary>
public sealed class LoneWordGapSearchTests
{
    private const string Fonts = "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";

    private static string[] Words(string content)
    {
        using var document = new Document(new MemoryStream(RawPage.Build(content, Fonts)));
        var absorber = new TextFragmentAbsorber(@"\S+") { TextSearchOptions = new TextSearchOptions(true) };
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().Select(f => f.Text).ToArray();
    }

    [Fact]
    public void ALoneWideGapInATightRunSeparatesTwoWords()
    {
        // Tc 1.76 at 1 pt (9 pt at the 5.15 scale) opens every pair; the kerns of 1773 thousandths close all but the first.
        var words = Words("BT /F1 1 Tf 1.7609 Tc 5.15 0 0 5.15 72 700 Tm [(/B)1773.8(a)1765.1(l)1773.5(a)1753.5(n)1749.9(c)1771.5(e)] TJ ET");
        Assert.Equal(new[] { "/", "Balance" }, words);
    }

    private static string[] Fragments(string content)
    {
        using var document = new Document(new MemoryStream(RawPage.Build(content, Fonts)));
        var absorber = new TextFragmentAbsorber();
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().Select(f => f.Text).ToArray();
    }

    [Theory]
    [InlineData("BT /F1 10 Tf 25 Tc 1 0 0 1 72 700 Tm (ab) Tj ET")]
    [InlineData("BT /F1 10 Tf 25 Tc 1 0 0 1 72 700 Tm [(a)-20(b)] TJ ET")]
    public void TwoGlyphsSetApartByTheirCharacterSpacingAreOneFragment(string content)
    {
        // A pair of brackets round a formula's argument, a two-character label spread to its column: one wide
        // pair and no tight one beside it - letter-spacing, not a word gap.
        Assert.Equal(new[] { "ab" }, Fragments(content));
    }

    [Fact]
    public void AnEvenlyTrackedWordStaysOneWord()
    {
        var words = Words("BT /F1 1 Tf 0.3 Tc 10 0 0 10 72 700 Tm (TRACKED) Tj ET");
        Assert.Equal(new[] { "TRACKED" }, words);
    }
}
