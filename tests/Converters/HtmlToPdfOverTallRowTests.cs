using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A table row whose text is taller than a whole page is cut at the page's bottom and carried on, page
/// after page: every line of it is drawn, once, inside the page's margins, and what follows the table follows it.</summary>
public class HtmlToPdfOverTallRowTests
{
    private const int Sentences = 160;
    private const double Tolerance = 0.5;
    private const string Arial = "body { font-family: Arial; font-size: 13px }";
    private const string RuledCells = " td { padding: 4px 6px; border-bottom: 1px solid #ddd }";

    private static string LongText() =>
        string.Join(" ", Enumerable.Range(1, Sentences).Select(i => $"Sentence {i} of the note runs on long enough to fill most of one line.")) + " Lastword";

    private static Document Convert(string css, string cell) => new(new MemoryStream(Encoding.UTF8.GetBytes(
        $"<html><head><style>{css}</style></head><body><p>Before</p><table><tr><td>Note:</td><td>{cell}</td></tr></table><p>Afterwards</p></body></html>")),
        new HtmlLoadOptions());

    /// <summary>Where <paramref name="word"/> stands on <paramref name="page"/>, once per time it is drawn.</summary>
    private static Rectangle[] Found(Page page, string word)
    {
        var absorber = new TextFragmentAbsorber(word);
        page.Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().Select(fragment => fragment.Rectangle).OfType<Rectangle>().ToArray();
    }

    [Theory]
    [InlineData("", "{0}")]
    [InlineData(Arial, "{0}")]
    [InlineData(Arial + RuledCells, "{0}")]
    [InlineData(Arial + RuledCells + " pre { white-space: pre-wrap; font-family: Arial }", "<pre>{0}</pre>")]
    [InlineData(Arial, "<div>{0}</div>")]
    public void ARowTallerThanAPage_IsCarriedOverThePagesItNeeds_EveryLineDrawnOnceInsideTheMargins(string css, string cell)
    {
        using var doc = Convert(css, string.Format(cell, LongText()));
        Assert.True(doc.Pages.Count > 2);
        var sentences = 0;
        foreach (var page in doc.Pages)
        {
            var onPage = Found(page, "Sentence");
            Assert.NotEmpty(onPage);
            sentences += onPage.Length;
            Assert.All(onPage, word => Assert.True(word.LLY >= page.PageInfo.Margin.Bottom - Tolerance));
        }
        Assert.Equal(Sentences, sentences);
        var last = doc.Pages[doc.Pages.Count];
        var end = Assert.Single(Found(last, "Lastword"));
        var after = Assert.Single(Found(last, "Afterwards"));
        Assert.True(after.URY < end.LLY);
        Assert.Single(doc.Pages.SelectMany(page => Found(page, "Note:")));
    }

    [Fact]
    public void ARowThatFitsAPage_MovesToTheNextOneWhole()
    {
        var shortText = string.Join(" ", Enumerable.Range(1, 30).Select(i => $"Sentence {i} of the note runs on long enough to fill most of one line."));
        var filler = string.Concat(Enumerable.Range(1, 40).Select(i => $"<p>Filler {i}</p>"));
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            $"<html><head><style>{Arial}{RuledCells}</style></head><body>{filler}<table><tr><td>Note:</td><td>{shortText}</td></tr></table></body></html>")),
            new HtmlLoadOptions());
        var pagesWithTheRow = doc.Pages.Count(page => Found(page, "Sentence").Length > 0);
        Assert.Equal(1, pagesWithTheRow);
    }
}
