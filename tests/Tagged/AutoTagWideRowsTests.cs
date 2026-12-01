using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a table without rules whose rows stand far apart: rows at one distance, column under
/// column, are a table whatever the distance, while lines far apart that merely split alike are not.</summary>
public class AutoTagWideRowsTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Times-Roman.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string Line(double x, double y, string text, double size = 12)
        => System.FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>A row of a times table at <paramref name="y"/>: five cells in five columns, set in 11 pt.</summary>
    private static string Row(double y, int n)
        => Line(78, y, "7", 11) + Line(156, y, "x", 11) + Line(230, y, $"{n}", 11) + Line(349, y, "=", 11) + Line(429, y, $"{7 * n}", 11);

    private static string Rows(params double[] ys) => string.Concat(ys.Select((y, i) => Row(y, i + 1)));

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    private static string TagOf(StructureElement el) => el.StructureType?.Tag ?? el.S.Name;

    private static List<StructureElement> Elements(Document doc)
        => doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();

    [Fact]
    public void RowsFarApartAtOneDistanceAreATable()
    {
        // 35 pt from row to row at 11 pt type: over three line sizes.
        using var doc = Tag(Build(Line(72, 740, "Multiplication Table for 7", 14) + Rows(700, 665, 630, 595, 560)));
        var elements = Elements(doc);
        Assert.Single(elements, e => TagOf(e) == "Table");
        Assert.Equal(5, elements.Count(e => TagOf(e) == "TR"));
        Assert.Equal(25, elements.Count(e => TagOf(e) == "TD"));
    }

    [Fact]
    public void TwoLinesFarApartAreNoTable()
    {
        using var doc = Tag(Build(Line(72, 740, "Multiplication Table for 7", 14) + Rows(700, 665)));
        Assert.DoesNotContain(Elements(doc), e => TagOf(e) == "Table");
    }

    [Fact]
    public void LinesFarApartAtDifferingDistancesAreNoTable()
    {
        using var doc = Tag(Build(Line(72, 740, "Multiplication Table for 7", 14) + Rows(700, 665, 610, 540)));
        Assert.DoesNotContain(Elements(doc), e => TagOf(e) == "Table");
    }

    [Fact]
    public void LinesFurtherApartThanAGridsRowsAreNoTable()
    {
        // 60 pt from line to line: labels in a diagram's boxes line up so.
        using var doc = Tag(Build(Line(72, 740, "Multiplication Table for 7", 14) + Rows(700, 640, 580, 520)));
        Assert.DoesNotContain(Elements(doc), e => TagOf(e) == "Table");
    }
}
