using System.Text;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>An edit of a found text reaches the glyphs that draw it, wherever the page content keeps them.</summary>
public class TextEditPlaceTests
{
    private const string Font = "/Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";

    private static Document Build(string content, string? form = null, string matrix = "1 0 0 1 0 0", bool inherited = false, string font = Font)
    {
        var resources = form is null ? font : "/Resources << /XObject << /Fm0 5 0 R >> >>";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 " + (inherited ? resources : "") + " >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R " + (inherited ? "" : resources) + " >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        };
        if (form is not null)
            objects.Add($"<< /Type /XObject /Subtype /Form /BBox [0 0 600 800] /Matrix [{matrix}] {font} /Length {form.Length} >>\nstream\n{form}\nendstream");
        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(pdf.ToString())));
    }

    private static TextFragmentCollection Find(Document document, string phrase)
    {
        var absorber = new TextFragmentAbsorber(phrase);
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments;
    }

    private static Document Saved(Document document)
    {
        var stream = new MemoryStream();
        document.Save(stream);
        return new Document(new MemoryStream(stream.ToArray()));
    }

    [Theory]
    [InlineData("1 0 0 1 18 300")]
    [InlineData("1.5 0 0 1.5 0 0")]
    [InlineData("0 1 -1 0 500 0")]
    public void ATextOfAFormDrawnUnderItsOwnMatrixIsReplaced(string matrix)
    {
        using var document = Build("q 1 0 0 1 5 7 cm /Fm0 Do Q", "BT /F1 12 Tf 100 200 Td (lorem) Tj 0 -40 Td (lorem) Tj ET", matrix);
        Find(document, "lorem")[1].Text = "dolor";
        using var saved = Saved(document);
        Assert.Single(Find(saved, "dolor"));
        Assert.Single(Find(saved, "lorem"));
    }

    [Fact]
    public void ASegmentOfAFormDrawnUnderItsOwnMatrixIsErased()
    {
        using var document = Build("/Fm0 Do", "BT /F1 12 Tf 100 200 Td (lorem) Tj 0 -40 Td (lorem) Tj ET", "1.5 0 0 1.5 0 0");
        Find(document, "lorem")[1].Segments[1].Text = "";
        using var saved = Saved(document);
        Assert.Single(Find(saved, "lorem"));
    }

    [Fact]
    public void ATextOfAFormDrawnUnderItsOwnMatrixIsRecoloured()
    {
        using var document = Build("/Fm0 Do", "BT /F1 12 Tf 100 200 Td (lorem) Tj ET", "1 0 0 1 18 300");
        Find(document, "lorem")[1].TextState.ForegroundColor = Color.Red;
        using var saved = Saved(document);
        Assert.Equal(Color.Red.ToRgb(), Find(saved, "lorem")[1].TextState.ForegroundColor!.ToRgb());
    }

    /// <summary>Letters set far apart, the wider step between the words read as their space.</summary>
    private const string Tracked = "BT /F1 10 Tf 60 500 Td [(C)-1165(A)-1165(R)-1165(G)-1165(O)-2930(M)-1165(A)-1165(N)-1165(I)-1165(F)] TJ ET";

    [Theory]
    [InlineData("")]
    [InlineData("QZQ")]
    public void ALetterSpacedTextOfTwoWordsIsReplacedWhole(string text)
    {
        using var document = Build(Tracked);
        var fragment = Assert.Single(Find(document, "CARGO MANIF"));
        fragment.Text = text;
        using var saved = Saved(document);
        var absorber = new TextAbsorber();
        saved.Pages[1].Accept(absorber);
        Assert.Equal(text, absorber.Text.Trim());
    }

    [Fact]
    public void LettersOutsideALetterSpacedTextThatIsReplacedKeepTheirSteps()
    {
        using var document = Build(Tracked.Replace("(F)]", "(F)-2930(N)-1165(O)-1165(W)]"));
        Assert.Single(Find(document, "CARGO MANIF")).Text = "QZQ";
        using var saved = Saved(document);
        var shown = Assert.Single(saved.Pages[1].Contents.OfType<Aspose.Pdf.Operators.SetGlyphsPositionShowText>()).ToString();
        Assert.Contains("(QZQ)", shown);
        Assert.Contains("(N) -1165 (O) -1165 (W)", shown);
    }

    private static string TextOf(Document document)
    {
        var absorber = new TextAbsorber();
        document.Pages[1].Accept(absorber);
        return string.Join(" ", absorber.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string AfterEdit(string content, string phrase, int index, string text, bool segment = false)
    {
        using var document = Build(content);
        var fragment = Find(document, phrase)[index];
        if (segment) fragment.Segments[1].Text = text;
        else fragment.Text = text;
        using var saved = Saved(document);
        return TextOf(saved);
    }

    [Theory]
    [InlineData(1, "QZQ (or) lorem ipsum")]
    [InlineData(2, "lorem (or) QZQ ipsum")]
    public void OnlyTheAskedForOfTwoEqualWordsOfARunIsReplaced(int index, string expected) =>
        Assert.Equal(expected, AfterEdit("BT /F1 12 Tf 60 500 Td [(lo)20(rem \\(or\\) lo)20(rem ipsum)] TJ ET", "lorem", index, "QZQ"));

    [Fact]
    public void AWordDrawnByTwoOperatorsIsReplacedNotItsEqualBesideIt() =>
        Assert.Equal("nec libero mauris QZQ vitae",
            AfterEdit("BT /F1 12 Tf 3 Tw 60 500 Td (nec libero mauris li) Tj (bero vitae) Tj ET", "libero", 2, "QZQ"));

    [Theory]
    [InlineData("(lorem) '", "")]
    [InlineData("(lorem) '", "QZQ")]
    [InlineData("1 2 (lorem) \"", "")]
    [InlineData("1 2 (lorem) \"", "QZQ")]
    public void ATextShownByANextLineOperatorIsEdited(string shown, string text)
    {
        using var document = Build($"BT /F1 12 Tf 20 TL 60 500 Td (first) Tj {shown} (last) ' ET");
        Assert.Single(Find(document, "lorem")).Text = text;
        using var saved = Saved(document);
        Assert.Equal(text.Length == 0 ? "first last" : $"first {text} last", TextOf(saved));
        Assert.Equal(Find(document, "first")[1].Position!.YIndent - 40, Assert.Single(Find(saved, "last")).Position!.YIndent, 2);
    }

    [Fact]
    public void TheLeadingOfAnEarlierTextObjectPlacesTheLinesOfTheNext() =>
        Assert.Equal("lorem QZQ", AfterEdit("BT /F1 12 Tf 200 TL ET BT 60 700 Td (lorem) Tj T* (lorem) Tj ET", "lorem", 2, "QZQ"));

    [Fact]
    public void TheFontARestoreBringsBackMeasuresTheRun() =>
        Assert.Equal("wide lorem QZQ",
            AfterEdit("/F1 12 Tf q /F1 48 Tf Q BT 60 500 Td (wide lorem lorem) Tj ET", "lorem", 2, "QZQ"));

    [Fact]
    public void OfTwoTextsAHairApartTheAskedForIsErased()
    {
        using var document = Build("BT /F1 12 Tf 60 500 Td (lorem) Tj ET BT /F1 12 Tf 60.4 500.3 Td (lorem) Tj ET");
        Find(document, "lorem")[2].Segments[1].Text = "";
        Assert.Equal(60, Assert.Single(Find(document, "lorem")).Position!.XIndent, 1);
    }

    [Fact]
    public void ALargeTextOfADeepDescentIsMetOnItsBaseline() =>
        Assert.Equal("small", AfterEdit("BT /F1 120 Tf 60 500 Td (gyp) Tj /F1 8 Tf 0 -30 Td (small) Tj ET", "gyp", 1, "", segment: true));

    [Fact]
    public void ATextWithANoBreakSpaceIsReplaced() =>
        Assert.Equal("QZQ", AfterEdit("BT /F1 12 Tf 60 500 Td (lorem\\240ipsum) Tj ET", "lorem\u00A0ipsum", 1, "QZQ"));

    [Fact]
    public void ASlantedTextIsMetAlongItsSlant() =>
        Assert.Equal("the QZQ fox", AfterEdit("5 -5 2 5 0 0 cm BT /F1 12 Tf 1 0 .8 1 60 80 Tm (the quick fox) Tj ET", "quick", 1, "QZQ"));

    [Fact]
    public void TheLettersOfATurnedWordAreReplacedNotThoseBesideIt()
    {
        var content = new StringBuilder("BT /F1 10 Tf ");
        foreach (var x in new[] { 100, 300 })
            for (var i = 0; i < 4; i++)
                content.Append(FormattableString.Invariant($"0.5 0.866 -0.866 0.5 {x + 5 * i} {200 + 8.66 * i} Tm ({"dolo"[i]}) Tj "));
        using var document = Build(content.Append("ET").ToString());
        Find(document, "dolo")[1].Text = "QZQ";
        using var saved = Saved(document);
        Assert.Single(Find(saved, "dolo"));
        Assert.Single(Find(saved, "QZQ"));
    }

    [Fact]
    public void ATextOfAPageThatInheritsItsResourcesIsReplacedAndTheRestKeepsItsFont()
    {
        using var document = Build("BT /F1 12 Tf 60 500 Td (lorem) Tj 0 -40 Td (ipsum) Tj ET", inherited: true);
        Assert.Single(Find(document, "lorem")).Text = "\u0416";
        using var saved = Saved(document);
        Assert.Equal("\u0416 ipsum", TextOf(saved));
        Assert.Equal("Helvetica", Assert.Single(Find(saved, "ipsum")).TextState.Font!.FontName);
    }

    [Fact]
    public void AFormOfAPageThatInheritsItsResourcesIsEdited()
    {
        using var document = Build("/Fm0 Do", "BT /F1 12 Tf 60 500 Td (lorem) Tj ET", inherited: true);
        Assert.Single(Find(document, "lorem")).Text = "QZQ";
        using var saved = Saved(document);
        Assert.Equal("QZQ", TextOf(saved));
    }

    [Fact]
    public void TheRestOfANationalEncodingRunKeepsItsFontAndText()
    {
        const string korean = "/Resources << /Font << /F1 << /Type /Font /Subtype /Type0 /BaseFont /HYGoThic-Medium /Encoding /KSC-EUC-H"
            + " /DescendantFonts [<< /Type /Font /Subtype /CIDFontType0 /BaseFont /HYGoThic-Medium /DW 1000"
            + " /CIDSystemInfo << /Registry (Adobe) /Ordering (Korea1) /Supplement 1 >> >>] >> >> >>";
        using var document = Build("BT /F1 12 Tf 60 500 Td <32303135B3E220B8EDBCBCC7A5> Tj ET", font: korean);
        Assert.Single(Find(document, "2015\uB144")).Text = "QZQ";
        using var saved = Saved(document);
        Assert.Equal("QZQ \uBA85\uC138\uD45C", TextOf(saved));
    }

    [Fact]
    public void ACompositeFontWithoutAUnicodeMapIsNotWrittenInSingleBytes()
    {
        const string wide = "/Resources << /Font << /F1 << /Type /Font /Subtype /Type0 /BaseFont /AdobeMingStd-Light /Encoding /UniCNS-UCS2-H"
            + " /DescendantFonts [<< /Type /Font /Subtype /CIDFontType0 /BaseFont /AdobeMingStd-Light /DW 1000"
            + " /CIDSystemInfo << /Registry (Adobe) /Ordering (CNS1) /Supplement 0 >> >>] >> >> >>";
        using var document = Build("BT /F1 12 Tf 1 0 0 1 60 500 Tm <571f> Tj 1 0 0 1 72 500 Tm <5730> Tj ET", font: wide);
        Assert.Single(Find(document, "\u571F\u5730")).Text = "QZQ";
        using var saved = Saved(document);
        Assert.Equal("QZQ", TextOf(saved));
    }
}
