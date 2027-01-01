using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>A ruled table whose first column holds a label in vertical writing - its glyphs one under another, shown
/// in one show down the column - keeps its rows: the label stands in its column, half a size to either side of the
/// pen, not along a line as long as the column is tall across the cells beside it.</summary>
public class AutoTagUprightLabelTests
{
    // The label's glyphs, by their codes from 1 on, and what each reads as.
    private const string Label = "ABCDEF";

    private static byte[] Build(string content)
    {
        var cmap = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /Up def 1 begincodespacerange <0000> <FFFF> endcodespacerange "
                   + Label.Length + " beginbfchar " + string.Concat(Label.Select((c, i) => $"<{i + 1:X4}> <{(int)c:X4}> ")) + "endbfchar endcmap CMapName currentdict /CMap defineresource pop end end";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 5 0 R /Resources << /Font << /F1 3 0 R /F2 6 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type0 /BaseFont /Upright /Encoding /Identity-V /DescendantFonts [7 0 R] /ToUnicode 8 0 R >>",
            "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Upright /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /DW 1000 /FontDescriptor 9 0 R >>",
            $"<< /Length {cmap.Length} >>\nstream\n{cmap}\nendstream",
            "<< /Type /FontDescriptor /FontName /Upright /Flags 4 /FontBBox [0 -120 1000 880] /ItalicAngle 0 /Ascent 880 /Descent -120 /CapHeight 700 /StemV 80 >>",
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

    private static string Text(double x, double y, string text) => FormattableString.Invariant($"BT /F1 9 Tf {x} {y} Td ({text}) Tj ET\n");

    // The table: three columns ruled at these places, two rows of four lines each under one another.
    private const double Left = 56, Label1 = 102, Name = 196, Right = 524, Top = 780, Middle = 700, Foot = 620;

    private static string Page()
    {
        var page = new StringBuilder("0.5 w\n");
        foreach (var y in new[] { Top, Middle, Foot }) page.Append(FormattableString.Invariant($"{Left} {y} m {Right} {y} l S\n"));
        foreach (var x in new[] { Left, Label1, Name, Right }) page.Append(FormattableString.Invariant($"{x} {Top} m {x} {Foot} l S\n"));
        for (var row = 0; row < 2; row++)
        {
            var top = row == 0 ? Top : Middle;
            // The label: six glyphs in one show, the pen in the middle of the first column, falling from near the row's top.
            page.Append(FormattableString.Invariant($"BT /F2 9 Tf {(Left + Label1) / 2} {top - 13} Td <{string.Concat(Enumerable.Range(1, Label.Length).Select(i => i.ToString("X4")))}> Tj ET\n"));
            page.Append(Text(Label1 + 8, top - 44, row == 0 ? "General rule" : "Single seat"));
            for (var line = 0; line < 4; line++)
                page.Append(Text(Name + 8, top - 16 - 16 * line, $"({line + 1}) The frame and its parts show no change of shape under load {row + 1}."));
        }
        return page.Append(Text(Left, 590, "The loads are applied in the order of the table, each held for two seconds before the next.")).ToString();
    }

    [Fact]
    public void ATableWhoseFirstColumnHoldsLabelsInVerticalWritingKeepsItsRows()
    {
        using var doc = new Document(new MemoryStream(Build(Page())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var table = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true), e => e.S.Name == "Table");
        var rows = table.FindElements<StructureElement>(true).Where(e => e.S.Name == "TR").ToList();
        Assert.Equal(2, rows.Count);
        // Each row's first cell holds its label, read from the top down.
        foreach (var row in rows)
        {
            var cell = row.FindElements<StructureElement>(true).First(e => e.S.Name is "TD" or "TH");
            Assert.Equal(Label, string.Concat(cell.GetMarkedContent(true).Select(i => i.Text)).Trim());
            // ... and states that it is written from the top down.
            Assert.Equal("TbRl", cell.Attributes.GetAttributes(AttributeOwnerStandard.Layout).GetAttribute(AttributeKey.WritingMode)?.GetNameValue()?.ToString());
        }
    }

    private const string Sentence = "The sizes listed here are measured for the design office.";
    // (drawn in two pieces, as text of two scripts is: the first ends in the list's first column, the second stands in its second)
    private const int SentenceCut = 17;
    private const double CutAt = 66;

    // One row of the table: its label, its name, and a cell holding a sentence over a list set in two columns - each
    // line of the list one show, its second entry a wide space after its first.
    private static string ListPage()
    {
        var page = new StringBuilder("0.5 w\n");
        foreach (var y in new[] { Top, Foot }) page.Append(FormattableString.Invariant($"{Left} {y} m {Right} {y} l S\n"));
        foreach (var x in new[] { Left, Label1, Name, Right }) page.Append(FormattableString.Invariant($"{x} {Top} m {x} {Foot} l S\n"));
        page.Append(FormattableString.Invariant($"BT /F2 9 Tf {(Left + Label1) / 2} {Top - 43} Td <{string.Concat(Enumerable.Range(1, Label.Length).Select(i => i.ToString("X4")))}> Tj ET\n"));
        page.Append(Text(Label1 + 8, Top - 84, "Shape of the seat")).Append(Text(Name + 8, Top - 16, Sentence[..SentenceCut])).Append(Text(Name + 8 + CutAt, Top - 16, Sentence[SentenceCut..]));
        for (var line = 0; line < ListLines; line++)
            page.Append(FormattableString.Invariant($"BT /F1 9 Tf {Name + 8} {Top - 32 - 16 * line} Td [(\\({2 * line + 1}\\) size {(char)('a' + 2 * line)}) -5500 (\\({2 * line + 2}\\) size {(char)('b' + 2 * line)})] TJ ET\n"));
        return page.Append(Text(Left, 590, "The sizes are measured as the figure after the table shows, each of them twice.")).ToString();
    }

    private const int ListLines = 8;

    [Fact]
    public void ALabelInVerticalWritingStaysInItsCellWhereTheCellBesideItIsCutIntoAListsColumns()
    {
        using var doc = new Document(new MemoryStream(Build(ListPage())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var table = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true), e => e.S.Name == "Table");
        var cells = table.FindElements<StructureElement>(true).Where(e => e.S.Name is "TD" or "TH").ToList();
        static string Said(StructureElement cell) => string.Concat(cell.GetMarkedContent(true).Select(i => i.Text)).Trim();
        static int Columns(StructureElement cell) => (int)(cell.Attributes.GetAttributes(AttributeOwnerStandard.Table).GetAttribute(AttributeKey.ColSpan)?.GetNumberValue() ?? 1);
        // The list's entries stand in two columns, a cell each ...
        Assert.Contains(cells, c => Said(c).Replace(" ", "") == "(1)sizea");
        Assert.Contains(cells, c => Said(c).Replace(" ", "") == "(2)sizeb");
        // ... the label is its cell's text, though the page's shows were cut at the new column's edge and read again ...
        Assert.Equal(Label, Said(cells[0]));
        // ... and the sentence over the list, standing across both its columns, is a cell over both.
        var sentence = Assert.Single(cells, c => Said(c).Contains("design office"));
        Assert.Equal(2, Columns(sentence));
    }
}
