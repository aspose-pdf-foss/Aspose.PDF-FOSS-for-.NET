using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A show string is read through the ToUnicode map in the font's own codes: one byte each for a
/// simple font, as many as the encoding CMap's codespace gives for a composite one. A simple font whose code 0
/// is a letter keeps that letter and every glyph after it keeps its own place; the pair 00 nn is not one
/// two-byte code.</summary>
public sealed class ToUnicodeCodeLengthTests
{
    private const double Tolerance = 0.01;
    private const double Origin = 100;
    private const double FontSize = 10;

    // "Torsten" in one-byte codes whose T is code 0, and the advances of its glyphs at 10 pt: T 700, the rest 500.
    private const string TorstenOneByte = "<006F727374656E>";
    private static readonly double[] TorstenAdvances = { 7, 5, 5, 5, 5, 5, 5 };

    private const string OneByteToUnicode =
        "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /T def /CMapType 2 def\n" +
        "1 begincodespacerange <00> <FF> endcodespacerange\n" +
        "1 beginbfchar\n<00> <0054>\nendbfchar\n" +
        "1 beginbfrange\n<61> <7A> <0061>\nendbfrange\n" +
        "endcmap CMapName currentdict /CMap defineresource pop end end";

    [Fact]
    public void ASimpleFontsCodeZeroReadsAsItsOwnLetter()
    {
        var widths = string.Join(" ", Enumerable.Range(0, 128).Select(code => code == 0 ? "700" : "500"));
        using var document = Open(TorstenOneByte,
            new RawPage.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /FirstChar 0 /LastChar 127 " +
                            $"/Widths [{widths}] /ToUnicode 6 0 R >>"),
            new RawPage.Obj("<< >>", Encoding.ASCII.GetBytes(OneByteToUnicode)));

        Assert.Equal("Torsten", Text(document));
        AssertPlaces("Torsten", Characters(document));
    }

    [Fact]
    public void ACompositeFontWithOneByteCodesReadsEachByteAsACode()
    {
        // The encoding CMap gives every code one byte, each the CID of its own value.
        const string encoding =
            "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /OneByte def /CMapType 1 def\n" +
            "/CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> def\n" +
            "1 begincodespacerange <00> <FF> endcodespacerange\n" +
            "1 begincidrange <00> <FF> 0 endcidrange\n" +
            "endcmap CMapName currentdict /CMap defineresource pop end end";
        using var document = Open(TorstenOneByte,
            new RawPage.Obj("<< /Type /Font /Subtype /Type0 /BaseFont /Sans /Encoding 9 0 R /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>"),
            Descendant("/W [0 [700]]"),
            FontDescriptor(),
            new RawPage.Obj("<< >>", Encoding.ASCII.GetBytes(OneByteToUnicode)),
            new RawPage.Obj("<< /Type /CMap /CMapName /OneByte /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> >>",
                Encoding.ASCII.GetBytes(encoding)));

        Assert.Equal("Torsten", Text(document));
        AssertPlaces("Torsten", Characters(document));
    }

    [Fact]
    public void ACompositeFontWithTwoByteCodesStillReadsThemInPairs()
    {
        // Identity-H: codes 0101..0107 are T o r s t e n; read a byte at a time they would name nothing.
        const string toUnicode =
            "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /U def /CMapType 2 def\n" +
            "1 begincodespacerange <0000> <FFFF> endcodespacerange\n" +
            "6 beginbfchar\n<0101> <0054>\n<0102> <006F>\n<0103> <0072>\n<0104> <0073>\n<0105> <0074>\n<0106> <0065>\nendbfchar\n" +
            "1 beginbfrange\n<0107> <0107> <006E>\nendbfrange\n" +
            "endcmap CMapName currentdict /CMap defineresource pop end end";
        using var document = Open("<0101010201030104010501060107>",
            new RawPage.Obj("<< /Type /Font /Subtype /Type0 /BaseFont /Sans /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>"),
            Descendant("/W [257 [700]]"),
            FontDescriptor(),
            new RawPage.Obj("<< >>", Encoding.ASCII.GetBytes(toUnicode)));

        Assert.Equal("Torsten", Text(document));
        AssertPlaces("Torsten", Characters(document));
    }

    /// <summary>Each character in its order, at the pen its earlier glyphs' advances leave, its box as wide
    /// as its own advance.</summary>
    private static void AssertPlaces(string expected, List<(char Ch, double X, double Width)> characters)
    {
        Assert.Equal(expected, new string(characters.Select(c => c.Ch).ToArray()));
        var pen = Origin;
        for (var i = 0; i < characters.Count; i++)
        {
            Assert.Equal(pen, characters[i].X, Tolerance);
            Assert.Equal(TorstenAdvances[i], characters[i].Width, Tolerance);
            pen += TorstenAdvances[i];
        }
    }

    /// <summary>The composite fonts' descendant (object 6), its descriptor object 7.</summary>
    private static RawPage.Obj Descendant(string widths) =>
        new("<< /Type /Font /Subtype /CIDFontType0 /BaseFont /Sans " +
            "/CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> " +
            $"/DW 500 {widths} /FontDescriptor 7 0 R >>");

    private static RawPage.Obj FontDescriptor() =>
        new("<< /Type /FontDescriptor /FontName /Sans /Flags 32 /FontBBox [0 -200 1000 800] /ItalicAngle 0 " +
            "/Ascent 800 /Descent -200 /CapHeight 700 /StemV 80 >>");

    /// <summary>A page showing <paramref name="show"/> in F1: the font is object 5, the objects after it
    /// are numbered from 6.</summary>
    private static Document Open(string show, params RawPage.Obj[] objects)
    {
        var pdf = RawPage.Build($"BT /F1 {FontSize} Tf 1 0 0 1 {Origin} 700 Tm {show} Tj ET\n",
            "<< /Font << /F1 5 0 R >> >>", objects);
        return new Document(new MemoryStream(pdf));
    }

    private static string Text(Document document)
    {
        var absorber = new TextAbsorber();
        document.Pages[1].Accept(absorber);
        return absorber.Text.Trim();
    }

    private static List<(char Ch, double X, double Width)> Characters(Document document)
    {
        var absorber = new TextFragmentAbsorber();
        document.Pages[1].Accept(absorber);
        var characters = new List<(char, double, double)>();
        foreach (var fragment in absorber.TextFragments)
            foreach (var segment in fragment.Segments)
            {
                var i = 0;
                foreach (var ci in segment.Characters)
                    characters.Add((segment.Text[i++], ci.Position.XIndent, ci.Rectangle.Width));
            }
        return characters;
    }
}
