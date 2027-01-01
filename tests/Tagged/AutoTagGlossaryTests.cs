using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a list of variables set as a word processor sets one: each term, then its definition at 180 pt,
/// the spaces opening the definition's string stretched out to it. The definition's text stands where its glyphs do, not
/// where its stretched spaces start.</summary>
public class AutoTagGlossaryTests
{
    private static readonly string Widths = "/FirstChar 32 /LastChar 126 /Widths [" + string.Join(" ", Enumerable.Repeat("600", 95)) + "]";

    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Courier and F2 Courier-Oblique, their widths stated.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [5 0 R] /Count 1 >>",
            $"<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding {Widths} >>",
            $"<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Oblique /Encoding /WinAnsiEncoding {Widths} >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 6 0 R /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> >>",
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

    // 12 pt Courier: 7.2 pt a character; entries 23 pt apart, a blank line between.
    private const double Char = 7.2;

    private static string Show(string font, double x, double y, string text)
        => System.FormattableString.Invariant($"BT /{font} 12 Tf {x} {y} Td ({text}) Tj ET\n");

    private static string Blank(double y) => Show("F1", 72, y - 20.7, " ");

    /// <summary>A one-line entry whose definition's string opens with three spaces stretched by word spacing out to 180 pt
    /// ("IV   Nonce.", as a word processor sets a list of variables).</summary>
    private static string Stretched(double y, string term, string definition)
    {
        var at = 72 + Char * term.Length + 3;
        return Show("F2", 72, y, term)
               + System.FormattableString.Invariant($"BT /F1 1 Tf {((180 - at) / 3 - Char) / 12:0.####} Tw 12 0 0 12 {at} {y} Tm (   {definition}) Tj 0 Tw ET\n")
               + Blank(y + 6.9);
    }

