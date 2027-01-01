using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Operators;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A conversion to PDF/A that deletes what it cannot put right takes out the font selections naming no
/// font - "/ -1 Tf" in a text object that shows nothing - and keeps the ones that name one.</summary>
public sealed class PdfANamelessFontSelectionTests
{
    private const double NoSize = -1;

    private static Document Converted(ConvertErrorAction action)
    {
        var source = new Document();
        var page = source.Pages.Add();
        page.Paragraphs.Add(new Aspose.Pdf.Text.TextFragment("a line of the page"));
        var doc = new Document(new MemoryStream(source.ToArray()));
        doc.Pages[1].Contents.Add(new Operator[] { new BT(), new SelectFont(string.Empty, NoSize), new ET() });
        doc = new Document(new MemoryStream(doc.ToArray()));
        Assert.Contains(doc.Pages[1].Contents.OfType<SelectFont>(), tf => tf.Name.Length == 0);
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_A_2U, action));
        return new Document(new MemoryStream(doc.ToArray()));
    }

    [Fact]
    public void ASelectionNamingNoFontIsTakenOutAndTheNamedOnesStay()
    {
        var selections = Converted(ConvertErrorAction.Delete).Pages[1].Contents.OfType<SelectFont>().ToList();
        Assert.NotEmpty(selections);
        Assert.All(selections, tf => Assert.True(tf.Name.Length > 0 && tf.Size > 0));
    }

    [Fact]
    public void AConversionThatDeletesNothingLeavesTheContentAsItIs()
        => Assert.Contains(Converted(ConvertErrorAction.None).Pages[1].Contents.OfType<SelectFont>(), tf => tf.Name.Length == 0);
}
