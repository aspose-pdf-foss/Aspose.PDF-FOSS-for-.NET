using System.Collections.Generic;
using System.IO;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>/MaxLen is inheritable: a text field that states none takes the limit of the field above it, when
/// it is read and when a value is assigned.</summary>
public sealed class InheritedMaxLenTests
{
    private static Document Form()
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [5 0 R] /DA (/Helv 9 Tf 0 g) >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [6 0 R 7 0 R] >>",
            "<< >>",
            "<< /T (Code) /MaxLen 3 /Kids [6 0 R 7 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /Parent 5 0 R /T (1) /P 3 0 R /Rect [50 700 150 720] >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /Parent 5 0 R /T (2) /MaxLen 5 /P 3 0 R /Rect [50 670 150 690] >>",
        };
        var pdf = new StringBuilder("%PDF-1.4\n");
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
    public void AFieldWithNoLimitOfItsOwnTakesItsParents()
    {
        using var doc = Form();
        Assert.Equal(3, ((TextBoxField)doc.Form["Code.1"]).MaxLen);
        Assert.Equal(5, ((TextBoxField)doc.Form["Code.2"]).MaxLen);
    }

    [Fact]
    public void AnAssignedValueIsCutToTheInheritedLimit()
    {
        using var doc = Form();
        var field = (TextBoxField)doc.Form["Code.1"];
        field.Value = "ABCDEFG";
        Assert.Equal("ABC", field.Value);
    }
}
