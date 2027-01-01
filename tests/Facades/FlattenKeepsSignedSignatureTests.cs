using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Facades;
using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests.Facades;

/// <summary>Flattening a document's annotations folds its fields in with them - but a signature that has been
/// signed stays the field it is, in the facade's flatten and when each annotation is flattened in turn.</summary>
public sealed class FlattenKeepsSignedSignatureTests
{
    private static byte[] SignedForm()
    {
        const string appearance = "<< /Type /XObject /Subtype /Form /BBox [0 0 100 20] /Length 22 >>\nstream\n0 0 100 20 re 0.9 g f\n\nendstream";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R 5 0 R] /SigFlags 3 /DA (/Helv 9 Tf 0 g) >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [4 0 R 5 0 R 8 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (Ada) /P 3 0 R /Rect [50 700 150 720] /AP << /N 7 0 R >> >>",
            "<< /Type /Annot /Subtype /Widget /FT /Sig /T (signature) /V 6 0 R /P 3 0 R /Rect [50 600 150 620] /F 132 /AP << /N 7 0 R >> >>",
            "<< /Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /Contents <00> /ByteRange [0 0 0 0] >>",
            appearance,
            "<< /Type /Annot /Subtype /Square /P 3 0 R /Rect [300 700 350 750] /C [1 0 0] >>",
        };
        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static void AssertOnlyTheSignatureIsLeft(Document flattened)
    {
        var fields = flattened.Form.Fields;
        Assert.Single(fields);
        Assert.IsType<SignatureField>(fields[0]);
        var left = flattened.Pages[1].Annotations.ToList();
        Assert.Single(left);
        Assert.Equal("Sig", left[0].Dict.GetName("FT"));
    }

    [Fact]
    public void TheFacadesFlattenFoldsTheFieldsInButLeavesTheSignedSignature()
    {
        var editor = new PdfAnnotationEditor();
        editor.BindPdf(new MemoryStream(SignedForm()));
        editor.FlatteningAnnotations();
        var saved = new MemoryStream();
        editor.Save(saved);
        AssertOnlyTheSignatureIsLeft(new Document(new MemoryStream(saved.ToArray())));
    }

    [Fact]
    public void FlatteningEachAnnotationLeavesTheSignedSignaturesWidgetOnThePage()
    {
        var doc = new Document(new MemoryStream(SignedForm()));
        foreach (var annotation in doc.Pages[1].Annotations.ToList()) annotation.Flatten();
        var reloaded = new Document(new MemoryStream(doc.ToArray()));
        Assert.Contains(reloaded.Pages[1].Annotations, a => a.Dict.GetName("FT") == "Sig");
        Assert.DoesNotContain(reloaded.Pages[1].Annotations, a => a is SquareAnnotation);
    }
}
