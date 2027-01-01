using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A run a producer clips to a box - a closed path of four corners under a scaled, mirrored page
/// matrix, as a print driver writes it - and a replacement longer than the old text: the clip that ended where
/// the old text ended grows with the new one, a wider one (a cell's) grows only when the caller asks for it,
/// and a caller who asks for every clip to be kept has them kept.</summary>
public sealed class ReplacedTextClipTests
{
    private const string Fonts = "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";

    // The page matrix scales by 0.75 and mirrors y. "KEY" at 12 units is 24.012 units wide, so it ends at 124.012.
    private const double RunLeft = 100;
    private const double RunRight = 124.012;
    private const double CellRight = 180;
    // "KEYKEYKEY" ends at 172.036 units.
    private const double NewRight = 172.036;

    private static string Page(double clipRight)
    {
        var right = clipRight.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        return "q 0.75 0 0 -0.75 0 792 cm\n"
            + $"q {RunLeft} 100 m {right} 100 l {right} 120 l {RunLeft} 120 l h W* n\n"
            + $"BT /F1 12 Tf 1 0 0 -1 {RunLeft} 115 Tm (KEY) Tj ET Q\nQ\n";
    }

    /// <summary>The right edge of the clip, in the content's own units, after "KEY" became "KEYKEYKEY".</summary>
    private static double ClipRightAfterReplacing(double clipRight, TextEditOptions.ClippingPathsProcessingMode? mode)
    {
        using var doc = new Document(new MemoryStream(RawPage.Build(Page(clipRight), Fonts)));
        var absorber = new TextFragmentAbsorber("KEY");
        if (mode is { } chosen) absorber.TextEditOptions.ClippingPathsProcessing = chosen;
        doc.Pages[1].Accept(absorber);
        Assert.Single(absorber.TextFragments.Cast<TextFragment>()).Text = "KEYKEYKEY";
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(saved);
        return reopened.Pages[1].Contents.OfType<LineTo>().Max(line => line.X);
    }

    [Fact]
    public void AClipThatEndedWithTheOldTextGrowsWithTheNewOne() =>
        Assert.True(ClipRightAfterReplacing(RunRight, null) >= NewRight);

    [Fact]
    public void AWiderClipIsKeptUnlessTheCallerAsksForItToGrow()
    {
        Assert.Equal(CellRight - 30, ClipRightAfterReplacing(CellRight - 30, null), 3);
        Assert.True(ClipRightAfterReplacing(CellRight - 30, TextEditOptions.ClippingPathsProcessingMode.Expand) >= NewRight);
    }

    /// <summary>The clips are read in the content's own bytes: a font given to the fragment after its text was
    /// replaced - here beside a clip that is looked at and kept - is written to the same content and is there
    /// when the document is saved.</summary>
    [Theory]
    [InlineData(RunRight)]
    [InlineData(CellRight - 30)]
    public void AFontSetAfterTheReplacementIsKept(double clipRight)
    {
        using var doc = new Document(new MemoryStream(RawPage.Build(Page(clipRight), Fonts)));
        var absorber = new TextFragmentAbsorber("KEY");
        doc.Pages[1].Accept(absorber);
        var fragment = Assert.Single(absorber.TextFragments.Cast<TextFragment>());
        fragment.Text = "KEYKEYKEY";
        fragment.TextState.Font = FontRepository.FindFont("Courier");
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(saved);
        var found = new TextFragmentAbsorber("KEYKEYKEY");
        reopened.Pages[1].Accept(found);
        Assert.Equal("Courier", Assert.Single(found.TextFragments.Cast<TextFragment>()).TextState.Font!.FontName);
    }

    [Fact]
    public void ACallerWhoKeepsTheClipsHasThemKept() =>
        Assert.Equal(RunRight, ClipRightAfterReplacing(RunRight, TextEditOptions.ClippingPathsProcessingMode.KeepIntact), 3);
}
