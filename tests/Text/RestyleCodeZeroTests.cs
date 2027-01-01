using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A word restyled by size or colour is found in its show by the font's own codes: a simple font's
/// "To" whose T is code 0 is the two one-byte codes 00 6F, not the one two-byte code 006F the ToUnicode map
/// also names ("o"), so the word is resized or recoloured and still reads and draws "To".</summary>
public sealed class RestyleCodeZeroTests
{
    private const string ToUnicode =
        "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /T def /CMapType 2 def\n" +
        "1 begincodespacerange <00> <FF> endcodespacerange\n" +
        "1 beginbfchar\n<00> <0054>\nendbfchar\n" +
        "1 beginbfrange\n<61> <7A> <0061>\nendbfrange\n" +
        "endcmap CMapName currentdict /CMap defineresource pop end end";

    // "To" (T is code 0) on one line, "and" on the next, both in F1 at 10 pt.
    private const string ToAndContent = "BT /F1 10 Tf 100 700 Td <006F> Tj ET\nBT /F1 10 Tf 100 600 Td (and) Tj ET\n";

    // "ToTo" in one show: its codes pair up as 006F 006F, both of which the map also names ("o").
    private const string ToToContent = "BT /F1 10 Tf 100 700 Td <006F006F> Tj ET\n";

    // T's glyph is 611 units wide, every other glyph 500.
    private const double TWidthAtTen = 6.11;

    [Fact]
    public void AWordStartingWithCodeZeroIsResized()
    {
        var saved = Restyle(ToAndContent, 0, fragment => fragment.TextState.FontSize = 20);

        using var document = new Document(new MemoryStream(saved));
        var fragments = Fragments(document);
        var to = fragments.Single(f => f.Text == "To");
        Assert.Equal(20, to.TextState.FontSize, 2);
        Assert.Equal(10, fragments.Single(f => f.Text == "and").TextState.FontSize, 2);
        // T is still drawn by code 0: its box is the 611-unit glyph at the new size.
        Assert.Equal(2 * TWidthAtTen, to.Segments.First().Characters.First().Rectangle.Width, 2);
    }

    [Fact]
    public void AWordStartingWithCodeZeroIsRecoloured()
    {
        // The second "To" of the show alone turns red: the show is cut at its codes.
        var saved = Restyle(ToToContent, 1, fragment => fragment.TextState.ForegroundColor = Color.Red);

        using var document = new Document(new MemoryStream(saved));
        var segments = Fragments(document).SelectMany(f => f.Segments).Where(s => s.Text.Length > 0).ToList();
        Assert.Equal("ToTo", string.Concat(segments.Select(s => s.Text)));
        var red = segments.Where(s => s.TextState.ForegroundColor?.ToRgb() == Color.Red.ToRgb()).ToList();
        Assert.Equal("To", string.Concat(red.Select(s => s.Text)));
        // The red T is code 0 drawn after the first "To" (6.11 + 5 from the origin).
        Assert.Equal(111.11, red[0].Characters.First().Position.XIndent, 2);
        Assert.Equal(TWidthAtTen, red[0].Characters.First().Rectangle.Width, 2);
    }

    [Fact]
    public void ACompositeFontsArrayRunTakesAReplacementStandardFace()
    {
        // An Identity-H run shown by TJ, its array's text read once: "hello world" is found and re-faced, where
        // the array's text was decoded a second time as two-byte codes and the run was not found.
        const string toUnicode =
            "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /U def /CMapType 2 def\n" +
            "1 begincodespacerange <0000> <FFFF> endcodespacerange\n" +
            "8 beginbfchar\n<0003> <0020>\n<0047> <0064>\n<0048> <0065>\n<004B> <0068>\n<004F> <006C>\n" +
            "<0052> <006F>\n<0055> <0072>\n<005A> <0077>\nendbfchar\n" +
            "endcmap CMapName currentdict /CMap defineresource pop end end";
        var pdf = RawPage.Build("BT /F1 12 Tf 100 700 Td [<004B0048004F004F00520003> -1 <005A00520055004F0047>] TJ ET\n",
            "<< /Font << /F1 5 0 R >> >>",
            new RawPage.Obj("<< /Type /Font /Subtype /Type0 /BaseFont /Sans /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>"),
            new RawPage.Obj("<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Sans " +
                            "/CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /DW 500 /FontDescriptor 7 0 R >>"),
            new RawPage.Obj("<< /Type /FontDescriptor /FontName /Sans /Flags 32 /FontBBox [0 -200 1000 800] /ItalicAngle 0 " +
                            "/Ascent 800 /Descent -200 /CapHeight 700 /StemV 80 >>"),
            new RawPage.Obj("<< >>", Encoding.ASCII.GetBytes(toUnicode)));
        byte[] saved;
        using (var document = new Document(new MemoryStream(pdf)))
        {
            var absorber = new TextFragmentAbsorber(new TextEditOptions(TextEditOptions.FontReplace.RemoveUnusedFonts));
            document.Pages[1].Accept(absorber);
            foreach (TextFragment fragment in absorber.TextFragments)
                fragment.TextState.Font = FontRepository.FindFont("Times-Roman");
            using var output = new MemoryStream();
            document.Save(output);
            saved = output.ToArray();
        }

        using var reopened = new Document(new MemoryStream(saved));
        var fragments = Fragments(reopened);
        Assert.Equal("hello world", fragments[0].Text);
        Assert.Equal("Times-Roman", fragments[0].TextState.Font?.FontName);
    }

    /// <summary>The page showing <paramref name="content"/>, its word "To" at <paramref name="occurrence"/>
    /// found and changed by <paramref name="change"/>, saved.</summary>
    private static byte[] Restyle(string content, int occurrence, Action<TextFragment> change)
    {
        var widths = string.Join(" ", Enumerable.Range(0, 128).Select(code => code == 0 ? "611" : "500"));
        var pdf = RawPage.Build(content, "<< /Font << /F1 5 0 R >> >>",
            new RawPage.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /FirstChar 0 /LastChar 127 " +
                            $"/Widths [{widths}] /ToUnicode 6 0 R >>"),
            new RawPage.Obj("<< >>", Encoding.ASCII.GetBytes(ToUnicode)));
        using var document = new Document(new MemoryStream(pdf));
        var absorber = new TextFragmentAbsorber("To");
        document.Pages[1].Accept(absorber);
        change(absorber.TextFragments.ToList()[occurrence]);
        using var output = new MemoryStream();
        document.Save(output);
        return output.ToArray();
    }

    private static List<TextFragment> Fragments(Document document)
    {
        var absorber = new TextFragmentAbsorber();
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments.ToList();
    }
}
