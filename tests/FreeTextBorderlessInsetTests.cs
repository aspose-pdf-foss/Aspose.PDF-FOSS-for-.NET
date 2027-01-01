using Aspose.Pdf.Annotations;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>Where a free text annotation's first line starts once the annotation is flattened into its page.</summary>
public class FreeTextBorderlessInsetTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TheLineStartsTwoPointsInFromTheBoxEdge(int borderWidth)
    {
        var saved = new MemoryStream();
        using (var document = new Document())
        {
            var page = document.Pages.Add();
            var note = new FreeTextAnnotation(page, new Rectangle(100, 700, 400, 730),
                new DefaultAppearance("Helvetica", 8, System.Drawing.Color.Black))
            {
                Contents = "Document Accepted",
            };
            note.Border = new Border(note) { Width = borderWidth };
            page.Annotations.Add(note);
            note.Flatten();
            document.Save(saved);
        }

        using var flattened = new Document(new MemoryStream(saved.ToArray()));
        var absorber = new TextFragmentAbsorber("Document Accepted");
        absorber.Visit(flattened.Pages[1]);
        Assert.Equal(102, absorber.TextFragments[1]!.Position!.XIndent, 3);
    }
}