    private static string Variables()
        => Show("F1", 72, 760, "4.2.1 Variables") + Stretched(740, "H", "Subkey.") + Stretched(717, "IV", "Nonce.");

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    [Fact]
    public void TheSpacesStretchedOutToADefinitionAreNotItsText()
    {
        using var doc = Tag(Build(Variables()));
        foreach (var definition in new[] { "Subkey.", "Nonce." })
        {
            // The definition's item is its text, not the blanks stretched out from its term: it starts past the first of
            // them (each 30 pt wide), not right after the term.
            var item = doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).First(i => i.Text.Contains(definition, System.StringComparison.Ordinal));
            Assert.InRange(item.Rectangle.LLX, 115, 182);
        }
    }

    // 9 pt Courier: 5.4 pt a character; a sheet's lines 10.3 pt apart, its entries 14 pt.
    private static string Set(double x, double y, string text, double size = 9)
        => System.FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>The page's text in the order it is read, its pieces a blank apart.</summary>
    private static string Read(Document doc)
        => string.Join(" ", doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text.Trim()));

    private static void AssertInOrder(string read, params string[] parts)
    {
        var at = parts.Select(p => read.IndexOf(p, System.StringComparison.Ordinal)).ToList();
        Assert.True(at.All(a => a >= 0) && at.Zip(at.Skip(1), (a, b) => a < b).All(ok => ok), read);
    }

    [Fact]
    public void ASheetOfWideLabelsBesideTheirValuesReadsEntryByEntry()
    {
        // Labels at 36 pt filling most of the 144 pt before their values, each value going on under itself and set apart
        // from the one over it; one label wraps to a line with nothing beside it.
        var content = Set(36, 700, "Lantern housekeeping") + Set(180, 700, "Gather and count or return in the wicker baskets to the one V00")
                      + Set(180, 689.7, "keeper's hut, and keep these lanterns out of the rain V01")
                      + Set(36, 675.7, "Lantern shelf mark") + Set(180, 675.7, "The shelf mark is chosen in a meeting between the keeper V02")
                      + Set(180, 665.4, "and the harbour office. V03")
                      + Set(36, 651.4, "Wicks from broken or") + Set(180, 651.4, "Put away in the order of the list on the hut's door. V04")
                      + Set(36, 641.1, "unused lanterns")
                      + Set(36, 627.1, "Weathered wrappings") + Set(180, 627.1, "Since emptied lanterns may still hold a little oil, follow V05")
                      + Set(180, 616.8, "the notes on the lid even after the lantern is drained. V06");
        using var doc = Tag(Build(content));

        AssertInOrder(Read(doc), "Lantern housekeeping", "V00", "V01", "Lantern shelf mark", "V02", "V03", "Wicks from broken or", "V04",
            "Weathered wrappings", "V05", "V06");
    }

    [Fact]
    public void ASheetWithAThirdColumnReadsEntryByEntry()
    {
        // A label, its value wrapped in a column of its own, and a class at the right: three columns of text by their gaps.
        var content = Set(36, 700, "Conditions at the sea") + Set(180, 700, "Lanterns for the outer breakwater,") + Set(420, 700, "Category 3")
                      + Set(180, 689.7, "winter glass")
                      + Set(180, 675.7, "Lanterns for the inner quay") + Set(420, 675.7, "Category 1")
                      + Set(36, 661.7, "Defined shades") + Set(180, 661.7, "Not classified.")
                      + Set(36, 647.7, "Label elements") + Set(180, 647.7, "Shown on the container,") + Set(420, 647.7, "Category 2")
                      + Set(180, 637.4, "as supplied");
        using var doc = Tag(Build(content));

        AssertInOrder(Read(doc), "Conditions at the sea", "outer breakwater", "Category 3", "winter glass", "inner quay", "Category 1",
            "Defined shades", "Not classified.", "Label elements", "Shown on the container", "Category 2", "as supplied");
    }

    [Fact]
    public void ColumnsOfParagraphsOpeningLevelWithEachOtherStayColumns()
    {
        // Two columns of running text in paragraphs of four and five lines, each paragraph of the left opening level with
        // one of the right: no label runs to four lines.
        var content = "";
        for (var block = 0; block < 3; block++)
        {
            var top = 700 - 65.5 * block;
            for (var line = 0; line < 4; line++)
                content += Set(36, top - 10.3 * line, $"the left column runs on and on L{block}{line}");
            for (var line = 0; line < 5; line++)
                content += Set(240, top - 10.3 * line, $"the right column runs on beside it for a line more R{block}{line}");
        }
        using var doc = Tag(Build(content));

        AssertInOrder(Read(doc), "L00", "L03", "L10", "L23", "R00", "R04", "R10", "R24");
    }

    /// <summary>The rows of <paramref name="doc"/>'s tables, each the texts of its cells.</summary>
    private static List<List<string>> Rows(Document doc)
        => doc.TaggedContent.StructTreeRootElement.FindElements<TableTRElement>(true)
            .Select(tr => tr.ChildElements.OfType<StructureElement>().Where(c => c is TableTDElement or TableTHElement)
                .Select(c => string.Concat(c.GetMarkedContent(true).Select(i => i.Text)).Trim()).ToList())
            .ToList();

    [Fact]
    public void ALabelsParagraphRunningOnUnderItIsNoRowOfATable()
    {
        // Two labels with their values, the second value a paragraph of four lines; over them an entry whose value is a
        // word or two, which says nothing of the lines under the labels.
        var content = Set(36, 700, "Defined shades") + Set(180, 700, "None known.")
                      + Set(36, 682, "Label elements")
                      + Set(54, 664, "Lamp colour") + Set(180, 664, "Crimson")
                      + Set(54, 649.4, "Keeper's remark") + Set(180, 649.4, "Burns oil under a cover and may smoke if tilted, so it V00")
                      + Set(180, 639.2, "hangs from two hooks and may need a longer iron V01")
                      + Set(180, 629, "chain, and it is lighted by the keeper with a long V02")
                      + Set(180, 618.8, "taper from the top of the ladder. V03")
                      + Set(54, 604.2, "Remark for the evening");
        using var doc = Tag(Build(content));

        Assert.DoesNotContain(Rows(doc), r => r.Any(c => c.Contains("Lamp colour") || c.Contains("Keeper's remark")));
        AssertInOrder(Read(doc), "Lamp colour", "Crimson", "Keeper's remark", "V00", "V01", "V02", "V03", "Remark for the evening");
    }

    [Fact]
    public void ALineRunningOnAWordSpaceAfterAnIndexSetSmallerIsNoRowOfCells()
    {
        // A formula's variables defined one under another, as a word processor sets them: each variable's letter at 12 pt,
        // its index 8 pt lowered 1.5 pt right after it, and the definition a word space (3 pt) after the index.
        var content = Set(72, 700, "This allowance covers all the reasons for the water to rise in spring.", 12)
                      + Set(72, 676, "where,", 12);
        var defs = new[] { ("1", "= Thaw of the upper meadow snow measured in whole inches"), ("2", "= Rain water of the week carried by ditches.") };
        for (var d = 0; d < defs.Length; d++)
        {
            var y = 652 - 23.6 * d;
            content += Set(144, y, "P", 12) + System.FormattableString.Invariant($"BT /F1 8 Tf 151.2 {y - 1.5} Td ({defs[d].Item1}) Tj ET\n") + Set(159, y, defs[d].Item2, 12);
        }
        content += Set(144, 614.6, "ditch.", 12) + Set(72, 590.8, "This does not count the water let in at the lock.", 12);
        using var doc = Tag(Build(content));

        // Each definition is a line of text, read after the line introducing it - no table of a variable and its definition.
        Assert.DoesNotContain(Rows(doc), r => r.Any(c => c.Contains("Thaw of") || c.Contains("Rain w")));
        AssertInOrder(Read(doc), "where,", "Thaw of the upper", "Rain water o", "ditch.", "let in at the l");
    }

    [Fact]
    public void AMeaningDrawnInTwoPiecesAWordSpaceApartIsOneCellOfItsTable()
    {
        // A list of abbreviations as a word processor sets it, 12 pt: each abbreviation at 72, its meaning at 306, the
        // entries 23.9 pt apart - one meaning drawn as two strings, "small locks gate keeper's" and "notebook", the second
        // a word space (3 pt) after the first.
        var content = "";
        var entries = new[] { ("BARGES", "barges for river freight"), ("NRW", "narrow river winding"), ("SLGK", "small locks gate keeper's"), ("BOTW", "barges for river freight on the wane") };
        for (var e = 0; e < entries.Length; e++)
        {
            var y = 700 - 23.9 * e;
            content += Set(72, y, entries[e].Item1, 12) + Set(306, y, entries[e].Item2, 12);
        }
        content += Set(306 + 25 * 7.2 + 3, 700 - 23.9 * 2, "notebook", 12);
        using var doc = Tag(Build(content));

        // The meaning is one cell, and its row and the one under it rows of the list's table.
        var rows = Rows(doc);
        var slgk = Assert.Single(rows, r => r.Any(c => c.Contains("SLGK")));
        Assert.Equal(2, slgk.Count);
        Assert.Equal("small locks gate keeper's notebook", string.Join(" ", slgk[1].Split(' ', System.StringSplitOptions.RemoveEmptyEntries)));
        Assert.Contains(rows, r => r.Count == 2 && r[0].Contains("BOTW"));
    }

    [Fact]
    public void NumberedHeadingsOverAndUnderRowsOfTwoCellsAreNoRowsOfTheirTable()
    {
        // A section's heading and its first subsection's, in italics, each its number and two blanks on its title; under
        // them at the same pitch three variables with their meanings set further in, and under those the next heading.
        const double Pitch = 27.6;
        string Heading(double y, string number, string title) => Show("F2", 72, y, number) + Show("F2", 72 + Char * (number.Length + 2), y, title);
        var content = Heading(700, "4.2", "Symbols") + Heading(700 - Pitch, "4.2.1", "Variables");
        var variables = new[] { ("R", "The constant of the block multiplication."), ("T", "The authentication tag."), ("t", "The bit length of the tag.") };
        for (var v = 0; v < variables.Length; v++)
            content += Show("F1", 72, 700 - Pitch * (v + 2), variables[v].Item1) + Show("F1", 180, 700 - Pitch * (v + 2), variables[v].Item2);
        content += Heading(700 - Pitch * 5, "4.2.2", "Operations and Functions")
                   + Show("F1", 72, 700 - Pitch * 6, "The operations of this section are applied to bit strings.");
        using var doc = Tag(Build(content));

        // The variables are the table's three rows; no heading is one of them.
        var rows = Rows(doc);
        Assert.Equal(3, rows.Count);
        Assert.DoesNotContain(rows, r => r.Any(c => c.Contains("Symbols") || c.Contains("Variables") || c.Contains("Operations")));
        AssertInOrder(Read(doc), "Symbols", "Variables", "bit length", "Operations and Functions", "bit strings");
    }

    [Fact]
    public void ARangeSetWithItsDashApartIsOneCell()
    {
        // Three rows of a name, a number and a range, the range's numbers and its dash each a string of its own a word
        // space apart ("10", "-", "20").
        var content = "";
        var rows = new[] { ("AMBER VARNISH", "31-42-6", "10", "20"), ("MARIGOLD EXTRACT.", "48013-62-5", "30", "40"), ("LINEN WAX.", "205-73-4", "50", "60") };
        for (var r = 0; r < rows.Length; r++)
        {
            var y = 700 - 13.9 * r;
            content += Set(48, y, rows[r].Item1) + Set(405, y, rows[r].Item2) + Set(510, y, rows[r].Item3) + Set(523.3, y, "-") + Set(531.2, y, rows[r].Item4);
        }
        using var doc = Tag(Build(content));

        var row = Assert.Single(Rows(doc), r => r.Any(c => c.Contains("AMBER VARNISH")));
        Assert.Equal(3, row.Count);
        Assert.Equal("10-20", row[2].Replace(" ", ""));
    }

    [Fact]
    public void RowsOfFewerCellsUnderEachFullRowAndACellOfTwoLinesCentredOnItsRowAreOneTable()
    {
        // An itinerary: a row of headings, then for each of three flights a full row - its last cell broken in two, the
        // halves set 3.5 pt over and under the row's line - and two rows of the first three columns alone.
        var content = Set(89, 700, "Date") + Set(126, 700, "Flight") + Set(168, 700, "Depart") + Set(264, 700, "Time") + Set(300, 700, "Arrive") + Set(455, 700, "Bag");
        var flights = new[] { ("ZT2465", "TROMSO", "07:20", "STAVANGER"), ("ZT2382", "STAVANGER", "10:45", "HARSTADVIK"), ("ZT2397", "HARSTADVIK", "16:10", "STAVANGER") };
        for (var f = 0; f < flights.Length; f++)
        {
            var y = 686.5 - 37 * f;
            content += Set(89, y, "19MAR") + Set(126, y, flights[f].Item1) + Set(168, y, flights[f].Item2) + Set(264, y, flights[f].Item3) + Set(300, y, flights[f].Item4)
                       + Set(455, y + 3.5, "1.0P") + Set(455, y - 3.5, "C")
                       + Set(89, y - 13.5, "19MAR") + Set(126, y - 13.5, flights[f].Item1) + Set(168, y - 13.5, "not before 19MAR")
                       + Set(89, y - 23.5, "19MAR") + Set(126, y - 23.5, flights[f].Item1) + Set(168, y - 23.5, "not after 19MAR");
        }
        using var doc = Tag(Build(content));

        var rows = Rows(doc);
        Assert.Equal(10, rows.Count);
        var full = rows.Where(r => r.Any(c => c.Contains(":"))).ToList();
        Assert.Equal(3, full.Count);
        Assert.All(full, r => Assert.Equal("1.0PC", r[^1].Replace(" ", "")));
        Assert.All(full, r => Assert.Equal(6, r.Count));
    }
}
