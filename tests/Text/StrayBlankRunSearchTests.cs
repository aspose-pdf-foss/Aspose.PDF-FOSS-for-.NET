using System.IO;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A line whose face changes part-way, set by a producer that draws a stray space at the text origin
/// each time it changes face: the stray space is no part of the line, and a phrase is found across the change.</summary>
public sealed class StrayBlankRunSearchTests
{
    private const string Fonts =
        "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> " +
        "/F2 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Oblique /Encoding /WinAnsiEncoding >> >> >>";

    private static int Hits(string content, string phrase)
    {
        using var document = new Document(new MemoryStream(RawPage.Build(content, Fonts)));
        var absorber = new TextFragmentAbsorber(phrase);
        document.Pages.Accept(absorber);
        return absorber.TextFragments.Count;
    }

    /// <summary>The line "as told in the first Book of Tides (Bergen," in three runs, a blank run between each pair.</summary>
    private static string Line(string between) =>
        "BT /F1 10 Tf 1 0 0 1 72 531 Tm (as told in the first ) Tj ET\n" + between +
        "BT /F2 10 Tf 1 0 0 1 156 531 Tm (Book of Tides) Tj ET\n" + between +
        "BT /F1 10 Tf 1 0 0 1 220.5 531 Tm ( \\(Bergen,) Tj ET\n";

    [Fact]
    public void APhraseIsFoundAcrossAStraySpaceDrawnElsewhere()
    {
        var content = Line("BT /F1 10 Tf 1 0 0 1 0 784 Tm ( ) Tj ET\n");
        Assert.Equal(1, Hits(content, "as told in the first Book of Tides (Bergen,"));
        Assert.Equal(1, Hits(content, "Book of Tides"));
    }

    [Fact]
    public void ABlankRunOnTheLineItselfStaysPartOfIt()
    {
        // (a space drawn between the two words, on their baseline, is the line's own gap)
        var content = "BT /F1 10 Tf 1 0 0 1 72 531 Tm (alpha) Tj ET\nBT /F1 10 Tf 1 0 0 1 98 531 Tm ( ) Tj ET\nBT /F1 10 Tf 1 0 0 1 101 531 Tm (beta) Tj ET\n";
        Assert.Equal(1, Hits(content, "alpha beta"));
    }
}
