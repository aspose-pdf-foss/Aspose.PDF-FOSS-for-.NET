using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a formula of fractions set under a paragraph: its indices and exponents, small marks standing
/// clear of their line's other text and close after a letter of the line over or under theirs, stay where they are read -
/// an index and an exponent stand one over the other after their letter, where a note's number goes to the
/// line of the next column it is raised after.</summary>
public class AutoTagFormulaIndicesTests
{
    /// <summary>Letter pages drawing each of <paramref name="contents"/> with F1 Courier (6 pt per character at 10 pt).</summary>
    private static byte[] Build(params string[] contents)
    {
        var kids = string.Join(" ", contents.Select((_, i) => $"{4 + 2 * i} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {contents.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
        };
        for (var i = 0; i < contents.Length; i++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {5 + 2 * i} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            objects.Add($"<< /Length {contents[i].Length} >>\nstream\n{contents[i]}\nendstream");
        }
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

    private static string Show(double size, double x, double y, string text)
        => FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    private static string Bar(double from, double to, double y) => FormattableString.Invariant($"0.5 w {from} {y} m {to} {y} l S\n");

    /// <summary>g h(b) over V(0) squared = 0.0076 V(0) to the 1/12 times (g D over V(0) squared) to the 1/3, as a report sets it.</summary>
    private static string Formula()
    {
        var s = new System.Text.StringBuilder();
        s.Append(Show(12, 72, 240, "The wave height and the wave length are taken from the two formulas below.")).Append(Show(12, 72, 224, "They hold for the wind speeds met here."));
        s.Append(Show(12, 243, 181.4, "gh")).Append(Show(7, 257.6, 179.4, "b")).Append(Bar(243, 262, 178));
        s.Append(Show(12, 243.1, 164.4, "V")).Append(Show(7, 252.5, 170.8, "2")).Append(Show(7, 250.5, 162.3, "0"));
        s.Append(Show(12, 272, 173.8, "0.0076")).Append(Show(12, 316, 173.8, "V")).Append(Show(7, 323.4, 171.6, "0"));
        s.Append(Show(7, 332, 188.2, "1")).Append(Show(7, 330, 178.5, "12"));
        s.Append(Show(12, 338.6, 173.8, "\\(")).Append(Show(12, 346, 181.3, "gD")).Append(Bar(345.6, 361, 178));
        s.Append(Show(12, 346, 164.4, "V")).Append(Show(7, 355.5, 170.8, "2")).Append(Show(7, 353.4, 162.3, "0"));
        s.Append(Show(12, 361.6, 173.8, "\\)")).Append(Show(7, 369, 188.2, "1")).Append(Show(7, 369.2, 178.5, "3"));
        s.Append(Show(12, 72, 130, "Here g is the acceleration of gravity and D the length of the fetch in metres."));
        return s.ToString();
    }

    [Fact]
    public void AFormulasIndicesStayOnTheirLines()
    {
        var doc = new Document(new MemoryStream(Build(Formula())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var elements = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();
        var dump = string.Join(" / ", elements.Where(e => e.S.Name is "P" or "Formula" or "TD" or "TH")
            .Select(e => e.S.Name + ":" + string.Join(" ", e.GetMarkedContent(true).Select(i => i.Text.Trim()))));
        // One formula holds both fractions and what stands between them: the square of the first denominator, read on the
        // line of the figure beside it, is not given to the denominator's line - which cut the formula in two.
        var formula = Assert.Single(elements, e => e.S.Name == "Formula");
        var text = string.Join(" ", formula.GetMarkedContent(true).Select(i => i.Text.Trim()));
        Assert.True(text.Contains("gh") && text.Contains("0.0076") && text.Contains("gD"), dump);
    }
}
