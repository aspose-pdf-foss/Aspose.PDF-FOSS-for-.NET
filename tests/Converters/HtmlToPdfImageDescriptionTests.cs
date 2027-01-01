using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>What an image of the markup says it shows (its `alt`) goes into the page with the picture and becomes the
/// alternate description of the figure a later tagging makes of it.</summary>
public class HtmlToPdfImageDescriptionTests : IDisposable
{
    private const string RedPicture = "iVBORw0KGgoAAAANSUhEUgAAAAQAAAACCAIAAADwyuo0AAAAEElEQVR4nGP4z8AARwzIHABvqgf5gNwAKAAAAABJRU5ErkJggg==";
    private const string BluePicture = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAD0lEQVR4nGNgYPgPRmAKABf2A/1+6zfzAAAAAElFTkSuQmCC";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "image-alt-" + Guid.NewGuid().ToString("N"));

    public HtmlToPdfImageDescriptionTests()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(Path.Combine(_folder, "red.png"), Convert.FromBase64String(RedPicture));
        File.WriteAllBytes(Path.Combine(_folder, "blue.png"), Convert.FromBase64String(BluePicture));
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private Document Import(string body)
    {
        var html = "<!DOCTYPE html><html><body><h1>A heading</h1><p>A paragraph of the page.</p>" + body + "</body></html>";
        return new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions(_folder + Path.DirectorySeparatorChar));
    }

    private static string PageContent(Document doc)
    {
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        using var back = new Document(saved);
        return string.Join("\n", back.Pages[1].Contents.Cast<Operator>().Select(o => o.ToString()));
    }

    /// <summary>The alternate descriptions of the document's figures, in tree order, as a reader of the saved file finds them.</summary>
    private static List<string> FigureDescriptions(Document doc)
    {
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        using var back = new Document(saved);
        var reader = back.Reader;
        var found = new List<string>();
        var seen = new HashSet<object>();
        void Walk(Aspose.Pdf.Core.PdfObject? node)
        {
            var resolved = reader.Resolve(node);
            if (resolved is Aspose.Pdf.Core.PdfArray kids) { foreach (var kid in kids) Walk(kid); return; }
            if (resolved is not Aspose.Pdf.Core.PdfDictionary element || !seen.Add(element)) return;
            if (element.GetName("S") == "Figure")
                found.Add(reader.Resolve(element.Get("Alt")) is Aspose.Pdf.Core.PdfString text ? text.ToText() : "");
            Walk(element.Get("K"));
        }
        Walk(reader.ResolveDict(reader.Catalog.Get("StructTreeRoot"))?.Get("K"));
        return found;
    }

    [Fact]
    public void ADescribedPictureIsMarkedWithWhatItShows()
    {
        using var doc = Import("<img width=\"200\" height=\"100\" src=\"red.png\" alt=\"A red bar\">");
        var content = PageContent(doc);
        Assert.Contains("Figure", content);
        Assert.Contains("BDC", content);
    }

    [Fact]
    public void APictureThatSaysNothingStaysAsItWas()
    {
        using var plain = Import("<img width=\"200\" height=\"100\" src=\"red.png\">");
        using var empty = Import("<img width=\"200\" height=\"100\" src=\"red.png\" alt=\"\">");
        Assert.DoesNotContain("BDC", PageContent(plain));
        Assert.DoesNotContain("BDC", PageContent(empty));
    }

    [Theory]
    [InlineData(PdfFormat.PDF_A_2A)]
    [InlineData(PdfFormat.PDF_UA_1)]
    public void TheFigureOfATaggingConversionCarriesTheDescription(PdfFormat format)
    {
        using var doc = Import("<img width=\"200\" height=\"100\" src=\"red.png\" alt=\"A red bar &amp; more\"><p>Between.</p><img width=\"120\" height=\"120\" src=\"blue.png\" alt=\"Синій квадрат\">");
        doc.Convert(new PdfFormatConversionOptions(format) { ErrorAction = ConvertErrorAction.Delete });
        Assert.Equal(new[] { "A red bar & more", "Синій квадрат" }, FigureDescriptions(doc));
    }

    [Fact]
    public void OnePictureUsedTwiceKeepsEachUsesOwnDescription()
    {
        using var doc = Import("<img width=\"200\" height=\"100\" src=\"red.png\" alt=\"First use\"><p>Between.</p><img width=\"200\" height=\"100\" src=\"red.png\"><p>Again.</p><img width=\"200\" height=\"100\" src=\"red.png\" alt=\"Third use\">");
        doc.Convert(new PdfFormatConversionOptions(PdfFormat.PDF_A_2A) { ErrorAction = ConvertErrorAction.Delete });
        Assert.Equal(new[] { "First use", "", "Third use" }, FigureDescriptions(doc));
    }

    [Fact]
    public void ThePagesAddedToAnotherDocumentKeepTheDescription()
    {
        // the reported flow: the import's pages go into a new document, which is given a title and a language and converted
        using var source = Import("<img width=\"200\" height=\"100\" src=\"red.png\" alt=\"A red bar\">");
        using var doc = new Document();
        doc.Pages.Add(source.Pages);
        doc.TaggedContent.SetTitle("Tagged document");
        doc.TaggedContent.SetLanguage("en-US");
        doc.Convert(new PdfFormatConversionOptions(PdfFormat.PDF_A_2A) { ErrorAction = ConvertErrorAction.Delete });
        Assert.Equal(new[] { "A red bar" }, FigureDescriptions(doc));
    }

    [Fact]
    public void APictureGivenAsDataInTheMarkupIsDescribedToo()
    {
        using var doc = Import("<img width=\"200\" height=\"100\" src=\"data:image/png;base64," + RedPicture + "\" alt=\"Carried in the page\">");
        doc.Convert(new PdfFormatConversionOptions(PdfFormat.PDF_A_2A) { ErrorAction = ConvertErrorAction.Delete });
        Assert.Equal(new[] { "Carried in the page" }, FigureDescriptions(doc));
    }

    [Fact]
    public void APictureAddedToAPageOutsideAConversionIsNoFigure()
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.AddImage(Convert.FromBase64String(RedPicture), new Rectangle(100, 100, 200, 150));
        Assert.DoesNotContain("Alt", PageContent(doc));
    }
}
