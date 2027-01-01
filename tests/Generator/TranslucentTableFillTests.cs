using Aspose.Pdf;
using Aspose.Pdf.Core;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>The alpha of a table's, a row's and a cell's <c>BackgroundColor</c> reaches the page:
/// each fill is painted under its colour's own fill alpha, and what is drawn after it is not. A cell
/// text's own background is a box behind its line, and its colour's alpha is the alpha of its ink.</summary>
public sealed class TranslucentTableFillTests
{
    private const int Alpha = 10;
    private static readonly Color TableColor = Color.FromArgb(Alpha, 255, 0, 0);
    private static readonly Color RowColor = Color.FromArgb(Alpha, 0, 255, 0);
    private static readonly Color CellColor = Color.FromArgb(Alpha, 0, 0, 255);

    [Fact]
    public void TableRowAndCellFillsInAPageHeaderKeepTheirAlpha()
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.Header = new HeaderFooter();
        page.Header.Paragraphs.Add(Grid(rows: 2));

        var fills = Fills(Reopen(doc).Pages[1]);

        Assert.Contains(fills, f => f.Rgb == (1, 0, 0));
        Assert.Contains(fills, f => f.Rgb == (0, 1, 0));
        Assert.Contains(fills, f => f.Rgb == (0, 0, 1));
        Assert.All(fills, f => Assert.Equal(Alpha / 255.0, f.Alpha, 3));
    }

    [Fact]
    public void ATranslucentCellColourLiesOverItsRowsColour()
    {
        using var doc = new Document();
        doc.Pages.Add().Paragraphs.Add(Grid(rows: 1));

        var fills = Fills(Reopen(doc).Pages[1]);

        // the first cell: the row's green under the cell's blue, in one box
        var blue = Assert.Single(fills, f => f.Rgb == (0, 0, 1));
        var under = fills.Take(fills.IndexOf(blue)).Last();
        Assert.Equal((0, 1, 0), under.Rgb);
        Assert.Equal(blue.Box, under.Box);
    }

    [Fact]
    public void TheFillsOfAContinuationPageKeepTheirAlphaAndTheTextStaysOpaque()
    {
        using var doc = new Document();
        doc.Pages.Add().Paragraphs.Add(Grid(rows: 60));

        using var reopened = Reopen(doc);
        Assert.True(reopened.Pages.Count > 1);
        foreach (var page in reopened.Pages)
        {
            var fills = Fills(page, out var textAlphas);
            Assert.NotEmpty(fills);
            Assert.All(fills, f => Assert.Equal(Alpha / 255.0, f.Alpha, 3));
            Assert.NotEmpty(textAlphas);
            Assert.All(textAlphas, a => Assert.Equal(1.0, a));
        }
    }

    [Fact]
    public void AnOpaqueFillSetsNoAlpha()
    {
        using var doc = new Document();
        var table = Grid(rows: 1);
        table.BackgroundColor = Color.Red;
        table.Rows[0].BackgroundColor = null;
        table.Rows[0].Cells[0].BackgroundColor = null;
        doc.Pages.Add().Paragraphs.Add(table);

        using var reopened = Reopen(doc);
        Assert.All(Fills(reopened.Pages[1]), f => Assert.Equal(1.0, f.Alpha));
        Assert.Null(reopened.Reader.ResolveDict(reopened.Reader.ResolveDict(reopened.Pages[1].Dict.Get("Resources"))?.Get("ExtGState")));
    }

    [Fact]
    public void ACellTextsBackgroundIsABoxBehindItsLine()
    {
        using var doc = new Document();
        var table = new Table { ColumnWidths = "150 150" };
        var row = table.Rows.Add();
        var marked = new TextFragment("marked");
        marked.TextState.BackgroundColor = Color.Blue;
        row.Cells.Add().Paragraphs.Add(marked);
        row.Cells.Add().Paragraphs.Add(new TextFragment("plain"));
        doc.Pages.Add().Paragraphs.Add(table);

        using var reopened = Reopen(doc);
        var box = Assert.Single(Fills(reopened.Pages[1], out var textAlphas));

        Assert.Equal((0, 0, 1), box.Rgb);
        Assert.Equal(1.0, box.Alpha);
        var text = new TextFragmentAbsorber("marked");
        reopened.Pages[1].Accept(text);
        var shown = text.TextFragments[1].Rectangle!;
        Assert.Equal(shown.LLX, box.Box.Item1, 1);
        Assert.Equal(shown.Width, box.Box.Item3, 0);
        Assert.InRange(box.Box.Item2, shown.LLY - 1, shown.LLY + 1);
        Assert.Equal(1.1 * marked.TextState.FontSize, box.Box.Item4, 2);
        Assert.All(textAlphas, a => Assert.Equal(1.0, a));
    }

    [Fact]
    public void ATranslucentCellTextAndItsBackgroundKeepTheirAlphaAndTheNextTextIsOpaque()
    {
        const int textAlpha = 100;
        using var doc = new Document();
        var table = new Table { ColumnWidths = "150 150" };
        var row = table.Rows.Add();
        var faint = new TextFragment("faint");
        faint.TextState.BackgroundColor = Color.FromArgb(textAlpha, 0, 0, 0);
        faint.TextState.ForegroundColor = Color.FromArgb(textAlpha, 255, 255, 255);
        row.Cells.Add().Paragraphs.Add(faint);
        row.Cells.Add().Paragraphs.Add(new TextFragment("plain"));
        doc.Pages.Add().Paragraphs.Add(table);

        using var reopened = Reopen(doc);
        var box = Assert.Single(Fills(reopened.Pages[1], out var textAlphas));

        Assert.Equal(textAlpha / 255.0, box.Alpha, 3);
        Assert.Equal(2, textAlphas.Count);
        Assert.Equal(textAlpha / 255.0, textAlphas[0], 3);
        Assert.Equal(1.0, textAlphas[1]);
    }

    private static Table Grid(int rows)
    {
        var table = new Table { BackgroundColor = TableColor, ColumnWidths = "150 150" };
        for (var r = 0; r < rows; r++)
        {
            var row = table.Rows.Add();
            row.FixedRowHeight = 30;
            row.BackgroundColor = RowColor;
            row.Cells.Add().Paragraphs.Add(new TextFragment("first"));
            row.Cells.Add().Paragraphs.Add(new TextFragment("second"));
            row.Cells[0].BackgroundColor = CellColor;
        }
        return table;
    }

    private static Document Reopen(Document doc) => Document.Open(doc.ToArray());

    private static List<((double, double, double) Rgb, double Alpha, (double, double, double, double) Box)> Fills(Page page) =>
        Fills(page, out _);

    /// <summary>Every rectangle fill of the page with its colour and the fill alpha in force, and
    /// the fill alpha under each shown text.</summary>
    private static List<((double, double, double) Rgb, double Alpha, (double, double, double, double) Box)> Fills(
        Page page, out List<double> textAlphas)
    {
        var states = page.Reader.ResolveDict(page.Reader.ResolveDict(page.Dict.Get("Resources"))?.Get("ExtGState"));
        var fills = new List<((double, double, double), double, (double, double, double, double))>();
        textAlphas = [];
        var saved = new Stack<((double, double, double) Rgb, double Alpha)>();
        ((double, double, double) Rgb, double Alpha) now = ((0, 0, 0), 1.0);
        (double, double, double, double) box = default;
        foreach (var op in page.Contents)
        {
            switch (op)
            {
                case GSave: saved.Push(now); break;
                case GRestore: now = saved.Pop(); break;
                case SetRGBColor rgb: now.Rgb = (rgb.R, rgb.G, rgb.B); break;
                case GS gs when page.Reader.ResolveDict(states?.Get(gs.Name))?.Get("ca") is PdfReal alpha: now.Alpha = alpha.Value; break;
                case Re re: box = (re.X, re.Y, re.Width, re.Height); break;
                case Fill: fills.Add((now.Rgb, now.Alpha, box)); break;
                case ShowText: textAlphas.Add(now.Alpha); break;
            }
        }
        return fills;
    }
}
