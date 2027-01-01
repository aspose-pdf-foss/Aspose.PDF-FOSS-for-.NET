using System.IO;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A kern inside one TJ array next to a CJK character opens no space, however wide: CJK text sets no
/// spaces between its words, and a letter-spaced heading of ideographs reads as one word - beside a Latin letter
/// too. A kern between lowercase Latin letters still reads as a word gap.</summary>
public sealed class CjkKernGapTests
{
    // Codes 1..10 of the two-byte font: 要 点 安 全 上 の a b 도 달.
    private static readonly int[] Characters = { 0x8981, 0x70B9, 0x5B89, 0x5168, 0x4E0A, 0x306E, 0x61, 0x62, 0xB3C4, 0xB2EC };

    /// <summary>A kern that only gives back what a tight character spacing took leaves the glyphs touching: no word
    /// gap, in the page's text and in its fragments. One that moves the pen past the glyph's end still is one.</summary>
    [Theory]
    [InlineData("-2.33 Tc [<0009> -162 <000A> -181 <0009>] TJ", "\uB3C4\uB2EC\uB3C4")]
    [InlineData("-2.33 Tc [<0007> -200 <0008> -233 <0007>] TJ", "aba")]
    [InlineData("-2.33 Tc [<0009> -162 <000A> -600 <0009>] TJ", "\uB3C4\uB2EC \uB3C4")]
    [InlineData("0 Tc [<0009> -200 <000A>] TJ", "\uB3C4 \uB2EC")]
    public void AKernThatOnlyGivesBackTightSpacingOpensNoSpace(string shows, string expected)
    {
        using var document = Document(shows);
        var absorber = new TextAbsorber();
        document.Pages[1].Accept(absorber);
        Assert.Equal(expected, absorber.Text.Trim());
        var fragments = new TextFragmentAbsorber();
        document.Pages[1].Accept(fragments);
        Assert.Equal(expected, fragments.TextFragments[1].Text);
    }

    [Theory]
    [InlineData("[<0001> -200 <0002> -200 <0003>] TJ", "\u8981\u70B9\u5B89")]
    [InlineData("[<0001> -100 <0002> -100 <0003> -1000 <0004> -100 <0005>] TJ", "\u8981\u70B9\u5B89\u5168\u4E0A")]
    [InlineData("[<0007> -300 <0001>] TJ", "a\u8981")]
    [InlineData("[<0001> -300 <0007>] TJ", "\u8981a")]
    [InlineData("[<0007> -300 <0008>] TJ", "a b")]
    public void AKernBesideACjkCharacterOpensNoSpace(string shows, string expected)
    {
        using var document = Document(shows);
        var absorber = new TextAbsorber();
        document.Pages[1].Accept(absorber);
        Assert.Equal(expected, absorber.Text.Trim());
    }

    [Fact]
    public void ALetterSpacedHeadingOfIdeographsIsFoundAsAPhrase()
    {
        using var document = Document("[<0003> -200 <0004> -200 <0005> -200 <0006> -200 <0001> -200 <0002>] TJ");
        var absorber = new TextFragmentAbsorber("\u8981\u70B9");
        document.Pages[1].Accept(absorber);
        Assert.Equal(1, absorber.TextFragments.Count);
        var all = new TextFragmentAbsorber();
        document.Pages[1].Accept(all);
        Assert.Equal("\u5B89\u5168\u4E0A\u306E\u8981\u70B9", all.TextFragments[1].Text);
    }

    private static Document Document(string shows)
    {
        var map = new StringBuilder();
        for (var i = 0; i < Characters.Length; i++) map.Append($"<{i + 1:X4}> <{Characters[i]:X4}> ");
        var cmap = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /U def /CMapType 2 def "
            + "1 begincodespacerange <0000> <FFFF> endcodespacerange "
            + $"{Characters.Length} beginbfchar {map}endbfchar endcmap CMapName currentdict /CMap defineresource pop end end";
        var pdf = RawPage.Build($"BT /F1 10 Tf 1 0 0 1 70 700 Tm {shows} ET\n", "<< /Font << /F1 5 0 R >> >>",
            new RawPage.Obj("<< /Type /Font /Subtype /Type0 /BaseFont /Ideographs /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>"),
            new RawPage.Obj("<< /Type /Font /Subtype /CIDFontType0 /BaseFont /Ideographs /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /DW 1000 /FontDescriptor 7 0 R >>"),
            new RawPage.Obj("<< /Type /FontDescriptor /FontName /Ideographs /Flags 4 /FontBBox [0 -120 1000 880] /ItalicAngle 0 /Ascent 880 /Descent -120 /CapHeight 760 /StemV 80 >>"),
            new RawPage.Obj("<< >>", Encoding.ASCII.GetBytes(cmap)));
        return new Document(new MemoryStream(pdf));
    }
}
