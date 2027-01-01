using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>The notes raised in table cells stand in the band at the foot of their page, and the
/// tables' rows end above that band: the band already on the page and the notes a table's own
/// first page raises both lift the floor its rows are laid to. A note whose mark lands on a later
/// page of its table is printed on that page, and the floor of one page is not the floor of the next. Notes without a mark of their own are
/// numbered 1, 2, 3 through the document.</summary>
public sealed class TableFootnoteBandTests
{
    private const int Tables = 14;
    private const int RowsPerTable = 7;

    [Fact]
    public void TheRowsOfEveryPageEndAboveItsNotes()
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.PageInfo.Margin = new MarginInfo(25, 25, 25, 25);
        for (var t = 0; t < Tables; t++)
        {
            var table = new Table { ColumnWidths = "60 200", RepeatingRowsCount = 1 };
            var heading = new TextFragment("Table " + t) { FootNote = new Note("Remark" + t) };
            table.Rows.Add().Cells.Add().Paragraphs.Add(heading);
            for (var r = 0; r < RowsPerTable; r++)
            {
                var row = table.Rows.Add();
                row.Cells.Add($"cell {t}.{r}");
                row.Cells.Add("value");
            }
            page.Paragraphs.Add(table);
        }

        using var reopened = Document.Open(doc.ToArray());

        var pagesWithNotes = 0;
        foreach (var shown in reopened.Pages)
        {
            var absorber = new TextFragmentAbsorber();
            shown.Accept(absorber);
            var notes = absorber.TextFragments.Where(f => f.Text.StartsWith("Remark")).ToList();
            var rows = absorber.TextFragments.Where(f => f.Text.StartsWith("cell") || f.Text.StartsWith("Table")).ToList();
            if (notes.Count == 0) continue;
            pagesWithNotes++;
            Assert.NotEmpty(rows);
            var bandTop = notes.Max(f => f.Rectangle!.URY);
            Assert.True(bandTop < shown.PageInfo.Height / 2, $"page {shown.Number}: the notes stand at {bandTop:F1}, not at the foot of the page");
            var lowestRow = rows.Min(f => f.Rectangle!.LLY);
            Assert.True(lowestRow >= bandTop - 0.5, $"page {shown.Number}: a row at {lowestRow:F1} stands in the note band, whose top is {bandTop:F1}");
        }
        Assert.True(reopened.Pages.Count >= 2);
        Assert.Equal(reopened.Pages.Count, pagesWithNotes);
    }

    [Fact]
    public void ANoteRaisedOnALaterPageOfATableIsPrintedOnThatPage()
    {
        const int rows = 150;
        var noted = new[] { 3, 70, 130 };
        using var doc = new Document();
        var table = new Table { ColumnWidths = "100 200" };
        for (var r = 0; r < rows; r++)
        {
            var row = table.Rows.Add();
            var text = new TextFragment("row" + r);
            if (noted.Contains(r)) text.FootNote = new Note("Remark" + r);
            row.Cells.Add().Paragraphs.Add(text);
            row.Cells.Add("value");
        }
        doc.Pages.Add().Paragraphs.Add(table);

        using var reopened = Document.Open(doc.ToArray());

        Assert.True(reopened.Pages.Count >= 2);
        foreach (var r in noted)
        {
            var pagesWithRow = reopened.Pages.Where(page => Found(page, $"row{r}\\b").Count > 0).Select(page => page.Number).ToList();
            var pagesWithNote = reopened.Pages.Where(page => Found(page, $"Remark{r}\\b").Count > 0).Select(page => page.Number).ToList();
            Assert.Single(pagesWithRow);
            Assert.Equal(pagesWithRow, pagesWithNote);
        }
        Assert.Contains(reopened.Pages, page => page.Number > 1 && Found(page, "Remark").Count > 0);
    }

    [Fact]
    public void TheNotesOfOnePageDoNotShortenTheNextPageOfTheTable()
    {
        const double margin = 25;
        const int notes = 12;
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.PageInfo.Margin = new MarginInfo(margin, margin, margin, margin);
        var table = new Table { ColumnWidths = "100 200" };
        for (var r = 0; r < 200; r++)
        {
            var row = table.Rows.Add();
            var text = new TextFragment("row" + r);
            if (r < notes) text.FootNote = new Note("Remark" + r);
            row.Cells.Add().Paragraphs.Add(text);
            row.Cells.Add("value");
        }
        page.Paragraphs.Add(table);

        using var reopened = Document.Open(doc.ToArray());

        var first = Found(reopened.Pages[1], "row\\d+").Min(f => f.Rectangle!.LLY);
        var second = Found(reopened.Pages[2], "row\\d+").Min(f => f.Rectangle!.LLY);
        Assert.True(first > margin + 5 * notes, $"the first page's rows end at {first:F1}, inside its {notes} notes");
        Assert.InRange(second, margin - 1, margin + 20);
    }

    [Fact]
    public void TheNotesOfADocumentAreNumberedThroughItsPagesAndTables()
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.Paragraphs.Add(new TextFragment("opening"));
        page.Paragraphs.Add(new TextFragment("second") { FootNote = new Note("RemarkA") });
        var table = new Table { ColumnWidths = "100 200" };
        for (var r = 0; r < 100; r++)
        {
            var row = table.Rows.Add();
            var text = new TextFragment("row" + r);
            if (r is 2 or 90) text.FootNote = new Note(r == 2 ? "RemarkB" : "RemarkC");
            row.Cells.Add().Paragraphs.Add(text);
            row.Cells.Add("value");
        }
        page.Paragraphs.Add(table);
        page.Paragraphs.Add(new TextFragment("closing") { FootNote = new Note("RemarkD") });
        var next = doc.Pages.Add();
        next.Paragraphs.Add(new TextFragment("another page") { FootNote = new Note("RemarkE") });

        using var reopened = Document.Open(doc.ToArray());

        // each note's line in the band opens with its number
        var numbers = new Dictionary<string, string>();
        foreach (var shown in reopened.Pages)
        {
            var absorber = new TextAbsorber();
            shown.Accept(absorber);
            foreach (System.Text.RegularExpressions.Match line in System.Text.RegularExpressions.Regex.Matches(absorber.Text, @"(\d+)\s*(Remark[A-E])"))
                numbers[line.Groups[2].Value] = line.Groups[1].Value;
        }
        Assert.Equal(new[] { "1", "2", "3", "4", "5" }, new[] { "RemarkA", "RemarkB", "RemarkC", "RemarkD", "RemarkE" }.Select(note => numbers[note]));
    }

    private static List<TextFragment> Found(Page page, string pattern)
    {
        var absorber = new TextFragmentAbsorber(new System.Text.RegularExpressions.Regex(pattern), new TextSearchOptions(true));
        page.Accept(absorber);
        return absorber.TextFragments.ToList();
    }
}
