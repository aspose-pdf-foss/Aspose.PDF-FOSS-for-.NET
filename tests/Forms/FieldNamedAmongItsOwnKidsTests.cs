using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A form field that names itself among its own /Kids - the shape a writer leaves behind when it splits a
/// widget from its field - is walked once and its widget is the field: reading the form of such a document recursed
/// until the process ended.</summary>
public class FieldNamedAmongItsOwnKidsTests
{
    [Theory]
    [InlineData("[4 0 R 6 0 R]", "[]")] // itself, then its widget
    [InlineData("[5 0 R 6 0 R]", "[4 0 R]")] // a kid that names the field above it, then the widget
    public void TheWidgetBesideTheFieldItselfIsTheField(string kids, string innerKids)
    {
        using var document = Build(kids, innerKids);
        var fields = document.Form.Fields;
        Assert.Contains(fields, f => f is TextBoxField && f.PartialName == "Name" && f.Rect is { Width: > 0 });
        Assert.Equal("Ann", document.Form.Fields.First(f => f.PartialName == "Name").Value);
    }

    private static Document Build(string kids, string innerKids)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R] /DA (/Helv 0 Tf 0 g) >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Annots [6 0 R] >>",
            $"<< /FT /Tx /T (Name) /Kids {kids} >>",
            $"<< /FT /Tx /T (Inner) /Kids {innerKids} >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (Name) /V (Ann) /Rect [10 10 110 30] >>",
        };
        var body = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(body.Length);
            body.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = body.Length;
        body.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) body.Append(offset.ToString("D10")).Append(" 00000 n \n");
        body.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xref).Append("\n%%EOF\n");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(body.ToString())));
    }
}
