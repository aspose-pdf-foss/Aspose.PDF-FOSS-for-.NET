using System.Text;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>Right-to-left text whose glyphs stand for several characters, or whose spans state their own text:
/// a glyph's characters were read back to front, and a stated text was dropped from its line.</summary>
public class RightToLeftGlyphTextTests
{
    private const string Allah = "\u0627\u0644\u0644\u0647";
    private const string Abd = "\u0639\u0628\u062F";
    private const string Lom = "\u05DC\u05D5\u05B9\u05DD";
    private const string Lorem = "\u0644\u0648\u0631\u064A\u0645";

    // Glyphs: 1 Allah, 2 space, 3 dal, 4 beh, 5 ain; 6 vav with holam, 7 lamed, 8 final mem;
    // 9 "ffi", 10 "o", 11 "7"; 12 the Farsi yeh's initial form, 13 lam, 14 waw, 15 reh, 16 meem;
    // 17 no character, 18 the vowel sign ii of Devanagari.
    private static readonly string[] Texts =
    [
        "0627064406440647", "0020", "062F", "0628", "0639", "05D505B9", "05DC", "05DD",
        "006600660069", "006F", "0037", "FBFE", "0644", "0648", "0631", "0645", "0000", "0940",
    ];

    private static Document Page(string content)
    {
        var map = "1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n" + Texts.Length + " beginbfchar\n"
            + string.Concat(Texts.Select((text, i) => $"<{i + 1:X4}> <{text}>\n")) + "endbfchar\n";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type0 /BaseFont /Face /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>",
            "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Face /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor 7 0 R /DW 556 /CIDToGIDMap /Identity >>",
            "<< /Type /FontDescriptor /FontName /Face /Flags 32 /FontBBox [0 -212 1000 905] /ItalicAngle 0 /Ascent 905 /Descent -212 /CapHeight 716 /StemV 80 >>",
            $"<< /Length {map.Length} >>\nstream\n{map}\nendstream",
        ];
        var file = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(file.Length);
            file.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = file.Length;
        file.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) file.Append($"{offset:D10} 00000 n \n");
        file.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(file.ToString())));
    }

    private static string Read(string content, TextExtractionOptions.TextFormattingMode mode = TextExtractionOptions.TextFormattingMode.Pure,
        TextSearchOptions? search = null)
    {
        using var document = Page(content);
        var absorber = new TextAbsorber(new TextExtractionOptions(mode));
        if (search is not null) absorber.TextSearchOptions = search;
        document.Pages[1].Accept(absorber);
        return absorber.Text.Trim();
    }

    private static List<string> Find(string content, string phrase)
    {
        using var document = Page(content);
        var absorber = new TextFragmentAbsorber(phrase);
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments.Select(fragment => fragment.Text).ToList();
    }

    private const string OneShow = "BT /F1 24 Tf 100 700 Td <00010002000300040005> Tj ET";
    private const string Array = "BT /F1 24 Tf 100 700 Td [<0001> 0 <0002> 0 <0003> -10 <0004> 0 <0005>] TJ ET";

    [Theory]
    [InlineData(OneShow)]
    [InlineData(Array)]
    [InlineData("BT /F1 24 Tf 20 TL 100 720 Td <00010002000300040005> ' ET")]
    public void AGlyphOfSeveralArabicLettersReadsInTheOrderOfItsMap(string content)
    {
        Assert.Equal(Abd + " " + Allah, Read(content));
        Assert.Equal(Abd + " " + Allah, Read(content, TextExtractionOptions.TextFormattingMode.Raw));
    }

    [Theory]
    [InlineData(OneShow)]
    [InlineData(Array)]
    public void TheWordOfOneGlyphIsFoundBesideTheOthers(string content)
    {
        Assert.Equal([Allah], Find(content, Allah));
        Assert.Equal([Abd + " " + Allah], Find(content, Abd + " " + Allah));
    }

    [Fact]
    public void AHebrewPointFollowsTheLetterItsGlyphIsDrawnWith()
    {
        const string content = "BT /F1 24 Tf 100 700 Td <000800060007> Tj ET";
        Assert.Equal(Lom, Read(content));
        Assert.Equal([Lom], Find(content, Lom));
    }

    [Fact]
    public void GlyphsShownOneByOneFromTheRightReadTheSame()
    {
        const string content = "BT /F1 24 Tf 1 0 0 1 300 700 Tm <0007> Tj 1 0 0 1 286 700 Tm <0006> Tj 1 0 0 1 272 700 Tm <0008> Tj ET";
        Assert.Equal(Lom, Read(content));
        Assert.Equal(Lom, Read(content, search: new TextSearchOptions(new Rectangle(0, 0, 595, 842))));
    }

    [Fact]
    public void ARunThatMixesDirectionsKeepsTheGlyphsLettersInOrder()
    {
        // (a digit makes the run one that is not turned round when it is decoded)
        Assert.Contains(Allah, Read("BT /F1 24 Tf 100 700 Td <000B00020001> Tj ET"));
        Assert.Contains(Allah, Read("BT /F1 24 Tf 100 700 Td <000B00020001> Tj 1 0 0 1 170 700 Tm <0002000300040005> Tj ET"));
    }

    [Fact]
    public void ALeftToRightLigatureIsLeftAlone() =>
        Assert.Equal("offi", Read("BT /F1 24 Tf 100 700 Td <000A0009> Tj ET"));

    private const string StatedYeh = "BT /F1 24 Tf 100 700 Td <0010> Tj /Span <</ActualText <FEFF064A>>> BDC <000C> Tj EMC <000F000E000D> Tj ET";

    [Fact]
    public void AStatedArabicLetterStandsInItsPlaceOfTheLine()
    {
        Assert.Equal(Lorem, Read(StatedYeh));
        Assert.Equal(Lorem, Read(StatedYeh.Replace("<000C> Tj", "[<000C>] TJ")));
        Assert.Equal([Lorem], Find(StatedYeh, Lorem));
    }

    [Fact]
    public void AStatedTextOfSeveralLettersOverTwoShowsStandsOnce()
    {
        const string content = "BT /F1 24 Tf 100 700 Td <0008> Tj /Span <</ActualText <FEFF05D505B9>>> BDC <0011> Tj <0011> Tj EMC <0007> Tj ET";
        Assert.Equal(Lom, Read(content));
    }

    [Fact]
    public void AStatedReplacementCharacterLeavesTheGlyphItsOwnLetter()
    {
        var content = StatedYeh.Replace("064A", "FFFD");
        var word = Lorem.Replace('\u064A', '\uFBFE');
        Assert.Equal(word, Read(content));
        // (the search reads a presentation form as its letter)
        Assert.Equal([Lorem.Replace('\u064A', '\u06CC')], Find(content, word));
    }

    [Theory]
    [InlineData(OneShow)]
    [InlineData(Array)]
    public void TheSpellingReadBackToFrontIsFoundWhereTheRightOneIsNot(string content)
    {
        var backToFront = new string(Allah.Reverse().ToArray());
        Assert.Single(Find(content, Allah));
        Assert.Equal([backToFront], Find(content, backToFront));
        Assert.Empty(Find(content, Allah + Allah));
    }

    [Fact]
    public void AStatedTabKeepsTheGapBetweenTheWordsAroundIt()
    {
        const string content = "BT /F1 24 Tf 100 700 Td <000300040005> Tj /Span <</ActualText <FEFF0009>>> BDC 40.02 0 Td <0002> Tj EMC 20 0 Td <0001> Tj ET";
        Assert.Matches("^" + Allah + " +" + Abd + "$", Read(content));
    }

    [Fact]
    public void AStatedHindiClusterIsFoundBySearch()
    {
        const string cluster = "\u0928\u094D\u0926\u0940";
        const string content = "BT /F1 24 Tf 100 700 Td /Span <</ActualText <FEFF0928094D09260940>>> BDC <00110012> Tj EMC ET";
        Assert.Equal(cluster, Read(content));
        Assert.Equal([cluster], Find(content, cluster));
    }
}
