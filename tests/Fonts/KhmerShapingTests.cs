using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Aspose.Pdf.Text.OpenType;
using Xunit;

namespace Aspose.Pdf.Tests.Fonts;

/// <summary>Khmer is drawn by its syllables: a coeng and the consonant after it as the form joined to the
/// base, a vowel sign before the base where the script draws it there. The text still reads as it was
/// written - a run drawn out of its written order names its text.</summary>
public sealed class KhmerShapingTests
{
    [Fact]
    public void TheBlockIsReadByItsOwnCategories()
    {
        Assert.Equal(IndicShaper.KhmerScriptTag, IndicShaper.ScriptTagOf('ក'));
        Assert.Equal(IndicShaper.CatConsonant, IndicShaper.Categorise('ដ'));
        Assert.Equal(IndicShaper.CatRa, IndicShaper.Categorise('រ'));
        Assert.Equal(IndicShaper.CatVirama, IndicShaper.Categorise('្'));
        Assert.Equal(IndicShaper.CatMatraPre, IndicShaper.Categorise('េ'));
        Assert.Equal(IndicShaper.CatMatraPost, IndicShaper.Categorise('ា'));
        Assert.Equal(IndicShaper.CatMatraBelow, IndicShaper.Categorise('ុ'));
        Assert.Equal(IndicShaper.CatMatraAbove, IndicShaper.Categorise('ី'));
        Assert.Equal(IndicShaper.CatOther, IndicShaper.Categorise('១')); // a digit
        // A vowel sign written in two parts: the sign E before the base, then the sign itself.
        Assert.Equal("េោ", IndicShaper.SplitVowelSign('ោ'));
        Assert.Null(IndicShaper.SplitVowelSign('ា'));
        Assert.True(IndicShaper.NeedsShaping("ក"));
    }

    /// <summary>The page of one word set in the machine's Khmer face, or null where there is none.</summary>
    private static (string Content, string Text)? Drawn(string word)
    {
        Font face;
        try { face = FontRepository.FindFont("Leelawadee UI"); }
        catch { return null; }
        if (face is null || !face.FontName.Replace(" ", "").StartsWith("LeelawadeeUI", System.StringComparison.OrdinalIgnoreCase)) return null;
        using var doc = new Document();
        var fragment = new TextFragment(word) { Position = new Position(100, 600) };
        fragment.TextState.FontSize = 30;
        fragment.TextState.Font = face;
        new TextBuilder(doc.Pages.Add()).AppendText(fragment);
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(saved);
        var absorber = new TextAbsorber();
        reopened.Pages[1].Accept(absorber);
        return (Encoding.GetEncoding("ISO-8859-1").GetString(reopened.Pages[1].GetContentStreamBytes()!), absorber.Text.Trim());
    }

    private static int GlyphsShown(string content) =>
        System.Text.RegularExpressions.Regex.Matches(content, @"<([0-9A-Fa-f]+)>\s*Tj").Cast<System.Text.RegularExpressions.Match>()
            .Sum(m => m.Groups[1].Length / 4);

    [Fact]
    public void AConsonantUnderACoengIsDrawnAsOneJoinedForm()
    {
        const string address = "អាសយដ្ឋាន"; // nine characters
        if (Drawn(address) is not { } page) return; // no Khmer face on this machine
        Assert.True(GlyphsShown(page.Content) < address.Length, page.Content);
        Assert.Equal(address, page.Text);
        Assert.DoesNotContain("ActualText", page.Content); // drawn in its written order: its glyphs read as they stand
    }

    private const string Fonts = "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";

    // "krom" (group): KA, COENG, RO, U, MO - the joined RO is drawn before its base.
    private const string Group = "\u1780\u17D2\u179A\u17BB\u1798";

    private static int Found(string content, string phrase)
    {
        using var doc = new Document(new MemoryStream(Aspose.Pdf.Tests.Redaction.RawPage.Build(content, Fonts)));
        var absorber = new TextFragmentAbsorber(phrase);
        doc.Pages[1].Accept(absorber);
        return absorber.TextFragments.Count;
    }

    /// <summary>No Khmer face is needed to read one: the glyphs of the run are whatever they are, the span
    /// names the Khmer text they stand for, and a phrase is found by that text.</summary>
    [Fact]
    public void APhraseIsFoundInAKhmerSpanByTheTextTheSpanNames()
    {
        const string span = "BT /F1 12 Tf 100 700 Td /Span <</ActualText <FEFF178017D2179A17BB1798>>> BDC (xyzw) Tj EMC ET\n";
        Assert.Equal(1, Found(span, Group));
        Assert.Equal(0, Found(span, "xyzw"));
    }

    [Fact]
    public void ASpanOfAnotherScriptAndASpanRoundSeveralRunsAreFoundByTheirGlyphsAndByWhatTheyState()
    {
        const string latin = "BT /F1 12 Tf 100 700 Td /Span <</ActualText (renamed)>> BDC (xyzw) Tj EMC ET\n";
        Assert.Equal(1, Found(latin, "xyzw"));
        Assert.Equal(1, Found(latin, "renamed"));
        const string two = "BT /F1 12 Tf 100 700 Td /Span <</ActualText <FEFF178017D2179A17BB1798>>> BDC (xy) Tj 1 0 0 1 300 700 Tm (zw) Tj EMC ET\n";
        Assert.Equal(1, Found(two, "xy"));
        Assert.Equal(1, Found(two, "zw"));
        Assert.Equal(1, Found(two, Group));
    }

    [Fact]
    public void AKhmerWordDrawnOutOfItsWrittenOrderIsFoundByASearchForIt()
    {
        Font face;
        try { face = FontRepository.FindFont("Leelawadee UI"); }
        catch { return; }
        if (face is null || !face.FontName.Replace(" ", "").StartsWith("LeelawadeeUI", System.StringComparison.OrdinalIgnoreCase)) return;
        using var doc = new Document();
        var fragment = new TextFragment(Group) { Position = new Position(100, 600) };
        fragment.TextState.FontSize = 30;
        fragment.TextState.Font = face;
        new TextBuilder(doc.Pages.Add()).AppendText(fragment);
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(saved);
        var absorber = new TextFragmentAbsorber(Group);
        reopened.Pages[1].Accept(absorber);
        Assert.Equal(Group, Assert.Single(absorber.TextFragments.Cast<TextFragment>()).Text);
    }

    [Theory]
    [InlineData("ក្រុម")] // a joined RO, drawn before its base
    [InlineData("កោះ")]             // a vowel sign in two parts, the first before the base
    [InlineData("ភ្នំពេញ")] // a vowel sign E before its base, mid-word
    public void AWordDrawnOutOfItsWrittenOrderStillReadsAsWritten(string word)
    {
        if (Drawn(word) is not { } page) return; // no Khmer face on this machine
        Assert.Contains("/ActualText", page.Content);
        Assert.Equal(word, page.Text);
    }
}
