using System.Text;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A search reads what a span states by /ActualText beside its glyphs, and an edit of such a text rewrites the
/// glyphs and drops the statement.</summary>
public class StatedTextSearchTests
{
    private const string Word = "BT /F1 24 Tf 100 700 Td (Lorem ipsum d) Tj /Span <</ActualText (olo)>> BDC (XYZ) Tj EMC (r) Tj ET";
    private const string Pieces = "BT /F1 24 Tf 100 700 Td (d) Tj /Span <</ActualText (olo)>> BDC (X) Tj 29.3 0 Td (Y) Tj 16 0 Td (Z) Tj EMC 14.7 0 Td (r) Tj ET";
    private const string TwoLines = "BT /F1 24 Tf 100 700 Td /Span <</ActualText (ipsum)>> BDC (ip-) Tj 0 -30 Td (sum) Tj EMC ( dolor) Tj ET";

    private static Document Page(string content, string? form = null)
    {
        var resources = "<< /Font << /F1 5 0 R >> /XObject << /X1 6 0 R >> /Properties << /P1 7 0 R /P2 << /MCID 3 >> >> >>";
        form ??= string.Empty;
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources {resources} >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            $"<< /Type /XObject /Subtype /Form /BBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Length {form.Length} >>\nstream\n{form}\nendstream",
            "<< /MCID 0 /ActualText (olo) >>",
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

    private static List<TextFragment> Find(Document document, string phrase, bool isRegex = false)
    {
        var absorber = new TextFragmentAbsorber(phrase) { TextSearchOptions = new TextSearchOptions(isRegex) };
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments.ToList();
    }

    private static string Read(Document document)
    {
        using var saved = new MemoryStream();
        document.Save(saved);
        using var again = new Document(new MemoryStream(saved.ToArray()));
        var absorber = new TextAbsorber();
        again.Pages[1].Accept(absorber);
        return absorber.Text.Trim();
    }

    [Theory]
    [InlineData(Word)]
    [InlineData(Pieces)]
    public void APhraseIsFoundInWhatASpanStates(string content)
    {
        using var document = Page(content);
        Assert.Equal("dolor", Assert.Single(Find(document, "dolor")).Text);
        Assert.Equal("olo", Assert.Single(Find(document, "olo")).Text);
    }

    [Fact]
    public void AWordStatedOverSeveralRunsHasTheirBox()
    {
        using var document = Page(Pieces);
        var box = Assert.Single(Find(document, "olo")).Rectangle!;
        Assert.InRange(box.LLX, 113, 114);
        Assert.InRange(box.URX, 159, 161);
    }

    [Fact]
    public void AWordStatedAcrossTwoLinesIsFound()
    {
        using var document = Page(TwoLines);
        Assert.Single(Find(document, "ipsum"));
    }

    [Fact]
    public void WhatBothReadingsFindIsReportedOnceAndInTheOrderOfThePage()
    {
        using var document = Page("BT /F1 24 Tf 100 700 Td /Span <</ActualText (dolor)>> BDC (XYZ) Tj EMC 0 -40 Td (dolor) Tj "
            + "0 -40 Td /Span <</ActualText (dolor sit)>> BDC (dolor) Tj EMC ET");
        var found = Find(document, "dolor");
        Assert.Equal(["dolor", "dolor", "dolor"], found.Select(fragment => fragment.Text));
        Assert.True(found[0].Position!.YIndent > found[1].Position!.YIndent && found[1].Position!.YIndent > found[2].Position!.YIndent);
        Assert.Equal(3, Find(document, "dol[a-z]+", isRegex: true).Count);
        Assert.Single(Find(document, "XYZ"));
    }

    [Theory]
    [InlineData(Word, "dolor", "Lorem ipsum ZZ")]
    [InlineData(Word, "dol", "Lorem ipsum ZZor")]
    [InlineData(Word, "olo", "Lorem ipsum dZZr")]
    [InlineData(Word, "lo", "Lorem ipsum doZZr")]
    [InlineData(Pieces, "dolor", "ZZ")]
    public void AStatedTextIsReplaced(string content, string phrase, string expected)
    {
        using var document = Page(content);
        Assert.Single(Find(document, phrase)).Text = "ZZ";
        Assert.Equal(expected, Read(document));
    }

    [Fact]
    public void AStatedTextIsReplacedThroughItsSegment()
    {
        using var document = Page(Word);
        Assert.Single(Find(document, "lo")).Segments[1].Text = "ZZ";
        Assert.Equal("Lorem ipsum doZZr", Read(document));
    }

    [Fact]
    public void AStatedTextOfAFormIsReplaced()
    {
        using var document = Page("/X1 Do", Word);
        Assert.Single(Find(document, "dolor")).Text = "ZZ";
        Assert.Equal("Lorem ipsum ZZ", Read(document));
    }

    [Fact]
    public void ASpanWhoseGlyphsAreNotEditedKeepsItsStatement()
    {
        using var document = Page(Word);
        Assert.Single(Find(document, "Lorem")).Text = "ZZ";
        Assert.Equal("ZZ ipsum dolor", Read(document));
    }

    [Theory]
    [InlineData("0627")]
    [InlineData("0939093F")]
    public void ARunReadAsItsRightToLeftOrIndicStatementIsReplaced(string stated)
    {
        using var document = Page($"BT /F1 24 Tf 100 700 Td /Span <</ActualText <FEFF{stated}>>> BDC (XYZ) Tj EMC ET");
        var absorber = new TextFragmentAbsorber();
        document.Pages[1].Accept(absorber);
        Assert.Single(absorber.TextFragments).Text = "ZZ";
        Assert.Equal("ZZ", Read(document));
    }

    [Fact]
    public void ARemovedStatedTextLeavesThePage()
    {
        using var document = Page(Word);
        var absorber = new TextFragmentAbsorber("olo");
        document.Pages[1].Accept(absorber);
        absorber.TextFragments.Remove(absorber.TextFragments[1]);
        Assert.Equal("Lorem ipsum dr", Read(document).Replace(" r", "r"));
    }

    private const string Named = "BT /F1 24 Tf 100 700 Td (Lorem ipsum d) Tj /Span /P1 BDC (XYZ) Tj EMC (r) Tj /Span /P2 BDC ( sit) Tj EMC ET";

    [Fact]
    public void ANamedPropertyListStatesTheTextOfItsSpan()
    {
        using var document = Page(Named);
        Assert.Equal("Lorem ipsum dolor sit", Read(document));
        Assert.Single(Find(document, "dolor"));
    }

    [Fact]
    public void ASpanOfANamedPropertyListIsReplacedAndKeepsItsMark()
    {
        using var document = Page(Named);
        Assert.Single(Find(document, "olo")).Text = "ZZ";
        Assert.Equal("Lorem ipsum dZZr sit", Read(document));
        Assert.Contains(document.Pages[1].Contents, op => op is Aspose.Pdf.Operators.BDC && op.ToString().Contains("/MCID 0"));
    }

    [Theory]
    [InlineData("0 1 -1 0 300 100 Tm")]
    [InlineData("0.8 0.6 -0.6 0.8 100 100 Tm")]
    public void ATextThatFollowsAnotherOnATurnedLineIsReplaced(string matrix)
    {
        using var document = Page($"BT /F1 24 Tf {matrix} (Lorem ) Tj [(ip) -20 (sum )] TJ (dolor) Tj ( sit) Tj ET");
        var absorber = new TextFragmentAbsorber("dolor");
        document.Pages[1].Accept(absorber);
        Assert.Single(absorber.TextFragments).Text = "ZZ";
        var again = new TextFragmentAbsorber();
        document.Pages[1].Accept(again);
        Assert.Equal("Lorem ipsum ZZ sit", string.Concat(again.TextFragments.Select(fragment => fragment.Text)));
    }

    [Theory]
    [InlineData("1 0 0 1 100 100")]
    [InlineData("0 1 -1 0 300 100")]
    [InlineData("0 -1 1 0 300 700")]
    [InlineData("-1 0 0 -1 500 400")]
    [InlineData("0.8 0.6 -0.6 0.8 100 100")]
    public void OfAWordSeveralTimesOnALineOnlyTheOneAskedForIsReplaced(string matrix)
    {
        var content = $"BT /F1 24 Tf {matrix} Tm (Lorem ) Tj 80 Tz (a Lorem sit Lorem ) Tj (amet) Tj ET";
        var results = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            using var document = Page(content);
            Find(document, "Lorem")[i].Text = "ZZ";
            results.Add(string.Concat(document.Pages[1].Contents.OfType<Aspose.Pdf.Operators.ShowText>().Select(show => show.Text)));
        }
        Assert.Equal(["Lorem a Lorem sit ZZ amet", "Lorem a ZZ sit Lorem amet", "ZZ a Lorem sit Lorem amet"], results.OrderBy(text => text, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void OfTwoTurnedLinesSideBySideTheOneAskedForIsReplaced(int index)
    {
        using var document = Page("BT /F1 24 Tf 0 1 -1 0 200 100 Tm (a dolor) Tj 0 1 -1 0 400 100 Tm (a dolor) Tj ET");
        Find(document, "dolor").OrderBy(fragment => fragment.Rectangle!.LLX).ElementAt(index).Text = "ZZ";
        var left = Find(document, "dolor");
        Assert.Equal(index == 0, Assert.Single(left).Rectangle!.LLX > 300);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OfAWordFannedOutFromOnePointTheOneAskedForIsReplaced(int index)
    {
        using var document = Page("BT /F1 24 Tf 1 0 0 1 200 300 Tm (dolor) Tj 0.96593 0.25882 -0.25882 0.96593 200 300 Tm (dolor) Tj "
            + "0.86603 0.5 -0.5 0.86603 200 300 Tm (dolor) Tj ET");
        Find(document, "dolor").OrderBy(fragment => fragment.TextState.Rotation).ElementAt(index).Text = "ZZ";
        var shown = document.Pages[1].Contents.OfType<Aspose.Pdf.Operators.ShowText>().Select(show => show.Text).ToList();
        Assert.Equal(Enumerable.Range(0, 3).Select(i => i == index ? "ZZ" : "dolor"), shown);
    }

    [Fact]
    public void APartOfATextThatFollowsAnotherOnASlantedLineIsReplaced()
    {
        using var document = Page("BT /F1 24 Tf 0.8 0.6 -0.6 0.8 100 100 Tm (dolor ) Tj (a dolor sit) Tj ET");
        Find(document, "dolor").Single(fragment => fragment.Rectangle!.LLX > 150).Text = "ZZ";
        var again = new TextFragmentAbsorber();
        document.Pages[1].Accept(again);
        Assert.Equal("dolor a ZZ sit", string.Concat(again.TextFragments.Select(fragment => fragment.Text)));
    }

    [Fact]
    public void OfTheSameWordTwiceOnATurnedLineTheOneAskedForIsReplaced()
    {
        using var document = Page("BT /F1 24 Tf 0 1 -1 0 300 100 Tm (Lorem ) Tj (ipsum ) Tj (Lorem ) Tj (sit) Tj ET");
        Find(document, "Lorem ").Single(fragment => fragment.Rectangle!.LLY > 200).Text = "ZZ ";
        var again = new TextFragmentAbsorber();
        document.Pages[1].Accept(again);
        Assert.Equal("Lorem ipsum ZZ sit", string.Concat(again.TextFragments.Select(fragment => fragment.Text)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ASegmentOfALevelLineAndOneOfASlantedLineBelowItAreToldApart(int index)
    {
        using var document = Page("BT /F1 7.5 Tf 1 0 0 1 211.6 257.7 Tm (q) Tj 0.95423 0.3323 -0.32887 0.94438 210.6 246.2 Tm (q) Tj ET");
        Find(document, "q").OrderByDescending(fragment => fragment.Rectangle!.LLY).ElementAt(index).Segments[1].Text = "";
        Assert.Equal(index == 1, Assert.Single(Find(document, "q")).Rectangle!.LLY > 250);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OfThreeSlantedLinesOneUnderAnotherTheOneAskedForIsReplaced(int index)
    {
        using var document = Page("BT /F1 10 Tf 0.8 0.6 -0.6 0.8 100 124 Tm (a dolor) Tj 0 -12 Td (a dolor) Tj 0 -12 Td (a dolor) Tj ET");
        Find(document, "dolor").OrderByDescending(fragment => fragment.Rectangle!.LLY).ElementAt(index).Text = "ZZ";
        var shown = document.Pages[1].Contents.OfType<Aspose.Pdf.Operators.ShowText>().Select(show => show.Text).ToList();
        Assert.Equal(Enumerable.Range(0, 3).Select(i => i == index ? "a ZZ" : "a dolor"), shown);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void OfTwoEqualDigitsShownOneByOneOnASlantedLineTheOneAskedForIsReplaced(int index)
    {
        using var document = Page("BT /F1 8 Tf 0.8 0.6 -0.6 0.8 100 124 Tm (9) Tj 4.45 0 Td (0) Tj 4.45 0 Td (0) Tj 4.45 0 Td (5) Tj ET");
        var segments = Find(document, "0").SelectMany(fragment => fragment.Segments).Where(segment => segment.Text == "0").ToList();
        segments.OrderBy(segment => segment.Position!.XIndent).ElementAt(index).Text = "7";
        Assert.Equal(index == 0 ? "9705" : "9075", string.Concat(document.Pages[1].Contents.OfType<Aspose.Pdf.Operators.ShowText>().Select(show => show.Text)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OfOverlappingTurnedLinesTheOneAskedForIsReplaced(int index)
    {
        using var document = Page("BT /F1 34 Tf 0 1 -1 0 300 100 Tm ( x) Tj 0 1 -1 0 301.3 100 Tm ( x) Tj 0 1 -1 0 303.9 100 Tm ( x) Tj ET");
        var segments = Find(document, "x").SelectMany(fragment => fragment.Segments).OrderBy(segment => segment.Position!.XIndent);
        segments.ElementAt(index).Text = "";
        var places = Find(document, "x").Select(fragment => Math.Round(fragment.Rectangle!.LLX - 300, 1)).OrderBy(x => x).ToList();
        Assert.Equal(2, places.Count);
        Assert.Equal(new[] { 2.6, 3.9, 1.3 }[index], places[1] - places[0], 0.11);
    }

    [Theory]
    [InlineData("1 0 0 1")]
    [InlineData("0 1 -1 0")]
    [InlineData("0 -1 1 0")]
    [InlineData("-1 0 0 -1")]
    [InlineData("0.8 0.6 -0.6 0.8")]
    public void ATextOfATurnedLineIsMovedAndReplacedWhereItWasMovedTo(string turn)
    {
        using var document = Page($"BT /F1 24 Tf {turn} 300 300 Tm (dolor) Tj {turn} 305 380 Tm (dolor) Tj ET");
        var fragment = Find(document, "dolor").OrderBy(found => found.Rectangle!.LLY).First();
        var (x, y) = (fragment.Position!.XIndent, fragment.Position.YIndent);
        fragment.Position = new Position(x + 40, y - 30);
        var moved = Find(document, "dolor").OrderBy(found => found.Rectangle!.LLY).First().Position!;
        Assert.Equal(x + 40, moved.XIndent, 0.01);
        Assert.Equal(y - 30, moved.YIndent, 0.01);
        fragment.Text = "ZZ";
        Assert.Single(Find(document, "dolor"));
        Assert.Single(Find(document, "ZZ"));
    }
}
