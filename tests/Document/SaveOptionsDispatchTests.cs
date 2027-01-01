using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>
/// The options given to Save say what is saved, whatever type the caller holds them as. HTML
/// options held in a variable of the base options type wrote a PDF under the name the caller gave
/// its HTML file.
/// </summary>
public class SaveOptionsDispatchTests
{
    private static Document OnePage()
    {
        var doc = new Document();
        doc.Pages.Add().Paragraphs.Add(new TextFragment("Saved as HTML"));
        return doc;
    }

    [Fact]
    public void HtmlOptionsHeldAsTheBaseTypeWriteHtmlToAFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "dispatch-" + Guid.NewGuid().ToString("N") + ".html");
        try
        {
            using (var doc = OnePage())
            {
                SaveOptions options = new HtmlSaveOptions { PartsEmbeddingMode = HtmlSaveOptions.PartsEmbeddingModes.EmbedAllIntoHtml };
                doc.Save(path, options);
            }
            var text = File.ReadAllText(path);
            Assert.StartsWith("<!DOCTYPE html", text);
            Assert.Contains("Saved as HTML", text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void HtmlOptionsHeldAsTheBaseTypeWriteHtmlToAStream()
    {
        using var doc = OnePage();
        using var output = new MemoryStream();
        SaveOptions options = new HtmlSaveOptions { PartsEmbeddingMode = HtmlSaveOptions.PartsEmbeddingModes.EmbedAllIntoHtml };
        doc.Save(output, options);

        var text = Encoding.UTF8.GetString(output.ToArray());
        Assert.DoesNotContain("%PDF-", text.Substring(0, Math.Min(16, text.Length)));
        Assert.Contains("<html", text);
    }
}
