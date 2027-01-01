using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a table ruled over its head, under it and at its foot only - a journal's table, its cells
/// centred in their columns - drawn on the page or in a form the page draws.</summary>
public class AutoTagHeadRuledTableTests
{
    private const double Size = 9;
    // Courier: every glyph advances this share of the size.
    private const double Advance = 0.6;

    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Courier - itself, or through a form.</summary>
    private static byte[] Build(string content, bool inForm)
    {
        const string Fonts = "/Font << /F1 3 0 R >>";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
        };
        if (inForm)
        {
            const string Draw = "q 1 0 0 1 0 0 cm /Fm1 Do Q";
            objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /XObject << /Fm1 6 0 R >> >> >>");
            objects.Add($"<< /Length {Draw.Length} >>\nstream\n{Draw}\nendstream");
            objects.Add($"<< /Type /XObject /Subtype /Form /BBox [0 0 612 792] /Resources << {Fonts} >> /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        else
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << {Fonts} >> >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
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

    private static string Text(double x, double y, string text, double size = Size)
        => FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>Text centred on <paramref name="centre"/>.</summary>
    private static string Centred(double centre, double y, string text)
        => Text(centre - text.Length * Advance * Size / 2, y, text.Replace("(", "\\(").Replace(")", "\\)"));

    private static string Rule(double y) => FormattableString.Invariant($"0.405 w 72 {y} m 372 {y} l S\n");

    /// <summary>The thousandths of an em a TJ array steps on by to move the pen <paramref name="points"/> on.</summary>
    private static string Step(double points) => FormattableString.Invariant($"{-points / Size * 1000:0.#}");

    // The columns' middles: the three after the rows' names.
    private const double Second = 190, Third = 270, Fourth = 345;

    /// <summary>The table: a head of two lines with a heading centred beside them, two rows of two lines each with
    /// cells of one line centred on the row, a row written as one string stepping from cell to cell, and a last row
    /// whose figures the character spacing sets into their columns, a kern taking the spacing back between the
    /// figures of one cell.</summary>
    private static string Table()
    {
        var one = Advance * Size;
        // "Total seen" from 74; "7" and "9" centred in the second and third columns.
        var row = FormattableString.Invariant(
            $"BT /F1 {Size} Tf 74 618 Td [(Total seen) {Step(Second - one / 2 - (74 + 10 * one))} (7) {Step(Third - Second - one)} (9)] TJ ET\n");
        // (set as the journal's are: a font of size one under a text matrix scaling it, the spacing in ems)
        // ")" ends at 74 + 3 glyphs; the spacing after it carries the pen to the second column's "20", and after
        // "0" (less what the kern takes back) to the third column's "38".
        var spacing = (Second - one - (74 + 3 * one)) / Size;
        var back = FormattableString.Invariant($"{spacing * 1000:0.###}");
        var on = FormattableString.Invariant($"{(spacing - (Third - Second - 2 * one) / Size) * 1000:0.###}");
        var last = FormattableString.Invariant(
            $"BT /F1 1 Tf {Size} 0 0 {Size} 74 605.5 Tm (\\() Tj (n) Tj {spacing:0.######} Tc [(\\)2) {back} (0) {on} (3) {back} (8)] TJ 0 Tc ET\n")
            + Centred(Fourth, 605.5, "58");
        return Text(72, 712, "Table 4: The leaks found with and without the old lining.")
            + Rule(700) + Centred(Second, 690, "With oak") + Centred(Second, 680, "planks") + Centred(Third, 690, "Without oak")
            + Centred(Third, 680, "planks") + Centred(Fourth, 685, "(n)") + Rule(676)
            + Text(74, 664, "With tar") + Text(74, 653.5, "underneath") + Centred(Second, 664, "14 (5 with") + Centred(Second, 653.5, "second coat)")
            + Centred(Third, 658.75, "11") + Centred(Fourth, 658.75, "25")
            + Text(74, 641, "Without tar") + Text(74, 630.5, "underneath") + Centred(Second, 641, "6 (0 with") + Centred(Second, 630.5, "second coat)")
            + Centred(Third, 635.75, "27") + Centred(Fourth, 635.75, "33")
            + row + last + Rule(598)
            + Text(72, 570, "All of the barges were looked at again within the year, and the second reading of", 10)
            + Text(72, 558, "each was set beside the first; no reading was changed by more than one step,", 10)
            + Text(72, 546, "and none of them was left out of the count.", 10);
    }

    private static Document Tag(string content, bool inForm = false)
    {
        var doc = new Document(new MemoryStream(Build(content, inForm)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    /// <summary>The cells of the document's one table, row by row, each cell's text with its lines a space apart.</summary>
    private static List<string> Rows(Document doc)
    {
        var table = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<TableElement>(true));
        static string Said(StructureElement cell) => string.Join(" ", string.Concat(cell.GetMarkedContent(true)
            .Where(i => i.Kind == MarkedContentKind.Text).Select(i => i.Text)).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return table.FindElements<TableTRElement>(true)
            .Select(r => string.Join(" | ", r.ChildElements.OfType<StructureElement>().Select(Said))).ToList();
    }

    private static readonly string[] Expected =
    {
        " | With oak planks | Without oak planks | (n)",
        "With tar underneath | 14 (5 with second coat) | 11 | 25",
        "Without tar underneath | 6 (0 with second coat) | 27 | 33",
        "Total seen | 7 | 9 | ",
        "(n) | 20 | 38 | 58",
    };

    [Fact]
    public void ATableRuledAtItsHeadAndFootOnlyIsReadByTheChannelsThroughItsText()
    {
        // Nothing is drawn down the table or between its rows; no column's cells start at one place.
        using var doc = Tag(Table());
        Assert.Equal(Expected, Rows(doc));
    }

    [Fact]
    public void ARowOfSuchATableWrittenAsOneStringInAFormIsCutIntoItsCells()
    {
        // The page draws nothing itself: its text stands in a form drawn once, and the rows written as one string -
        // the pen stepping from cell to cell - are cut at the columns' edges there.
        using var doc = Tag(Table(), inForm: true);
        Assert.Equal(Expected, Rows(doc));
    }

    [Fact]
    public void TextBetweenThreeRulesThatStandsInNoColumnsIsNoTable()
    {
        // A quotation set between rules, a line of its source between the upper two: prose, no channel down it.
        using var doc = Tag(Rule(700) + Text(74, 686, "From the survey's own account of the summer of that year")
            + Rule(676) + Text(74, 662, "The party left the lower lake on the second day and went up by the") + Text(74, 650, "eastern shore, where the ground is firm, as far as the old station.")
            + Text(74, 638, "No reading was taken that day, the glass having been left behind.") + Rule(628)
            + Text(72, 600, "All of the barges were looked at again within the year, and the second reading of", 10)
            + Text(72, 588, "each was set beside the first.", 10));
        Assert.Empty(doc.TaggedContent.StructTreeRootElement.FindElements<TableElement>(true));
    }

    private static readonly string Prose = Text(72, 500, "All of the barges were looked at again within the year, and the second reading of", 10)
        + Text(72, 488, "each was set beside the first; no reading was changed by more than one step,", 10)
        + Text(72, 476, "and none of them was left out of the count.", 10);

    [Fact]
    public void MarksSetIntoTheirColumnsByTheCharacterSpacingStandEachInItsCell()
    {
        // A row's marks are one string of letters, the character spacing carrying the pen from one column to the next.
        var one = Advance * Size;
        var marks = FormattableString.Invariant(
            $"BT /F1 1 Tf {Size} 0 0 {Size} {Third - one / 2} 664 Tm {(Fourth - Third) / Size - Advance:0.######} Tc (xx) Tj 0 Tc ET\n");
        using var doc = Tag(Rule(700) + Centred(Second, 685, "Program") + Centred(Third, 685, "Client") + Centred(Fourth, 685, "Office") + Rule(676)
            + Text(74, 664, "Arabic") + marks + Text(74, 651.5, "Croatian") + Centred(Second, 651.5, "x") + Centred(Third, 651.5, "x")
            + Text(74, 639, "Danish") + Centred(Fourth, 639, "x") + Rule(632) + Prose);
        Assert.Equal(new[] { " | Program | Client | Office", "Arabic |  | x | x", "Croatian | x | x | ", "Danish |  |  | x" }, Rows(doc));
    }

    [Fact]
    public void ThreeOfTheRulesOfATableRuledUnderEveryRowAreNoTableOfTheirOwn()
    {
        // A rule under every row: the head and the first row between the top three are no table ending there.
        string Row(double y, string name, string a, string b) => Text(74, y, name) + Centred(Second, y, a) + Centred(Third, y, b) + Rule(y - 7);
        using var doc = Tag(Rule(700) + Centred(Second, 690, "Program") + Centred(Third, 690, "Client") + Rule(686)
            + Row(670, "Arabic", "yes", "no") + Row(650, "Croatian", "no", "yes") + Row(630, "Danish", "yes", "yes")
            // (the last row is taller - its name in two lines: the rules over it are no head over it either)
            + Text(74, 610, "Finnish") + Text(74, 599, "and Swedish") + Centred(Second, 610, "no") + Centred(Third, 610, "no") + Rule(592) + Prose);
        Assert.DoesNotContain(doc.TaggedContent.StructTreeRootElement.FindElements<TableElement>(true), t => t.FindElements<TableTRElement>(true).Count == 2);
    }

    [Fact]
    public void RulesAtOnePitchWithLabelsBetweenThemAreNoTable()
    {
        // A chart's gridlines, the labels of its marks between them: no head is shallower than what stands under it.
        using var doc = Tag(Rule(700) + Centred(Second, 676, "MFP") + Centred(Third, 676, "SFP") + Rule(660)
            + Centred(Second, 636, "70") + Centred(Third, 636, "65") + Rule(620) + Prose);
        Assert.Empty(doc.TaggedContent.StructTreeRootElement.FindElements<TableElement>(true));
    }

    [Fact]
    public void AHeadingRunningOnOverAColumnsEdgeInAFormStaysWhole()
    {
        // A grid of cells drawn in a form; a heading in its middle column runs on, its words a space apart, over the
        // edge of the next: one cell's text, not cut where the column ends.
        var grid = string.Concat(new[] { 700.0, 680, 660 }.SelectMany(y => new[] { 72.0, 172, 272 }
            .Select(x => FormattableString.Invariant($"0.5 w {x} {y} 100 20 re S\n"))));
        string Cells(double y, string a, string b, string c) => Text(76, y, a) + Text(176, y, b) + Text(276, y, c);
        using var doc = Tag(grid + Cells(706, "FA2C", "9DB4", "52E4") + Text(76, 686, "FA2D") + Text(176, 686, "Korean compatibility ideographs")
            + Cells(666, "FA2E", "90DE", "5351") + Prose, inForm: true);
        var said = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).SelectMany(e => e.GetMarkedContent(false))
            .Where(i => i.Kind == MarkedContentKind.Text).Select(i => i.Text.Trim()).ToList();
        Assert.Contains("Korean compatibility ideographs", said);
    }
}
