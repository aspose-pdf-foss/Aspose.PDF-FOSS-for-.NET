using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Core;
using Aspose.Pdf.Operators;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A field of a tagged document is flattened into the structure: the content its appearance becomes
/// is a marked-content sequence of the field's own structure element, which names it where it named the widget.</summary>
public sealed class FlattenTaggedFormTests
{
    private static Document TaggedForm()
    {
        const string content = "/P <</MCID 0>> BDC BT /F1 12 Tf 50 750 Td (Name:) Tj ET EMC";
        const string appearance = "0.9 g 0 0 100 20 re f";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [5 0 R] >> /StructTreeRoot 7 0 R /MarkInfo << /Marked true >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Annots [5 0 R] /StructParents 0 /Resources << /Font << /F1 12 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (Ada) /P 3 0 R /Rect [100 745 200 765] /StructParent 1 /AP << /N 6 0 R >> >>",
            $"<< /Type /XObject /Subtype /Form /BBox [0 0 100 20] /Length {appearance.Length} >>\nstream\n{appearance}\nendstream",
            "<< /Type /StructTreeRoot /K 8 0 R /ParentTree 11 0 R /ParentTreeNextKey 2 >>",
            "<< /Type /StructElem /S /Document /P 7 0 R /K [9 0 R 10 0 R] >>",
            "<< /Type /StructElem /S /P /P 8 0 R /Pg 3 0 R /K 0 >>",
            "<< /Type /StructElem /S /Form /P 8 0 R /Pg 3 0 R /K << /Type /OBJR /Obj 5 0 R >> >>",
            "<< /Nums [0 [9 0 R] 1 10 0 R] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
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
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(pdf.ToString())));
    }

    [Fact]
    public void TheFlattenedFieldIsMarkedContentOfItsOwnStructureElement()
    {
        var doc = TaggedForm();
        doc.Flatten();
        var saved = new Document(new MemoryStream(doc.ToArray()));
        var page = saved.Pages[1];
        var reader = page.Reader!;

        // The value is drawn inside a marked-content sequence that takes the page's next number...
        var text = Encoding.ASCII.GetString(page.GetContentStreamBytes()!);
        var opens = text.IndexOf("/Form <</MCID 1>> BDC", System.StringComparison.Ordinal);
        Assert.True(opens >= 0, text);
        Assert.True(text.IndexOf(" Do", opens, System.StringComparison.Ordinal) < text.IndexOf("EMC", opens, System.StringComparison.Ordinal));

        // ... which the Form element names where it named the widget, and the parent tree lists for the page.
        var root = reader.ResolveDict(reader.Catalog.Get("StructTreeRoot"))!;
        var document = reader.ResolveDict(root.Get("K"))!;
        var form = reader.ResolveDict(((PdfArray)reader.Resolve(document.Get("K"))!)[1])!;
        Assert.Equal(1, (reader.Resolve(form.Get("K")) as PdfInteger)?.Value);
        var numbers = (PdfArray)reader.Resolve(reader.ResolveDict(root.Get("ParentTree"))!.Get("Nums"))!;
        var pageEntries = (PdfArray)reader.Resolve(numbers[1])!;
        Assert.Equal(2, pageEntries.Count);
        Assert.Same(form, reader.ResolveDict(pageEntries[1]));
        Assert.Empty(page.Annotations);
    }
}
