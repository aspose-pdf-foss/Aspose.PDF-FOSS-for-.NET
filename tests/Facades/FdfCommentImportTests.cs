using System.IO;
using System.Linq;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Facades;

/// <summary>Comments imported from an FDF file through the form facade: each note lands on the page its /Page
/// addresses with its text, and its popup is an annotation of the page as well - listed once in the page's /Annots,
/// the note's /Popup and the popup's /Parent naming each other - since a page's /Annots holds every annotation
/// associated with the page (ISO 32000-1, table 30), its popups included.</summary>
public class FdfCommentImportTests
{
    private const string Fdf = "%FDF-1.4\n"
        + "1 0 obj\n<< /FDF << /Annots [2 0 R 3 0 R 4 0 R 5 0 R] >> >>\nendobj\n"
        + "2 0 obj\n<< /Subtype /Text /Page 0 /Rect [100 400 120 418] /Contents (First note\\r) /Popup 3 0 R >>\nendobj\n"
        + "3 0 obj\n<< /Subtype /Popup /Page 0 /Rect [300 340 450 418] /Parent 2 0 R /Open false >>\nendobj\n"
        + "4 0 obj\n<< /Subtype /Text /Page 0 /Rect [100 300 120 318] /Popup 5 0 R >>\nendobj\n"
        + "5 0 obj\n<< /Subtype /Popup /Page 0 /Rect [300 240 450 318] /Parent 4 0 R /Open true >>\nendobj\n"
        + "trailer\n<< /Root 1 0 R >>\n%%EOF\n";

    [Fact]
    public void ImportFdf_NotesAndTheirPopupsLandOnThePage()
    {
        using var saved = new MemoryStream();
        using (var blank = new Document())
        {
            blank.Pages.Add();
            using var form = new Aspose.Pdf.Facades.Form();
            form.BindPdf(blank);
            form.ImportFdf(new MemoryStream(Compat.Latin1.GetBytes(Fdf)));
            form.Save(saved);
        }

        using var doc = new Document(new MemoryStream(saved.ToArray()));
        var annotations = doc.Pages[1].Annotations.Cast<Annotation>().ToList();
        Assert.Equal(new[] { "Text", "Popup", "Text", "Popup" }, annotations.Select(a => a.Dict.GetName("Subtype")));
        Assert.Equal("First note\r", annotations[0].Contents);
        Assert.Null(annotations[2].Contents);

        var annots = Assert.IsType<PdfArray>(doc.Reader.Resolve(doc.Pages[1].Dict.Get("Annots")));
        var refs = annots.OfType<PdfIndirectRef>().Select(r => r.ObjectNumber).ToList();
        Assert.Equal(4, refs.Distinct().Count());
        for (var note = 0; note < 4; note += 2)
        {
            var popupRef = Assert.IsType<PdfIndirectRef>(annotations[note].Dict.Get("Popup"));
            var parentRef = Assert.IsType<PdfIndirectRef>(annotations[note + 1].Dict.Get("Parent"));
            Assert.Equal(refs[note + 1], popupRef.ObjectNumber);
            Assert.Equal(refs[note], parentRef.ObjectNumber);
        }
        Assert.All(annotations, a => Assert.Null(a.Dict.Get("Page")));
    }
}
