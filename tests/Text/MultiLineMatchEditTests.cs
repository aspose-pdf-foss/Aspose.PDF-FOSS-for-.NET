using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A search match that runs from the end of one line onto the start of the next, on a page
/// that states every word in its own text block - a browser's print. Setting the match's text
/// writes each line of the new text where the match's own line starts; it used to write all of it
/// as one run on the first line, empty the second, and draw the line break as a missing glyph.</summary>
public class MultiLineMatchEditTests
{
    private const double Size = 10;
    private const double CharWidth = 6; // Courier at 10 pt
    private const double Left = 60;
    private const double FirstLine = 700;
    private const double SecondLine = 688;
    private const double PageHeight = 792;
    private const double Near = 0.5;
    private const string Bracketed = @"\[(?s)(.*?)\]";

    private static readonly string[] First = ["Sent", " ", "from", " ", "R", "[P", " ", "to", " ", "the"];
    private static readonly string[] Second = ["search", " ", "keywords.]", " ", "Once", " ", "more"];

    private static string Num(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Two lines, one text block a word; <paramref name="flipped"/> draws the page top-down
    /// under a mirrored matrix, each block mirroring its text back.</summary>
    private static Document Build(bool flipped)
    {
        var content = new StringBuilder(flipped ? $"1 0 0 -1 0 {Num(PageHeight)} cm\n" : string.Empty);
        foreach (var (words, y) in new[] { (First, FirstLine), (Second, SecondLine) })
        {
            var x = Left;
            foreach (var word in words)
            {
                var tm = flipped ? $"1 0 0 -1 {Num(x)} {Num(PageHeight - y)}" : $"1 0 0 1 {Num(x)} {Num(y)}";
                content.Append($"BT /F1 {Num(Size)} Tf {tm} Tm ({word}) Tj ET\n");
                x += word.Length * CharWidth;
            }
        }
        var body = content.ToString();
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {body.Length} >>\nstream\n{body}\nendstream",
        };
        var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s), 0, s.Length);
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        ms.Position = 0;
        return new Document(ms);
    }

    private static TextFragment Match(Document doc, string pattern)
    {
        var absorber = new TextFragmentAbsorber(pattern) { TextSearchOptions = new TextSearchOptions(true) };
        doc.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments.Cast<TextFragment>());
    }

    private static Document SavedAndReopened(Document doc)
    {
        var saved = new MemoryStream();
        doc.Save(saved);
        return new Document(saved);
    }

    /// <summary>Where the literal <paramref name="text"/> stands on the page: its left edge and baseline.</summary>
    private static (double X, double Y) Place(Document doc, string text)
    {
        var absorber = new TextFragmentAbsorber(text);
        doc.Pages[1].Accept(absorber);
        var found = Assert.Single(absorber.TextFragments.Cast<TextFragment>());
        return (found.Rectangle!.LLX, found.BaselinePosition!.YIndent);
    }

    private static string PageText(Document doc)
    {
        var all = new TextAbsorber();
        doc.Pages[1].Accept(all);
        return all.Text;
    }

    private static double StartOf(string[] line, string word)
        => Left + line.TakeWhile(w => w != word).Sum(w => w.Length) * CharWidth;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachLineOfTheNewTextIsWrittenOnTheMatchsOwnLine(bool flipped)
    {
        using var doc = Build(flipped);
        var match = Match(doc, Bracketed);
        Assert.Equal("[P to the\r\nsearch keywords.]", match.Text);

        match.Text = match.Text.Replace("[", "").Replace("]", "");

        Assert.Equal("P to the\r\nsearch keywords.", match.Text);
        Assert.Equal(2, match.Segments.Count);
        using var back = SavedAndReopened(doc);
        var first = Place(back, "P to the");
        var second = Place(back, "search keywords.");
        Assert.InRange(first.X, StartOf(First, "[P") - Near, StartOf(First, "[P") + Near);
        Assert.InRange(first.Y, FirstLine - Near, FirstLine + Near);
        Assert.InRange(second.X, Left - Near, Left + Near);
        Assert.InRange(second.Y, SecondLine - Near, SecondLine + Near);
        var text = PageText(back);
        Assert.Contains("Sent from R", text);
        Assert.Contains("Once more", text);
        Assert.DoesNotContain("[", text);
        Assert.DoesNotContain("]", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABackgroundGivenToTheMatchIsDrawnBehindEachOfItsLines(bool flipped)
    {
        using var doc = Build(flipped);
        var match = Match(doc, Bracketed);
        match.Text = match.Text.Replace("[", "").Replace("]", "");
        match.TextState.BackgroundColor = Color.Gray;

        using var back = SavedAndReopened(doc);
        var boxes = back.Pages[1].Contents.OfType<Aspose.Pdf.Operators.Re>().ToList();
        Assert.Equal(2, boxes.Count);
        var widths = boxes.Select(b => b.Width).OrderBy(w => w).ToList();
        Assert.InRange(widths[0], "P to the".Length * CharWidth - 1, "P to the".Length * CharWidth + 1);
        Assert.InRange(widths[1], "search keywords.".Length * CharWidth - 1, "search keywords.".Length * CharWidth + 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABackgroundGivenToAMatchLeftAsItIsLiesBehindEachOfItsLines(bool flipped)
    {
        using var doc = Build(flipped);
        Match(doc, Bracketed).TextState.BackgroundColor = Color.Gray;

        using var back = SavedAndReopened(doc);
        var widths = back.Pages[1].Contents.OfType<Aspose.Pdf.Operators.Re>().Select(b => b.Width).OrderBy(w => w).ToList();
        Assert.Equal(2, widths.Count);
        Assert.InRange(widths[0], "[P to the".Length * CharWidth - 1, "[P to the".Length * CharWidth + 1);
        Assert.InRange(widths[1], "search keywords.]".Length * CharWidth - 1, "search keywords.]".Length * CharWidth + 1);
    }

    [Fact]
    public void TextPastTheMatchsLastLineStaysOnThatLine()
    {
        using var doc = Build(flipped: false);
        var match = Match(doc, Bracketed);

        match.Text = "A\r\nB\r\nC";

        using var back = SavedAndReopened(doc);
        var second = Place(back, "BC");
        Assert.InRange(second.X, Left - Near, Left + Near);
        Assert.InRange(second.Y, SecondLine - Near, SecondLine + Near);
        Assert.InRange(Place(back, "A").Y, FirstLine - Near, FirstLine + Near);
    }

    [Fact]
    public void ALineTheNewTextDoesNotReachIsEmptied()
    {
        using var doc = Build(flipped: false);
        var match = Match(doc, Bracketed);

        match.Text = "gone";

        using var back = SavedAndReopened(doc);
        var text = PageText(back);
        Assert.Contains("Sent from Rgone", text);
        Assert.DoesNotContain("keywords", text);
        Assert.Contains("Once more", text);
    }

    [Fact]
    public void ALineBreakSetIntoAMatchOnOneLineDrawsNoGlyph()
    {
        using var doc = Build(flipped: false);
        var match = Match(doc, "from");

        match.Text = "fr\r\nom";

        using var back = SavedAndReopened(doc);
        var line = new TextFragmentAbsorber();
        back.Pages[1].Accept(line);
        var drawn = string.Concat(line.TextFragments.Cast<TextFragment>().Select(f => f.Text));
        Assert.Contains("from", drawn);
        Assert.DoesNotContain(drawn, c => char.IsControl(c));
    }
}
