using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Operators;
using Xunit;

namespace Aspose.Pdf.Tests.Stamps;

/// <summary>One open stream stamps page after page: each stamp made from it reads the PDF from the stream's start,
/// wherever the stamp before it left the stream.</summary>
public sealed class PageStampFromOneStreamTests
{
    private const int Pages = 3;

    [Fact]
    public void AStreamReadToItsEndStampsTheNextPageToo()
    {
        var source = new Document();
        source.Pages.Add().Paragraphs.Add(new Aspose.Pdf.Text.TextFragment("stamped"));
        using var stream = new MemoryStream(source.ToArray());
        var target = new Document();
        for (var i = 0; i < Pages; i++) target.Pages.Add();
        // (the first stamp leaves the stream at its end - where the second found no PDF in what was left of it)
        for (var number = 1; number <= Pages; number++) target.Pages[number].AddStamp(new PdfPageStamp(stream, 1));
        var saved = new Document(new MemoryStream(target.ToArray()));
        Assert.All(saved.Pages.Cast<Page>(), page => Assert.Contains(page.Contents, op => op is Do));
    }
}
