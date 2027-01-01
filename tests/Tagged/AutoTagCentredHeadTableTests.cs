using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a table of marks ruled between its rows by whole rules, nothing drawn down it: a row a
/// language, a mark under each heading that holds for it. Its headings after the first are set in italic and centred over
/// their columns, wrapped over lines; a row's marks are one string, set a column apart by character spacing; a revision
/// bar stands in the margin beside each row, drawn once a cell.</summary>
public class AutoTagCentredHeadTableTests
{
    /// <summary>A letter page drawing <paramref name="content"/> with F1 Courier (6 pt per character at 10 pt), F2 its bold
    /// and F3 its oblique.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R /F2 6 0 R /F3 7 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Bold /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Oblique /Encoding /WinAnsiEncoding >>",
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

    private static string Text(double x, double y, string text, string face = "F1")
        => FormattableString.Invariant($"BT /{face} 10 Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>Marks shown as one string, each <paramref name="apart"/> points after the one before it.</summary>
    private static string Marks(double x, double y, int count, double apart)
        => FormattableString.Invariant($"BT /F1 10 Tf {x} {y} Td {apart - MarkWidth} Tc ({new string('X', count)}) Tj 0 Tc ET\n");

    private static string Rule(double y) => FormattableString.Invariant($"0.5 w 72 {y} m 540 {y} l S\n");

    private const double MarkWidth = 6;
    // The columns: the languages' from 72 to 180, then three of 120 points, their middles at 240, 360 and 480.
    private const double ColumnWidth = 120;
    private const double FirstColumnWidth = 108;

    /// <summary>The table: its head of three lines between the rules at 706 and 664 - "Language" in bold at the rules'
    /// start, three headings in italic centred at 240, 360 and 480, the third's last line reaching nearer the second's first
    /// than a heading stands from the next on a line - and three rows, a rule under each; no row holds a mark in the third
    /// column (<paramref name="uneven"/>: but two lines set from the left in the last row). A bar stands at 60 beside each row, beside the head's lines and the caption; the first row's is drawn five times,
    /// one over another.</summary>
    private static string Table(double secondLineAt = 336, bool uneven = false)
    {
        var s = new System.Text.StringBuilder(Text(72, 712, "Table 4. Translated books by language")).Append(Rule(706));
        s.Append(Text(303, 692, "Gathering mushrooms", "F3"));
        s.Append(Text(204, 680, "Planning and", "F3")).Append(Text(secondLineAt, 680, "with the", "F3")).Append(Text(459, 680, "Release", "F3"));
        s.Append(Text(72, 668, "Language", "F2")).Append(Text(225, 668, "setup", "F3")).Append(Text(339, 668, "baskets", "F3")).Append(Text(423, 668, "notes of an edition", "F3"));
        foreach (var y in new[] { 712, 692, 680, 668 }) s.Append(Text(60, y, "|"));
        s.Append(Rule(664));
        s.Append(Text(72, 652, "Arabic")).Append(Marks(477, 652, 1, ColumnWidth)).Append(Rule(648));
        s.Append(Text(72, 636, "Brazilian")).Append(Marks(237, 636, 2, 2 * ColumnWidth)).Append(Rule(632));
        s.Append(Text(72, 620, "Croatian")).Append(Marks(237, 620, 1, ColumnWidth));
        // (uneven: the last row is two lines tall, its third cell two lines set from the left)
        s.Append(uneven ? Text(303, 620, "longer words") + Text(303, 608, "short") + Rule(604) : Rule(616));
        // (the first row's bars: one string, the character spacing taking each bar's advance back)
        s.Append(FormattableString.Invariant($"BT /F1 10 Tf 60 652 Td {-MarkWidth} Tc (|||||) Tj 0 Tc ET\n"));
        s.Append(Text(60, 636, "|")).Append(Text(60, 620, "|"));
        return s.ToString();
    }

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    private static string Said(StructureElement el) => string.Join(" ", el.GetMarkedContent(true).Select(i => i.Text.Trim()).Where(t => t.Length > 0));

    private static List<List<StructureElement>> Cells(Document doc)
        => doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "TR")
            .Select(r => r.ChildElements.OfType<StructureElement>().Where(c => c.S.Name is "TD" or "TH").ToList()).ToList();

    private static string Dump(Document doc) => string.Join(" / ", Cells(doc).Select(r => string.Join(" | ", r.Select(Said))));

    private static StructureAttribute? Layout(StructureElement cell, AttributeKey key)
        => cell.Attributes.GetAttributes(AttributeOwnerStandard.Layout)?.GetAttribute(key);

