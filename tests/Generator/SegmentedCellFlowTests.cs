using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>A cell text built of segments flows as one text: two segments with no space between
/// them are one word, so the second goes on where the first ends even when the word is wider than
/// the cell; the fragment's own empty first segment and the line break the text closes on open no
/// line of their own.</summary>
public sealed class SegmentedCellFlowTests
{
    private const int Letters = 60;
    private const double FontSize = 10;

    [Fact]
    public void TwoSegmentsThatTouchShareTheLineTheFirstEndsOn()
    {
        var lines = Lines(closingBreak: false, out _);

        Assert.All(lines[0].Text, c => Assert.Equal('A', c));
        Assert.Contains(lines, l => l.Text.Contains('A') && l.Text.Contains('B'));
        Assert.Equal(2 * Letters, lines.Sum(l => l.Text.Length));
    }

    [Fact]
    public void TheTextStartsOnTheCellsFirstLine()
    {
        var lines = Lines(closingBreak: false, out var cell);

        Assert.InRange(cell.URY - lines[0].Baseline, 0, FontSize + 3);
    }

    [Fact]
    public void TheLineBreakTheTextClosesOnAddsNoLine()
    {
        Lines(closingBreak: false, out var plain);
        Lines(closingBreak: true, out var closed);

        Assert.Equal(plain.Height, closed.Height, 2);
    }

    /// <summary>The cell's text lines from the top down, and the cell's box.</summary>
    private static List<(string Text, double Baseline)> Lines(bool closingBreak, out Rectangle cell)
    {
        using var doc = new Document();
        var table = new Table { ColumnWidths = "200", DefaultCellBorder = new BorderInfo(BorderSide.All, 1f) };
        var text = new TextFragment();
        text.Segments.Add(new TextSegment { Text = new string('A', Letters) });
        text.Segments.Add(new TextSegment { Text = new string('B', Letters) + (closingBreak ? "\r\n" : string.Empty) });
        var box = table.Rows.Add().Cells.Add();
        box.Paragraphs.Add(text);
        doc.Pages.Add().Paragraphs.Add(table);
        using var reopened = Document.Open(doc.ToArray());
        cell = box.Rect!;

        var absorber = new TextFragmentAbsorber();
        reopened.Pages[1].Accept(absorber);
        return absorber.TextFragments
            .Where(f => f.Text.Length > 0)
            .GroupBy(f => Math.Round(f.Position!.YIndent, 1))
            .OrderByDescending(g => g.Key)
            .Select(g => (string.Concat(g.OrderBy(f => f.Position!.XIndent).Select(f => f.Text)), g.Key))
            .ToList();
    }
}
