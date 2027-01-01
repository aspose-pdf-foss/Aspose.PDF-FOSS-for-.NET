using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a justified paragraph in a narrow column - text between two pictures, a few words to the
/// line, set apart to fill it: two lines of two words each, one under the other, are lines of the paragraph, no rows of a
/// table.</summary>
public class AutoTagJustifiedLinesTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Courier (0.6 of the size per character).</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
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

    private static Document Tag(string content)
    {
        var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }



    // The column's edges and its type: Courier at 10 points, 6 points a letter.
    private const double Left = 227, Right = 344, Letter = 6;

    /// <summary>A line of the column at <paramref name="y"/>, its words set apart so that the last ends at the column's
    /// right edge.</summary>
    private static string Justified(double y, params string[] words)
    {
        var gap = words.Length > 1 ? (Right - Left - words.Sum(w => w.Length) * Letter) / (words.Length - 1) : 0;
        var (sb, x) = (new System.Text.StringBuilder(), Left);
        foreach (var word in words)
        {
            sb.Append(FormattableString.Invariant($"BT /F1 10 Tf {x} {y} Td ({word}) Tj ET\n"));
            x += word.Length * Letter + gap;
        }
        return sb.ToString();
    }

    [Fact]
    public void TwoLinesOfTwoWordsEachInAJustifiedColumnAreNoTable()
    {
        var page = Justified(764, "was", "officially", "sent") + Justified(750, "to", "the", "museum", "of") + Justified(736, "sea", "and", "space", "in")
                   + Justified(722, "New", "York") + Justified(708, "City.[34][35]", "In") + Justified(694, "preparation", "for", "it")
                   + Justified(680, "engineers", "checked") + Justified(666, "the", "vehicle", "early.");
        using var doc = Tag(page);

        Assert.Empty(doc.TaggedContent.StructTreeRootElement.FindElements<TableElement>(true));
        // One paragraph reads them with the lines over and under them.
        Assert.Contains(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "P"),
            e => string.Concat(e.GetMarkedContent(false).Select(i => i.Text)) is var text && text.Contains("museum") && text.Contains("York") && text.Contains("City.") && text.Contains("engineers"));
    }

    private static string Show(double x, double y, string text) => FormattableString.Invariant($"BT /F1 10 Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>A row of the table at <paramref name="y"/>: its name and its class starting where their columns do, the
    /// cells after them as given, its number set to the table's right edge.</summary>
    private static string Row(double y, string name, string kind, string? use, string number)
        => Show(60, y, name) + Show(180, y, kind) + (use is null ? "" : Show(240, y, use)) + Show(400 - number.Length * Letter, y, number);

    [Fact]
    public void RowsWhoseNumbersStartUnevenlyBetweenRowsOfFewerCellsAreATablesRows()
    {
        // Two rows of four cells between rows of three, whose wider class crosses the gap the two keep clear: the names and
        // the classes start where their columns do, only the numbers, set to their right, start unevenly.
        var page = Row(700, "Veltoris", "Ophthalmology", null, "7238") + Row(687, "Karvena", "Onc", "Chronic", "4861")
                   + Row(674, "Fendrel", "Onc", "Leukemia", "109") + Row(661, "Corvus", "Established", null, "33");
        using var doc = Tag(page);

        var table = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<TableElement>(true));
        Assert.Contains("Fendrel", string.Concat(table.FindElements<StructureElement>(true).SelectMany(e => e.GetMarkedContent(false)).Select(i => i.Text)));
    }
}
