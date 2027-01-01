using System.Text;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>Hebrew a document is built with is drawn from right to left, line by line, wherever the text is put,
/// and is found by the word it was given: it was drawn with its letters from left to right, mirrored, and a
/// search for the word found nothing.</summary>
public class HebrewDrawingOrderTests
{
    private const string Shalom = "\u05E9\u05DC\u05D5\u05DD";
    private const string Olam = "\u05E2\u05D5\u05DC\u05DD";

    private static readonly byte[] Face = TrueTypeFaceBuilder.WithHebrewLetters();

    private static TextFragment Fragment(string text)
    {
        var fragment = new TextFragment(text);
        fragment.TextState.Font = FontRepository.OpenFont(new MemoryStream(Face), FontTypes.TTF);
        return fragment;
    }

    private static Document Saved(Action<Page> fill)
    {
        var stream = new MemoryStream();
        using (var document = new Document())
        {
            fill(document.Pages.Add());
            document.Save(stream);
        }
        return new Document(new MemoryStream(stream.ToArray()));
    }

    /// <summary>The characters of page 1 as they stand, left to right, a line of text a line of the page. For lines
    /// of more than Hebrew: the boxes of a fragment of Hebrew alone are listed from the left, its text is not.</summary>
    private static string Drawn(Document document)
    {
        var absorber = new TextFragmentAbsorber();
        document.Pages[1].Accept(absorber);
        var marks = new List<(double X, double Y, char Mark)>();
        foreach (var fragment in absorber.TextFragments)
            foreach (var segment in fragment.Segments)
                for (var i = 0; i < segment.Text.Length && i < segment.Characters.Count; i++)
                    marks.Add((segment.Characters[i + 1].Rectangle.LLX, Math.Round(segment.Characters[i + 1].Rectangle.LLY), segment.Text[i]));
        return string.Join("\n", marks.GroupBy(m => m.Y).OrderByDescending(line => line.Key)
            .Select(line => string.Concat(line.OrderBy(m => m.X).Select(m => m.Mark)).Trim()));
    }

    /// <summary>The glyphs page 1 shows, in the order it shows them, as the characters the face has them for.</summary>
    private static string Shown(Document document)
    {
        const int alefGlyph = 'A' + 1 - 32;
        var content = Encoding.ASCII.GetString(document.Pages[1].GetContentStreamBytes()!);
        var shown = new StringBuilder();
        foreach (System.Text.RegularExpressions.Match show in System.Text.RegularExpressions.Regex.Matches(content, "<([0-9A-Fa-f]+)>"))
        {
            var glyphs = show.Groups[1].Value;
            for (var i = 0; i + 4 <= glyphs.Length; i += 4)
            {
                var glyph = System.Convert.ToInt32(glyphs.Substring(i, 4), 16);
                shown.Append((char)(glyph is >= alefGlyph and <= alefGlyph + 26 ? 0x5D0 + glyph - alefGlyph : glyph + 31));
            }
            shown.Append('\n');
        }
        return shown.ToString();
    }

    private static string Reversed(string word) => string.Concat(word.Reverse());

    private static int Found(Document document, string word)
    {
        var absorber = new TextFragmentAbsorber(word);
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments.Count;
    }

    public static TheoryData<string> Places() => ["paragraph", "cell", "builder", "floating box", "text paragraph", "stamp"];

    private static void Put(Page page, string place, TextFragment fragment)
    {
        switch (place)
        {
            case "paragraph":
                page.Paragraphs.Add(fragment);
                break;
            case "cell":
                var table = new Table { ColumnWidths = "300" };
                table.Rows.Add().Cells.Add().Paragraphs.Add(fragment);
                page.Paragraphs.Add(table);
                break;
            case "builder":
                fragment.Position = new Position(100, 600);
                new TextBuilder(page).AppendText(fragment);
                break;
            case "floating box":
                var box = new FloatingBox(300, 100);
                box.Paragraphs.Add(fragment);
                page.Paragraphs.Add(box);
                break;
            case "text paragraph":
                var paragraph = new TextParagraph { Rectangle = new Rectangle(100, 400, 400, 700) };
                paragraph.AppendLine(fragment);
                new TextBuilder(page).AppendParagraph(paragraph);
                break;
            case "stamp":
                var stamp = new TextStamp(fragment.Text) { XIndent = 100, YIndent = 600 };
                stamp.TextState.Font = fragment.TextState.Font;
                page.AddStamp(stamp);
                break;
        }
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void ALineIsDrawnFromRightToLeft(string place)
    {
        using var document = Saved(page => Put(page, place, Fragment($"{Shalom} 12 abc {Olam}")));
        Assert.Equal($"{Reversed(Olam)} abc 12 {Reversed(Shalom)}", Drawn(document));
        Assert.Equal(1, Found(document, Shalom));
        Assert.Equal(1, Found(document, Olam));
    }

    [Theory]
    [InlineData("paragraph")]
    [InlineData("cell")]
    public void EachLineIsOrderedOnItsOwn(string place)
    {
        using var document = Saved(page => Put(page, place, Fragment($"{Shalom} 1\n{Olam} 2")));
        Assert.Equal($"1 {Reversed(Shalom)}\n2 {Reversed(Olam)}", Drawn(document));
    }

    [Theory]
    [InlineData(HorizontalAlignment.Left)]
    [InlineData(HorizontalAlignment.Justify)]
    public void AWrappedParagraphIsReadLineByLine(HorizontalAlignment alignment)
    {
        const int words = 40;
        using var document = Saved(page =>
        {
            var fragment = Fragment(string.Join(" ", Enumerable.Range(10, words).Select(i => $"{Shalom} {i}")));
            fragment.HorizontalAlignment = alignment;
            page.Paragraphs.Add(fragment);
        });
        var lines = Drawn(document).Split('\n');
        Assert.True(lines.Length > 1);
        // the numbers rise from right to left, and on from line to line
        var numbers = lines.SelectMany(line => line.Split([' '], StringSplitOptions.RemoveEmptyEntries).Where(word => char.IsDigit(word[0])).Reverse());
        Assert.Equal(Enumerable.Range(10, words), numbers.Select(int.Parse));
        Assert.Equal(words, Found(document, Shalom));
    }

    [Fact]
    public void AContentsEntryIsDrawnFromRightToLeft()
    {
        using var document = Saved(page =>
        {
            page.TocInfo = new TocInfo { Title = Fragment(Olam) };
            var heading = new Heading(1) { TocPage = page, IsInList = true };
            var segment = new TextSegment(Shalom);
            segment.TextState.Font = FontRepository.OpenFont(new MemoryStream(Face), FontTypes.TTF);
            heading.Segments.Add(segment);
            page.Paragraphs.Add(heading);
        });
        var shown = Shown(document);
        Assert.Contains(Reversed(Olam), shown);
        Assert.Contains(Reversed(Shalom), shown);
        Assert.DoesNotContain(Olam, shown);
        Assert.DoesNotContain(Shalom, shown);
    }

    [Theory]
    [InlineData("abc 12", "abc 12")]
    [InlineData(Shalom + " (" + Olam + ")", "(\u05DD\u05DC\u05D5\u05E2) \u05DD\u05D5\u05DC\u05E9")]
    [InlineData("abc " + Shalom + " def ", "def \u05DD\u05D5\u05DC\u05E9 abc ")]
    [InlineData("\u0633\u0644\u0627\u0645 " + Shalom, "\u0633\u0644\u0627\u0645 " + Shalom)]
    public void OnlyLinesOfHebrewAreReordered(string text, string drawn) =>
        Assert.Equal(drawn, BidiReorderer.HebrewToVisual(text));
}
