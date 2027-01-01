using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>
/// The HTML of a document states how it prints: a sheet of the page's own size with no margin,
/// the document at the sheet's corner, a new sheet after every page box but the last. A single
/// HTML file of several pages was cut by the browser wherever its own paper ended - the foot of
/// each printed sheet showed the head of the next page.
/// </summary>
public class PdfToHtmlPrintRulesTests
{
    private static string Html(int pages, double width, double height, bool splitIntoPages = false)
    {
        using var doc = new Document();
        for (var i = 0; i < pages; i++)
        {
            var page = doc.Pages.Add();
            page.SetPageSize(width, height);
            page.Paragraphs.Add(new TextFragment("Page " + (i + 1)));
        }
        using var pdf = new MemoryStream();
        doc.Save(pdf);
        using var reopened = new Document(new MemoryStream(pdf.ToArray()));
        // Pages saved to files of their own are written as <stem>1.html, <stem>2.html ... beside a
        // folder of shared parts: the save gets a folder to itself, and every text file in it is read.
        var folder = Path.Combine(Path.GetTempPath(), "print-rules-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            reopened.Save(Path.Combine(folder, "out.html"), new HtmlSaveOptions
            {
                SplitIntoPages = splitIntoPages,
                PartsEmbeddingMode = HtmlSaveOptions.PartsEmbeddingModes.EmbedAllIntoHtml,
            });
            var written = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".html", StringComparison.Ordinal) || f.EndsWith(".css", StringComparison.Ordinal))
                .OrderBy(f => f, StringComparer.Ordinal).ToList();
            Assert.NotEmpty(written);
            return string.Concat(written.Select(File.ReadAllText));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheSheetIsThePagesOwnSize()
    {
        var html = Html(2, 400, 600);

        Assert.Contains("@media print {", html);
        Assert.Contains("@page { size: 400pt 600pt; margin: 0; }", html);
        // The body keeps its margin: a reader laying the file out for paper reads these rules too.
        Assert.DoesNotContain("html, body { margin: 0; }", html);
    }

    [Fact]
    public void EveryPageBoxButTheLastEndsItsSheet()
    {
        var html = Html(3, 400, 600);

        Assert.Contains("div.stl_ { margin: 0; page-break-after: always; break-after: page; }", html);
        Assert.Contains("div.stl_:last-child { page-break-after: auto; break-after: auto; }", html);
        // The rules name the page boxes: there is one per page, each a div of that class.
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html, "<div id=\"page_\\d+\" class=\"stl_ ").Count);
    }

    [Fact]
    public void APageSavedAloneTakesNoPrintRules()
    {
        // One box is one sheet already: nothing to keep apart, and the style sheet stays as it was.
        Assert.DoesNotContain("@page", Html(1, 400, 600));
    }

    [Fact]
    public void PagesSavedToFilesOfTheirOwnTakeNoPrintRules()
        => Assert.DoesNotContain("@page", Html(3, 400, 600, splitIntoPages: true));
}
