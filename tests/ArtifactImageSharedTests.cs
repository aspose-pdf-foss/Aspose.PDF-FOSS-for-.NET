using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>An artifact added to page after page draws one image: the document holds it once, not once per page.</summary>
public class ArtifactImageSharedTests
{
    // A 2 x 2 picture.
    private const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGNQSDgARAwQCgAgjgUB59mTewAAAABJRU5ErkJggg==";

    [Fact]
    public void ABackgroundOnEveryPageEmbedsItsImageOnce()
    {
        byte[] saved;
        using (var doc = new Document())
        {
            for (var i = 0; i < 3; i++) doc.Pages.Add();
            using var background = new BackgroundArtifact { BackgroundImage = new MemoryStream(Convert.FromBase64String(TinyPng)) };
            foreach (var page in doc.Pages) page.Artifacts.Add(background);
            using var ms = new MemoryStream();
            doc.Save(ms);
            saved = ms.ToArray();
        }

        Assert.Single(Regex.Matches(Encoding.ASCII.GetString(saved), @"/Subtype\s*/Image\b"));
        using var reloaded = Document.Open(saved);
        Assert.All(reloaded.Pages, page => Assert.Single(page.Resources.Images));
    }
}
