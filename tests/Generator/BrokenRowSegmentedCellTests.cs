using Aspose.Pdf;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>A row that may break over pages (<see cref="Row.IsRowBroken"/>) and whose cell text is
/// built of segments is cut at the page end like any other: each page shows the lines of its own
/// slice, in order, inside its margins and in the segments' own face.</summary>
public sealed class BrokenRowSegmentedCellTests
{
    private const int Rows = 4;
    private const int WordsPerRow = 120;
    private const double Margin = 72;

    [Fact]
    public void TheRowContinuesOnTheNextPageWithEveryWordInOrder()
    {
        using var reopened = Reopen(Build(face: null));

        Assert.True(reopened.Pages.Count > 1);
        var words = new List<string>();
        foreach (var page in reopened.Pages)
        {
            var absorber = new TextFragmentAbsorber();
            page.Accept(absorber);
            foreach (var fragment in absorber.TextFragments)
            {
                Assert.True(fragment.Rectangle!.LLY >= Margin - 1, $"text at {fragment.Rectangle.LLY:F1} runs below the bottom margin of page {page.Number}");
                words.AddRange(fragment.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.StartsWith('w')));
            }
        }
        Assert.Equal(Enumerable.Range(0, Rows).SelectMany(r => Enumerable.Range(0, WordsPerRow).Select(w => Word(r, w))), words);
    }

    [Fact]
    public void TheContinuationKeepsTheSegmentsFace()
    {
        var face = FontRepository.OpenFont(new MemoryStream(PdfBuilder.BuildMinimalTrueTypeFont()), FontTypes.TTF);
        using var reopened = Reopen(Build(face));

        Assert.True(reopened.Pages.Count > 1);
        foreach (var page in reopened.Pages)
        {
            var fonts = page.Reader.ResolveDict(page.Reader.ResolveDict(page.Dict.Get("Resources"))?.Get("Font"))!;
            // the faces text is SHOWN in, not the ones the page merely lists
            var shownIn = new HashSet<string>();
            string? selected = null;
            foreach (var op in page.Contents)
            {
                if (op is SelectFont font) selected = font.FontName;
                else if (op is TextShowOperator && selected is not null) shownIn.Add(selected);
            }
            Assert.Contains(shownIn, name => page.Reader.ResolveDict(fonts.Get(name))?.GetName("Subtype") == "Type0");
        }
    }

    private static string Word(int row, int word) => $"w{row}x{word}";

    private static Document Build(Font? face)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        page.PageInfo.Margin = new MarginInfo(Margin, Margin, Margin, Margin);
        var table = new Table { ColumnWidths = "60 200", DefaultCellBorder = new BorderInfo(BorderSide.All, 1f) };
        for (var r = 0; r < Rows; r++)
        {
            var text = new TextFragment();
            for (var w = 0; w < WordsPerRow; w++)
            {
                // (a line break inside a segment keeps the fragment off the flow-as-runs layout)
                var segment = new TextSegment { Text = Word(r, w) + (w == WordsPerRow / 2 ? "\r\n" : " ") };
                if (face is not null) segment.TextState.Font = face;
                text.Segments.Add(segment);
            }
            var row = table.Rows.Add();
            row.IsRowBroken = true;
            row.Cells.Add((r + 1).ToString());
            row.Cells.Add().Paragraphs.Add(text);
        }
        page.Paragraphs.Add(table);
        return doc;
    }

    private static Document Reopen(Document doc)
    {
        using (doc) return Document.Open(doc.ToArray());
    }
}