    [Fact]
    public void ATableUnderHeadingsCentredOverItsColumnsHasEveryMarkInItsColumn()
    {
        // The headings are set in italic, each wrapped about its column's middle, one reaching near the next on another line.
        using var doc = Tag(Build(Table()));
        var rows = Cells(doc).Select(r => r.Select(Said).ToList()).ToList();
        Assert.True(rows.Count == 4, Dump(doc));
        Assert.Equal(new[] { "Language", "Planning and setup", "Gathering mushrooms with the baskets", "Release notes of an edition" }, rows[0]);
        Assert.Equal(new[] { "Arabic", "", "", "X" }, rows[1]);
        Assert.Equal(new[] { "Brazilian", "X", "", "X" }, rows[2]);
        Assert.Equal(new[] { "Croatian", "X", "", "" }, rows[3]);
    }

    [Fact]
    public void AColumnUnderACentredHeadingReachesAsFarLeftOfItsMiddleAsRight()
    {
        // Nothing is drawn down the table: the columns' edges follow from the headings' middles and the table's right edge.
        using var doc = Tag(Build(Table()));
        var widths = Cells(doc)[1].Select(c => Layout(c, AttributeKey.Width)?.GetNumberValue() ?? 0).ToList();
        Assert.True(widths.Count == 4, Dump(doc));
        Assert.InRange(widths[0], FirstColumnWidth - 1, FirstColumnWidth + 1);
        Assert.All(widths.Skip(1), w => Assert.InRange(w, ColumnWidth - 1, ColumnWidth + 1));
    }

    [Fact]
    public void AHeadingWhoseLinesStandAboutOneMiddleIsCentredThoughItsWidestLineFillsItsColumn()
    {
        // The third column holds no mark: its heading's own lines show how it is set.
        using var doc = Tag(Build(Table()));
        var head = Cells(doc)[0];
        Assert.True(head.Count == 4, Dump(doc));
        Assert.Equal(AttributeName.TextAlign_Center, Layout(head[2], AttributeKey.TextAlign)?.GetNameValue());
    }

    [Fact]
    public void AHeadingWhoseLinesStandAboutDifferentMiddlesIsNotCentred()
    {
        // The second line of the third heading stands two points right of the others' middle: lines of a cell set so by
        // chance - ending alike, say - are not centred text.
        using var doc = Tag(Build(Table(secondLineAt: 338)));
        var head = Cells(doc)[0];
        Assert.True(head.Count == 4, Dump(doc));
        Assert.Null(Layout(head[2], AttributeKey.TextAlign));
    }

    [Fact]
    public void AColumnHoldingACellOfLinesSetFromTheLeftIsNotCentredByItsHeading()
    {
        using var doc = Tag(Build(Table(uneven: true)));
        var head = Cells(doc)[0];
        Assert.True(head.Count == 4, Dump(doc));
        Assert.Null(Layout(head[2], AttributeKey.TextAlign));
    }

    [Fact]
    public void ARevisionBarDrawnOnceACellBesideARowSetsNoCellIn()
    {
        // Five bars shown one over another read as a string reaching into the first column: no text of it, the column starts at its words.
        using var doc = Tag(Build(Table()));
        Assert.All(Cells(doc).Select(r => r[0]), c => Assert.Null(Layout(c, AttributeKey.StartIndent)));
    }

    [Fact]
    public void AMarkSetApartFromTheNextByCharacterSpacingIsAsWideAsItsInk()
    {
        // Two marks of one string stand two columns apart: the spacing after each is no part of its box.
        using var doc = Tag(Build(Table()));
        var marks = doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Where(i => i.Text.Trim() == "X").ToList();
        Assert.Equal(4, marks.Count);
        Assert.All(marks, m => Assert.InRange(m.Rectangle.Width, MarkWidth - 1, MarkWidth + 1));
    }

    [Fact]
    public void AWordSetOutByCharacterSpacingIsAsWideAsItIsShown()
    {
        // Letters set a little apart are a word of that width, the spacing after its last letter with it: no gap of a column's.
        const double spacing = 3;
        const string word = "SPACED";
        var page = FormattableString.Invariant($"BT /F1 10 Tf 72 700 Td {spacing} Tc ({word}) Tj 0 Tc ET\n") + Text(72, 680, "A line of plain text under the heading.");
        using var doc = Tag(Build(page));
        var shown = Assert.Single(doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true), i => i.Text.Trim() == word);
        Assert.InRange(shown.Rectangle.Width, word.Length * (MarkWidth + spacing) - 0.5, word.Length * (MarkWidth + spacing) + 0.5);
    }
}
