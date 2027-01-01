using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Vector;
using Xunit;

namespace Aspose.Pdf.Tests.Drawing;

/// <summary>A path filled in a colour a named colour space sets (cs, then scn) is absorbed in that colour, as the page
/// renders it: a book's quote box filled yellow through an ICC profile was absorbed black.</summary>
public class GraphicsSpaceColorTests
{
    private static Document Page(string content)
    {
        var data = Encoding.ASCII.GetBytes(content);
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /ColorSpace << /Cs6 [/ICCBased 5 0 R] >> >> >>",
            "<< /Length " + data.Length + " >>\nstream\n" + content + "\nendstream",
            "<< /N 3 /Alternate /DeviceRGB /Length 0 >>\nstream\n\nendstream",
        };
        var pdf = new StringBuilder("%PDF-1.6\n");
        var offsets = new long[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = pdf.Length;
            pdf.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append("xref\n0 ").Append(objects.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (var o in offsets) pdf.Append(o.ToString("D10")).Append(" 00000 n \n");
        pdf.Append("trailer\n<< /Size ").Append(objects.Length + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(pdf.ToString())));
    }

    private static string FillOf(Document document)
    {
        using var absorber = new GraphicsAbsorber();
        absorber.Visit(document.Pages[1]);
        var svg = absorber.Elements.OfType<SubPath>().Single().SaveToSvg();
        return System.Text.RegularExpressions.Regex.Match(svg, "fill=\"(#[0-9A-Fa-f]{6})\"").Groups[1].Value.ToUpperInvariant();
    }

    [Fact]
    public void APathFilledInAColourOfAnIccSpaceIsAbsorbedInThatColour()
    {
        var document = Page("/Cs6 cs 1 0.949 0 scn 347 285 225 44 re f");

        Assert.Equal("#FFF200", FillOf(document));
    }

    [Fact]
    public void ADeviceColourSetAfterTheSpaceIsTheOneThePathTakes()
    {
        var document = Page("/Cs6 cs 1 0.949 0 scn 0 0 1 rg 347 285 225 44 re f");

        Assert.Equal("#0000FF", FillOf(document));
    }
}
