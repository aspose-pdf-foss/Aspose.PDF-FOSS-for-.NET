using System.Text;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>A file attached to a page under a PDF/A part 2 conversion: the part admits an attached PDF document, so
/// its annotation stays where it is; a file of another kind cannot conform and goes.</summary>
public class PdfAPartTwoAttachmentTests
{
    private static (Document Converted, string Log, bool Verdict) Convert(ConvertErrorAction action, bool withText)
    {
        using var document = Document.Open(PdfBuilder.BuildMinimal());
        var annotations = document.Pages[1].Annotations;
        annotations.AddFileAttachmentAnnotation(new Rectangle(100, 700, 120, 720), "the plan", "plan.pdf",
            PdfBuilder.BuildMinimal());
        if (withText)
            annotations.AddFileAttachmentAnnotation(new Rectangle(140, 700, 160, 720), "the notes", "notes.txt",
                Encoding.ASCII.GetBytes("plain notes"));
        using var log = new MemoryStream();
        var verdict = document.Convert(new PdfFormatConversionOptions(log, PdfFormat.PDF_A_2B, action));
        var saved = new MemoryStream();
        document.Save(saved);
        return (new Document(new MemoryStream(saved.ToArray())), Encoding.UTF8.GetString(log.ToArray()), verdict);
    }

    private static List<string> AttachedNames(Document document)
    {
        var names = new List<string>();
        foreach (Annotation annotation in document.Pages[1].Annotations)
            if (annotation is FileAttachmentAnnotation attachment) names.Add(attachment.File?.Name ?? string.Empty);
        return names;
    }

    [Fact]
    public void AnAttachedPdfStaysOnItsPage()
    {
        var (converted, _, verdict) = Convert(ConvertErrorAction.Delete, withText: false);
        using (converted)
        {
            Assert.True(verdict);
            Assert.Equal(new[] { "plan.pdf" }, AttachedNames(converted));
            Assert.Empty(converted.EmbeddedFiles);
            Assert.True(converted.Validate(new PdfFormatConversionOptions(PdfFormat.PDF_A_2B)));
        }
    }

    [Fact]
    public void AnAttachedFileThatIsNoPdfGoesAndIsReported()
    {
        var (converted, log, verdict) = Convert(ConvertErrorAction.Delete, withText: true);
        using (converted)
        {
            Assert.True(verdict);
            Assert.Equal(new[] { "plan.pdf" }, AttachedNames(converted));
            Assert.Empty(converted.EmbeddedFiles);
            Assert.Contains("6.8", log);
        }
    }

    [Fact]
    public void LeftInPlaceAFileThatIsNoPdfFailsTheConversion()
    {
        var (converted, _, verdict) = Convert(ConvertErrorAction.None, withText: true);
        using (converted)
        {
            Assert.False(verdict);
            Assert.Equal(2, AttachedNames(converted).Count);
        }
    }
}
