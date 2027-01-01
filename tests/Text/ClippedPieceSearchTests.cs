using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A page set in clipped column pieces: each piece draws its part of every line, and the glyph that
/// straddles a column's edge is drawn in both pieces, each copy clipped to its side. A line reads across the
/// pieces, its straddling glyph once.</summary>
public sealed class ClippedPieceSearchTests
{
    private const string Fonts = "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";

    // Helvetica 10: "Societ" is 27.23 wide, "e" 5.56 - the column edge at 102 cuts the "e" that starts at 99.23.
    private const string EdgeGlyphX = "99.23", AfterEdgeGlyphX = "104.79";

    private static string Piece(string clip, string lines) => "q " + clip + " re W n\n" + lines + "Q\n";

    private static string Page() =>
        // the first column: both lines' left parts, each closing with the clipped copy of its edge glyph
        Piece("72 500 30 60",
            "BT /F1 10 Tf 1 0 0 1 72 540 Tm (Societ) Tj ET\nBT /F1 10 Tf 1 0 0 1 " + EdgeGlyphX + " 540 Tm (e) Tj ET\n" +
            "BT /F1 10 Tf 1 0 0 1 72 520 Tm (London) Tj ET\n") +
        // the second column: the other copy of the edge glyph, then the rest of the line
        Piece("102 500 200 60",
            "BT /F1 10 Tf 1 0 0 1 " + EdgeGlyphX + " 540 Tm (e) Tj ET\nBT /F1 10 Tf 1 0 0 1 " + AfterEdgeGlyphX + " 540 Tm ( Florales Limited) Tj ET\n" +
            "BT /F1 10 Tf 1 0 0 1 110 520 Tm (Bridge) Tj ET\n");

    private static TextFragmentCollection Found(string pattern)
    {
        var document = new Document(new MemoryStream(RawPage.Build(Page(), Fonts)));
        var absorber = new TextFragmentAbsorber(pattern) { TextSearchOptions = new TextSearchOptions(true) };
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments;
    }

    [Fact]
    public void ALineReadsAcrossThePiecesWithItsEdgeGlyphOnce()
    {
        var hit = Assert.Single(Found(@"Societe\s+Florales").Cast<TextFragment>());
        Assert.Equal("Societe Florales", hit.Text);
        Assert.Equal(72, hit.Rectangle!.LLX, 0);
        Assert.InRange(hit.Rectangle.LLY, 530, 541);
        Assert.Empty(Found("Societee"));
    }

    [Fact]
    public void TheOtherLinesOfThePiecesStayWhereTheyAre()
    {
        Assert.Single(Found("London").Cast<TextFragment>());
        Assert.Single(Found("Bridge").Cast<TextFragment>());
        Assert.Empty(Found(@"London\s*Florales"));
    }

    /// <summary>The Helvetica advance of the letters of "women", in thousandths of an em.</summary>
    private static double HelveticaWidth(char glyph) => glyph switch { 'w' => 722, 'm' => 833, _ => 556 };

    /// <summary>Two lines drawn glyph by glyph, then the whole page drawn again over itself.</summary>
    private static string DrawnTwiceGlyphByGlyph()
    {
        var page = new System.Text.StringBuilder();
        for (var pass = 0; pass < 2; pass++)
            foreach (var (word, y) in new[] { ("women", 540), ("women", 520) })
            {
                var x = 72.0;
                foreach (var glyph in word)
                {
                    page.Append(System.FormattableString.Invariant($"BT /F1 10 Tf 1 0 0 1 {x:0.##} {y} Tm ({glyph}) Tj ET\n"));
                    x += HelveticaWidth(glyph) / 100.0;
                }
            }
        return page.ToString();
    }

    [Fact]
    public void APageDrawnTwiceOverItselfReadsEachCopyWhole()
    {
        var document = new Document(new MemoryStream(RawPage.Build(DrawnTwiceGlyphByGlyph(), Fonts)));
        var absorber = new TextFragmentAbsorber("women") { TextSearchOptions = new TextSearchOptions(true) };
        document.Pages[1].Accept(absorber);
        var found = absorber.TextFragments.Cast<TextFragment>().ToList();
        Assert.Equal(new[] { "women", "women", "women", "women" }, found.Select(f => f.Text));
        Assert.Equal(new[] { 520.0, 520.0, 540.0, 540.0 }, found.Select(f => System.Math.Round(f.Position!.YIndent)).OrderBy(y => y));
    }
}
