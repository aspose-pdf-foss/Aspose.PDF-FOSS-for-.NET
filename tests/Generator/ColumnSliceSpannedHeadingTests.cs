using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>A table wider than its page continues its far columns on a page of their own. A
/// heading that spans columns on both sides of that cut, in a row the table repeats on every
/// page, stands over the continued columns too; a spanned cell of an ordinary row shows its text
/// once, where it starts.</summary>
public sealed class ColumnSliceSpannedHeadingTests
{
    private const int Columns = 12;

    [Fact]
    public void TheHeadingOfARepeatedRowStandsOverTheColumnsItsSpanContinuesOn()
    {
        var pages = PageTexts();

        Assert.Equal(2, pages.Count);
        Assert.Contains("Heading 2", pages[0]);
        Assert.Contains("Heading 2", pages[1]);
        Assert.DoesNotContain("Heading 0", pages[1]);
        Assert.DoesNotContain("Heading 1", pages[1]);
    }

    [Fact]
    public void ASpannedCellOfAnOrdinaryRowShowsItsTextWhereItStarts()
    {
        var pages = PageTexts();

        Assert.Contains("Wide data", pages[0]);
        Assert.DoesNotContain("Wide data", pages[1]);
    }

    private static List<string> PageTexts()
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.PageInfo.Margin = new MarginInfo(0.375, 0.375, 0.375, 0.375);
        var table = new Table
        {
            Broken = TableBroken.Vertical,
            ColumnWidths = "116.25 55.8 55.8 55.8 55.8 69.75 69.75 69.75 55.8 55.8 55.8 55.8",
            RepeatingRowsCount = 1,
        };
        var heading = table.Rows.Add();
        for (var i = 0; i < 3; i++) heading.Cells.Add("Heading " + i);
        heading.Cells[1].ColSpan = 5;
        heading.Cells[2].ColSpan = 6;
        for (var r = 0; r < 3; r++)
        {
            var row = table.Rows.Add();
            for (var c = 0; c < Columns; c++) row.Cells.Add($"r{r}c{c}");
        }
        var wide = table.Rows.Add();
        for (var c = 0; c < 6; c++) wide.Cells.Add("d" + c);
        wide.Cells.Add("Wide data").ColSpan = 6;
        page.Paragraphs.Add(table);

        using var reopened = Document.Open(doc.ToArray());
        var texts = new List<string>();
        foreach (var shown in reopened.Pages)
        {
            var absorber = new TextAbsorber();
            shown.Accept(absorber);
            texts.Add(absorber.Text);
        }
        return texts;
    }
}
