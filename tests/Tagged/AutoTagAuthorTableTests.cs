using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Retagging rebuilds the structure from the layout, but a table the author tagged - set with no rules, each
/// of its cells a count over its share - is the table the author's rows and cells say, where the layout alone reads it
/// in pieces.</summary>
public class AutoTagAuthorTableTests
{
    private static readonly string[] Labels = ["Any reaction", "Grade 3", "Grade 4", "Fever", "Grade 3", "Headache", "Grade 3", "Fatigue"];
    private static readonly double[] Columns = [205, 295, 380, 465];

    /// <summary>A Letter page: two lines of a paragraph, a caption, and a table of no rules - a head row of three lines,
    /// then a row for each label with a count and, under it, its share in each of four columns. With
    /// <paramref name="tagged"/> the author's structure says so: a Table of rows, each a TH and four TD.</summary>
    private static byte[] Build(bool tagged)
    {
        var content = new StringBuilder();
        // Each marked piece of content with the structure element (by its place in `elements`) that owns it.
        var owners = new List<int>();
        var elements = new List<(string Tag, int Parent, List<int> Kids, List<int> Mcids)> { ("Document", -1, [], []) };
        int Add(string tag, int parent)
        {
            elements.Add((tag, parent, [], []));
            elements[parent].Kids.Add(elements.Count - 1);
            return elements.Count - 1;
        }
        void Show(int owner, double x, double y, string text, string font = "F1")
        {
            var shown = FormattableString.Invariant($"BT /{font} 10 Tf {x} {y} Td ({text}) Tj ET");
            content.Append(tagged ? $"/P <</MCID {owners.Count}>> BDC {shown} EMC\n" : shown + "\n");
            elements[owner].Mcids.Add(owners.Count);
            owners.Add(owner);
        }
        var prose = Add("P", 0);
        Show(prose, 72, 640, "Fever went on past seven days in a few of the people in either group, all of them in the");
        Show(prose, 72, 628, "younger group, and in none of the older one.");
        var caption = Add("P", 0);
        Show(caption, 72, 600, "Table 3. How Often Each Reaction Was Reported Within Seven Days of Either", "F2");
        Show(caption, 72, 588.5, "Dose, People Aged 18 to 64", "F2");
        var table = Add("Table", 0);
        var head = Add("TR", table);
        Show(Add("TH", head), 73.7, 553.5, "Reaction", "F2");
        foreach (var (x, n) in Columns.Select((x, n) => (x, n)))
        {
            var cell = Add("TH", head);
            Show(cell, x, 576.5, n % 2 == 0 ? "Vaccine Group" : "Placebo Group", "F2");
            Show(cell, x + 18, 565, n < 2 ? "Dose 1" : "Dose 2", "F2");
            Show(cell, x + 16, 553.5, "n/N (%)", "F2");
        }
        for (var r = 0; r < Labels.Length; r++)
        {
            var (row, y) = (Add("TR", table), 541.5 - 24 * r);
            Show(Add("TH", row), Labels[r].StartsWith("Grade", StringComparison.Ordinal) ? 84.5 : 73.7, y, Labels[r]);
            foreach (var (x, n) in Columns.Select((x, n) => (x, n)))
            {
                var cell = Add("TD", row);
                Show(cell, x + 8, y, $"{600 + 37 * r + n}/1140{n}");
                Show(cell, x + 22, y - 12, $"({r + 1}.{n})");
            }
        }
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R" + (tagged ? " /MarkInfo << /Marked true >> /StructTreeRoot 4 0 R >>" : " >>"),
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /StructParents 0 /Contents 6 0 R /Resources << /Font << /F1 7 0 R /F2 8 0 R >> >> >>",
            "<< /Type /StructTreeRoot /K 10 0 R /ParentTree 5 0 R >>",
            "<< /Nums [0 [" + string.Join(" ", owners.Select(o => $"{10 + o} 0 R")) + "]] >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
            "<< /Producer (A word processor) >>",
        };
        objects.AddRange(elements.Select(e => $"<< /Type /StructElem /S /{e.Tag} /P {(e.Parent < 0 ? 4 : 10 + e.Parent)} 0 R /Pg 3 0 R /K ["
            + string.Join(" ", e.Kids.Select(k => $"{10 + k} 0 R").Concat(e.Mcids.Select(m => m.ToString(System.Globalization.CultureInfo.InvariantCulture)))) + "] >>"));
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
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info 9 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    /// <summary>The tables of the document retagged, each its rows' cells' text.</summary>
    private static List<List<List<string>>> RetaggedTables(byte[] source)
    {
        using var doc = new Document(new MemoryStream(source));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc.TaggedContent.RootElement.FindElements<TableElement>(true)
            .Select(t => t.FindElements<TableTRElement>(true)
                .Select(r => r.ChildElements.OfType<StructureElement>().Select(c => string.Join(" ", c.GetMarkedContent(true).Select(i => i.Text.Trim()))).ToList()).ToList())
            .ToList();
    }

    [Fact]
    public void ATableTheAuthorTaggedIsReadWithTheAuthorsRowsAndCells()
    {
        var table = Assert.Single(RetaggedTables(Build(tagged: true)));

        // The head row and a row for each label, each of five cells: a count and its share are one cell's two lines.
        Assert.Equal(1 + Labels.Length, table.Count);
        Assert.All(table, row => Assert.Equal(5, row.Count));
        Assert.Equal(["Reaction", "Vaccine Group Dose 1 n/N (%)", "Placebo Group Dose 1 n/N (%)", "Vaccine Group Dose 2 n/N (%)", "Placebo Group Dose 2 n/N (%)"], table[0]);
        Assert.Equal(["Any reaction", "600/11400 (1.0)", "601/11401 (1.1)", "602/11402 (1.2)", "603/11403 (1.3)"], table[1]);
        Assert.Equal(["Fatigue", "859/11400 (8.0)", "860/11401 (8.1)", "861/11402 (8.2)", "862/11403 (8.3)"], table[^1]);
    }

    [Fact]
    public void TheSameTableWithNoTaggingIsReadFromTheLayoutAlone()
    {
        // (what the author's table settles: the layout alone does not read the page as that one table)
        var tables = RetaggedTables(Build(tagged: false));

        Assert.False(tables.Count == 1 && tables[0].Count == 1 + Labels.Length && tables[0].All(row => row.Count == 5));
    }
}
