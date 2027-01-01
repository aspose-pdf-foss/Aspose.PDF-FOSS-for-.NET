using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A printed line whose parts are drawn at different places of the content - the form's labels first, the
/// values with the data - is found as it reads, where the text in drawing order holds no match.</summary>
public sealed class RowOrderSearchTests
{
    // 8 pt Courier: 4.8 pt a character. "NUMBER:" ends at 133.6; its value stands 6.4 pt after it.
    private const string Form = "BT /F1 8 Tf 1 0 0 1 100 600 Tm (NUMBER:) Tj ET BT /F1 8 Tf 1 0 0 1 400 600 Tm (REVISION:) Tj ET\n"
        + "BT /F1 8 Tf 1 0 0 1 100 560 Tm (Sampled) Tj ET\n"
        + "BT /F1 8 Tf 1 0 0 1 140 600 Tm (58214093) Tj ET\n";

    [Fact]
    public void ALabelAndTheValueDrawnLaterBesideItAreOneMatch()
    {
        using var document = Page(Form);
        var match = Assert.Single(Find(document, @"NUMBER:\s+[0-9]{8}", regex: true));
        Assert.Equal("NUMBER: 58214093", match.Text);
        Assert.Equal(100, match.Rectangle!.LLX, 1);
        Assert.Equal(178.4, match.Rectangle!.URX, 1);
        Assert.Single(Find(document, "NUMBER: 58214093", regex: false));
    }

    [Fact]
    public void EachOfSeveralExpressionsFindsWhatItFindsAlone()
    {
        using var document = Page(Form);
        var expressions = new[] { new Regex(@"NUMBER:\s+[0-9]{8}"), new Regex("Sampled") };
        var absorber = new TextFragmentAbsorber(expressions, new TextSearchOptions(true));
        document.Pages[1].Accept(absorber);
        Assert.All(expressions, e => Assert.Equal(1, absorber.RegexResults[e].Count));
    }

    [Theory]
    [InlineData(@"58214093\s+REVISION")] // another column of the same line
    [InlineData(@"58214093\s+Sampled")]  // another line
    public void PartsThatDoNotReadOnAreNoMatch(string expression)
    {
        using var document = Page(Form);
        Assert.Empty(Find(document, expression, regex: true));
    }

    private static TextFragment[] Find(Document document, string phrase, bool regex)
    {
        var absorber = new TextFragmentAbsorber(phrase, new TextSearchOptions(regex));
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().ToArray();
    }

    private static Document Page(string content) => new(new MemoryStream(RawPage.Build(content, "<< /Font << /F1 5 0 R >> >>",
        new RawPage.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"))));
}

/// <summary>A composite font's code its ToUnicode map leaves out is one unknown character: not the text of its first
/// byte and a line feed, and no gap in the word. A phrase copied from a viewer finds it.</summary>
public sealed class UnmappedCompositeCodeTests
{
    [Fact]
    public void AnUnmappedCodeInsideAWordIsOneUnknownCharacter()
    {
        const string cmap = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /U def /CMapType 2 def "
            + "1 begincodespacerange <0000> <FFFF> endcodespacerange "
            + "2 beginbfrange <0000> <0000> <0000> <0001> <0003> [<092A> <091A> <0928>] endbfrange endcmap CMapName currentdict /CMap defineresource pop end end";
        using var document = new Document(new MemoryStream(RawPage.Build(
            "BT /F1 10 Tf 1 0 0 1 70 700 Tm <0001000A00020003> Tj ET\n", "<< /Font << /F1 5 0 R >> >>",
            new RawPage.Obj("<< /Type /Font /Subtype /Type0 /BaseFont /Hindi /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>"),
            new RawPage.Obj("<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Hindi /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /DW 600 /FontDescriptor 7 0 R >>"),
            new RawPage.Obj("<< /Type /FontDescriptor /FontName /Hindi /Flags 4 /FontBBox [0 -120 1000 880] /ItalicAngle 0 /Ascent 880 /Descent -120 /CapHeight 760 /StemV 80 >>"),
            new RawPage.Obj("<< >>", Encoding.ASCII.GetBytes(cmap)))));
        var text = new TextAbsorber();
        document.Pages[1].Accept(text);
        Assert.Equal("\u092A\uFFFD\u091A\u0928", text.Text.Trim());

        var copied = "\u092A" + char.ConvertFromUtf32(0x10000A) + "\u091A\u0928";
        foreach (var regex in new[] { true, false })
        {
            var absorber = new TextFragmentAbsorber(copied, new TextSearchOptions(regex));
            document.Pages[1].Accept(absorber);
            Assert.Equal(1, absorber.TextFragments.Count);
        }
    }
}
