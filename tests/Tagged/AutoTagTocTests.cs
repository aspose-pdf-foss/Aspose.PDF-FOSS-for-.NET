using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a table of contents: its entries - a number, a title, leader dots and the page they lead to,
/// the pages ending at one edge - are a TOC of TOCIs, each read whole, never taken as a table, a column of numbers or notes.</summary>
public class AutoTagTocTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Helvetica, F2 Helvetica-Bold and F3 Times-Italic.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [5 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 6 0 R /Resources << /Font << /F1 3 0 R /F2 4 0 R /F3 7 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Times-Italic /Encoding /WinAnsiEncoding >>",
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

    private static string Text(string font, double size, double x, double y, string text)
        => System.FormattableString.Invariant($"BT /{font} {size} Tf {x} {y} Td ({text}) Tj ET\n");

    // One entry: its number where its level sets it, its title further in, leader dots and its page ending at 540 pt
    // (a digit of 10 pt Helvetica is 5.56 pt wide).
    private static string Entry(double y, string font, double numberX, string number, double titleX, string title, string page)
        => Text(font, 10, numberX, y, number) + Text(font, 10, titleX, y, title)
           + Text("F1", 10, 300, y, new string('.', 60)) + Text("F1", 10, 540 - 5.56 * page.Length, y, page);

    /// <summary>A table of contents: level-one entries in bold, their numbers at the margin; level-two entries set in.</summary>
    internal static string Contents()
        => Text("F1", 14, 72, 707, "Table of Contents")
           + Entry(688, "F2", 72, "1", 96, "PURPOSE", "1") + Entry(671, "F2", 72, "2", 96, "AUTHORITY", "1")
           + Entry(654, "F2", 72, "3", 96, "DEFINITIONS AND SYMBOLS", "2")
           + Entry(637, "F1", 84, "3.1", 120, "Definitions", "2") + Entry(625, "F1", 84, "3.2", 120, "Symbols", "5")
           + Entry(608, "F2", 72, "4", 96, "ELEMENTS", "7") + Entry(591, "F1", 84, "4.1", 120, "Block Cipher", "7")
           + Entry(579, "F1", 96, "4.1.1", 132, "Operations and Functions", "8")
           + Text("F1", 12, 72, 500, "The body of the page goes on under the contents, a paragraph of its own.");

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    private static string TextOf(StructureElement el) => string.Concat(el.GetMarkedContent(true).Select(i => i.Text)).Trim();

    [Fact]
    public void EntriesEndingInLeaderDotsAndAPageAreATocOfTociReadWhole()
    {
        using var doc = Tag(Build(Contents()));
        var all = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();
        var toc = Assert.Single(all, e => e.S.Name == "TOC");
        var entries = toc.FindElements<StructureElement>(false).Where(e => e.S.Name == "TOCI").ToList();
        Assert.Equal(8, entries.Count);
        // Each entry holds its number, its title and its page, in that order.
        Assert.StartsWith("1", TextOf(entries[0]));
        Assert.Contains("PURPOSE", TextOf(entries[0]));
        Assert.StartsWith("3.2", TextOf(entries[4]));
        Assert.EndsWith("5", TextOf(entries[4]));
        // No table, no notes: the numbers stand in their entries.
        Assert.DoesNotContain(all, e => e.S.Name is "Table" or "Note");
        // The body under the contents is no entry.
        Assert.DoesNotContain("The body", TextOf(toc));
    }

    // An entry of a table of contents set in two columns: its title at the column's start, leader dots, its page ending
    // 228 pt further on (a digit of 9 pt Helvetica is 5 pt wide, a dot 2.5 pt).
    private static string ColumnEntry(double x, double y, string title, string page)
        => Text("F1", 9, x, y, title) + Text("F1", 9, x + 90, y, new string('.', 53)) + Text("F1", 9, x + 228 - 5 * page.Length, y, page);

    [Fact]
    public void AContentsSetInTwoColumnsReadsItsLeftColumnThenItsRight()
    {
        // Four entries a column, a gutter of 20 pt between; the right column's lines stand 5 pt under the left's, and its
        // first on the left's second: the columns are not level row for row.
        var titles = new[] { "Planning", "Installing", "Configuring", "Upgrading" };
        var content = Text("F1", 14, 72, 707, "Contents")
            + string.Concat(titles.Select((t, i) => ColumnEntry(72, 680 - 12 * i, t + " the client", (i + 3).ToString(System.Globalization.CultureInfo.InvariantCulture))
                                                    + ColumnEntry(320, 668 - (i == 0 ? 0 : 5) - 12 * i, t + " the server", (i + 40).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        using var doc = Tag(Build(content));
        var entries = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "TOCI").Select(TextOf).ToList();
        Assert.Equal(2 * titles.Length, entries.Count);
        // Each entry is one column's: the left column's four, then the right's.
        Assert.All(entries.Take(titles.Length), e => Assert.Contains("the client", e));
        Assert.All(entries.Skip(titles.Length), e => Assert.Contains("the server", e));
        Assert.DoesNotContain(entries, e => e.Contains("the client") && e.Contains("the server"));
    }

    [Fact]
    public void AnEntryWhoseTitleLeavesNoRoomForLeaderDotsIsAnEntryAllTheSame()
    {
        // Three entries with leader dots, then two whose titles fill the line: a dot or none, and the page at the entries' edge.
        var content = Text("F1", 14, 72, 707, "Contents")
            + ColumnEntry(72, 680, "Planning the stable", "3") + ColumnEntry(72, 668, "Building the stable", "4") + ColumnEntry(72, 656, "Painting the stable", "5")
            + Text("F1", 9, 72, 644, "Drawing for building the stable on a corner of its own") + Text("F1", 9, 295, 644, "6")
            + Text("F1", 9, 72, 632, "Drawing for furnishing the stable on that corner .") + Text("F1", 9, 295, 632, "7")
            + Text("F1", 12, 72, 560, "The body of the page goes on under the contents, a paragraph of its own.");
        using var doc = Tag(Build(content));
        var entries = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "TOCI").Select(TextOf).ToList();
        Assert.Equal(5, entries.Count);
        Assert.StartsWith("Drawing for building", entries[3]);
        Assert.EndsWith("6", entries[3]);
        Assert.StartsWith("Drawing for furnishing", entries[4]);
    }

    // An index's page: heads at the margin, their entries set in under them in lower case, each closed by its page.
    private static readonly string[] IndexHeads = { "binding", "covers", "frames", "sewing" };
    private static readonly string[] IndexEntries = { "checking the load", "fastening the parts", "testing by hand" };

    private static string IndexPage()
    {
        var s = new System.Text.StringBuilder(Text("F1", 14, 72, 720, "Index"));
        var y = 700.0;
        for (var h = 0; h < IndexHeads.Length; h++)
        {
            s.Append(Text("F1", 9, 72, y, IndexHeads[h]));
            y -= 11;
            for (var e = 0; e < IndexEntries.Length; e++, y -= 11)
                s.Append(Text("F1", 9, 84, y, IndexEntries[e] + " " + (20 + 7 * h + e).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        return s.ToString();
    }

    [Fact]
    public void AnEntryOfAnIndexEndsWhereItsPageDoesThoughTheNextStartsInLowerCase()
    {
        using var doc = Tag(Build(IndexPage()));
        var paragraphs = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "P").Select(TextOf).ToList();
        // Every entry is a paragraph of its own: none holds two entries' texts.
        Assert.DoesNotContain(paragraphs, t => IndexEntries.Count(t.Contains) > 1);
        Assert.Equal(IndexHeads.Length, paragraphs.Count(t => t.StartsWith(IndexEntries[1], System.StringComparison.Ordinal)));
    }

    [Fact]
    public void ALineOfProseEndingInANumberGoesOnInItsParagraph()
    {
        // No index: a paragraph's lines, one of them ending in a number, the next going on in lower case.
        var content = Text("F1", 12, 72, 700, "The frame carries the load of the test without a crack for 12")
            + Text("F1", 12, 72, 686, "hours and the covers are sewn evenly with no thread left loose,")
            + Text("F1", 12, 72, 672, "while the fittings are fastened where the drawing sets them.");
        using var doc = Tag(Build(content));
        var paragraphs = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "P").Select(TextOf).ToList();
        Assert.Contains(paragraphs, t => t.Contains("for 12") && t.Contains("hours and"));
    }

    [Fact]
    public void LinesOfAnIndexsColumnsStandingNearLevelAreNoTable()
    {
        // Three columns of an index, each set down the page on its own: the first stands 3 pt off the other two, whose
        // lines are level. Entries fill their columns, but for three lines running that are short in all three - heads
        // at the column's edge, entries set in under them.
        var brief = new[]
        {
            new[] { "", "sewing, checking 371", "threads 369" },
            new[] { "covers", "frame and fittings fastened", "fittings fastened by hand there" },
            new[] { "binding 289", "by hand 322", "testing 196, 206" },
        };
        var s = new System.Text.StringBuilder(Text("F1", 14, 72, 720, "Index"));
        for (var r = 0; r < 34; r++)
            for (var c = 0; c < 3; c++)
            {
                var y = 690 - 10 * r - (c == 0 ? 3 : 0);
                if (r is >= 16 and <= 18)
                {
                    if (brief[r - 16][c].Length > 0) s.Append(Text("F1", 8, 72 + 164 * c + (r == 17 ? 0 : 12), y, brief[r - 16][c]));
                    continue;
                }
                // (an entry that fills its column, its page ending short of the gutter)
                // (in the first column, and in the third on every other line, the page stands apart from the words)
                var x = 72 + 164 * c + (r % 5 == 0 ? 0 : 12);
                var page = (100 + 30 * c + r).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (c == 0 || (c == 2 && r % 2 == 0)) s.Append(Text("F1", 8, x, y, "fastening the parts of the frame")).Append(Text("F1", 8, x + 119, y, page));
                else s.Append(Text("F1", 8, x, y, "fastening the parts of the frame " + page));
            }
        using var doc = Tag(Build(s.ToString()));
        var all = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();
        Assert.DoesNotContain(all, e => e.S.Name == "Table");
    }

    [Fact]
    public void TheTextBetweenTheRevisionBarsOfTwoColumnsIsThePagesText()
    {
        // A contents in two columns, the right one three rows shorter, a revision bar in the margin before each column
        // beside every line of it, set as a publishing system sets them: the font at 1 pt scaled by the text matrix, the
        // titles at 8.9802 pt and the bars at 9.978 pt on the very baseline of the line they mark. On the first row
        // the left column's entry begins - its title's first line, no page after it - between the two bars.
        static string Set(double size, double x, double y, string text)
            => System.FormattableString.Invariant($"BT /F1 1 Tf {size} 0 0 {size} {x} {y} Tm ({text}) Tj ET\n");
        static string SetEntry(double x, double y, string title, string page)
            => Set(8.9802, x, y, title) + Set(8.9802, x + 90, y, new string('.', 53)) + Set(8.9802, x + 228 - 5 * page.Length, y, page);
        var content = Text("F1", 14, 72, 750, "Contents") + Set(8.9802, 59.8677, 720.1587, "Updating the repositories for searches across") + SetEntry(323.3, 720.1587, "Removing the server", "39");
        for (var row = 1; row < 9; row++)
        {
            var (y, page) = (720.1587 - 10.9757 * row, (row + 3).ToString(System.Globalization.CultureInfo.InvariantCulture));
            content += SetEntry(59.8677, y, "Planning the stable", page) + (row < 6 ? SetEntry(323.3, y, "Planning the server", "4" + page) : "");
        }
        content += string.Concat(Enumerable.Range(0, 9).Select(row => Set(9.978, 47.8942, 720.1587 - 10.9757 * row, "|") + (row < 6 ? Set(9.978, 299.3, 720.1587 - 10.9757 * row, "|") : "")));
        using var doc = Tag(Build(content));

        var read = string.Concat(doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text));
        Assert.Contains("Updating the repositories for searches across", read);
        Assert.Contains("Removing the server", read);
    }

    [Fact]
    public void LevelLinesOfAContentsColumnsAreNoRowsOfATable()
    {
        // A contents in two columns, thirty rows 11 pt apart, the right column four rows shorter, an entry of each column on every row but two: there
        // each column holds the first line of a title that goes on under it - no dots, no page. The left column's lines
        // stand 2 pt over the right one's throughout.
        var content = Text("F1", 14, 72, 707, "Contents");
        for (var row = 0; row < 30; row++)
        {
            var y = 690 - 11 * row;
            var page = (row + 3).ToString(System.Globalization.CultureInfo.InvariantCulture);
            content += row is 10 or 12
                ? Text("F1", 9, 72, y + 2, "Components of the client for the") + Text("F1", 9, 320, y, "Increasing the sizes of the pool for")
                : ColumnEntry(72, y + 2, "Planning the stable", page) + (row < 26 ? ColumnEntry(320, y, "Planning the server", "1" + page) : "");
        }
        using var doc = Tag(Build(content));

        var root = doc.TaggedContent.StructTreeRootElement;
        Assert.DoesNotContain(root.FindElements<StructureElement>(true), e => e.S.Name == "Table");
        var read = string.Concat(root.GetMarkedContent(true).Select(i => i.Text));
        Assert.Contains("Components of the client for the", read);
        Assert.Contains("Increasing the sizes of the pool for", read);
    }

    [Fact]
    public void LinesOfAnIndexsColumnsOutOfStepAreNoRowsOfATableHoweverMany()
    {
        // An index in three columns, sixty lines 10 pt apart in each: the middle column's lines stand 5 pt over the left
        // one's and the right column's 2 pt under them. Most lines draw an entry's page as a piece of its own, in one column or two by
        // turns; on four lines running each column's entry is drawn whole, so those lines split into three pieces alike.
        var content = Text("F1", 14, 84, 720, "Index");
        // (drawn as an index is: one column after the other)
        foreach (var (x, up, words, whole) in new[] { (84, 0, "configuring the pool", 1), (224, 5, "exporting the keys", -1), (399, -2, "deploying the client", 0) })
            for (var row = 0; row < 60; row++)
            {
                var y = 690 - 10 * row + up;
                var page = (row + 101).ToString(System.Globalization.CultureInfo.InvariantCulture);
                content += whole < 0 || row % 3 == whole || row is >= 18 and < 22
                    ? Text("F1", 8, x, y, words + " " + page) : Text("F1", 8, x, y, words) + Text("F1", 8, x + 96, y, page);
            }
        using var doc = Tag(Build(content));

        var root = doc.TaggedContent.StructTreeRootElement;
        Assert.DoesNotContain(root.FindElements<StructureElement>(true), e => e.S.Name == "Table");
        // (each column reads down the page on its own: the left column's lines before the middle one's)
        var read = string.Concat(root.GetMarkedContent(true).Select(i => i.Text));
        Assert.True(read.LastIndexOf("configuring the pool", System.StringComparison.Ordinal) < read.IndexOf("exporting the keys", System.StringComparison.Ordinal));
    }

    [Fact]
    public void AnEntryDrawnWholeWithItsPageAndNoLeaderDotsIsAnEntry()
    {
        // Three entries with leader dots; then a title drawn in one string with its page, ending where their pages end
        // (its letters 5 pt wide each, its blanks 2.5 pt: 150 pt in all).
        var content = Text("F1", 14, 72, 707, "Contents")
            + ColumnEntry(72, 680, "Planning the stable", "3") + ColumnEntry(72, 668, "Building the stable", "4") + ColumnEntry(72, 656, "Painting the stable", "5")
            + Text("F1", 9, 149.9, 644, "deep open pond had bone ended 346")
            + Text("F1", 12, 72, 560, "The body of the page goes on under the contents, a paragraph of its own.");
        using var doc = Tag(Build(content));
        var entries = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "TOCI").Select(TextOf).ToList();
        Assert.Equal(4, entries.Count);
        Assert.StartsWith("deep open pond", entries[3]);
        Assert.EndsWith("346", entries[3]);
    }

    [Fact]
    public void AHeadingBetweenEntriesEndsTheirListAndReadsBeforeTheEntriesUnderIt()
    {
        // The contents, then the figures and the tables each under a heading of its own.
        var page = Text("F2", 16, 72, 720, "Contents")
                   + Entry(696, "F1", 72, "1", 96, "Purpose", "1") + Entry(684, "F1", 72, "2", 96, "Authority", "1") + Entry(672, "F1", 72, "3", 96, "Elements", "2")
                   + Text("F2", 16, 72, 640, "Figures")
                   + Entry(616, "F1", 72, "A", 96, "Phase noise", "3") + Entry(604, "F1", 72, "B", 96, "Density mask", "4") + Entry(592, "F1", 72, "C", 96, "Pointing loss", "5")
                   + Text("F2", 16, 72, 560, "Tables")
                   + Entry(536, "F1", 72, "I", 96, "Frequency bands", "6") + Entry(524, "F1", 72, "II", 96, "Downlink band", "7") + Entry(512, "F1", 72, "III", 96, "Parameters", "8")
                   + Text("F1", 12, 72, 460, "The body of the page goes on under the contents, a paragraph of its own.");
        using var doc = Tag(Build(page));
        var read = string.Concat(doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text));
        // Each heading is read where it stands: after the entries over it, before those under it.
        Assert.True(read.IndexOf("Elements") < read.IndexOf("Figures"));
        Assert.True(read.IndexOf("Figures") < read.IndexOf("Phase noise"));
        Assert.True(read.IndexOf("Pointing loss") < read.IndexOf("Tables"));
        Assert.True(read.IndexOf("Tables") < read.IndexOf("Frequency bands"));
        // The entries under each heading are a list of their own.
        Assert.Equal(3, doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Count(e => e.S.Name == "TOC"));
    }

    [Fact]
    public void AnEntryIsSetFromItsStartNeverFlushRight()
    {
        using var doc = Tag(Build(Contents()));
        var entries = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "TOCI").ToList();
        Assert.NotEmpty(entries);
        foreach (var entry in entries)
            Assert.Null(entry.Attributes.GetAttributes(AttributeOwnerStandard.Layout).GetAttribute(AttributeKey.TextAlign));
        // A level-two entry states how far in its level sets it.
        var set = entries.First(e => TextOf(e).StartsWith("3.1")).Attributes.GetAttributes(AttributeOwnerStandard.Layout).GetAttribute(AttributeKey.StartIndent);
        Assert.NotNull(set);
        Assert.InRange(set!.GetNumberValue() ?? 0, 10, 14);
    }

    [Fact]
    public void NumberedHeadingsOneUnderAnotherAreNoTable()
    {
        // A section's heading and its first subsection's right under it, each a number set apart from its title, in bold.
        var page = Text("F1", 12, 72, 740, "The designers of the mode submitted it, and they discuss its security in detail.")
                   + Text("F2", 12, 72, 700, "4") + Text("F2", 12, 90, 700, "Definitions, Abbreviations, and Symbols")
                   + Text("F2", 12, 72, 680, "4.1") + Text("F2", 12, 108, 680, "Definitions and Abbreviations")
                   + Text("F1", 12, 72, 650, "The terms used in this document are defined as follows, in their order.");
        using var doc = Tag(Build(page));
        var all = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();
        Assert.DoesNotContain(all, e => e.S.Name == "Table");
        Assert.Contains(all, e => (e.S.Name == "P" || e.S.Name.StartsWith("H")) && TextOf(e).Contains("4.1 Definitions and Abbreviations"));
    }

    [Fact]
    public void NumberedHeadingsInItalicsOneUnderAnotherAreNoTable()
    {
        // A subsection's heading and its first part's under it, a blank line between, each a number set apart from its
        // title, in italics.
        var page = Text("F3", 12, 72, 700, "5.2.1") + Text("F3", 12, 97.5, 700, " ") + Text("F3", 12, 108, 700, "Authenticated Encryption Function")
                   + Text("F1", 12, 72, 686.2, " ") + Text("F3", 12, 72, 672.4, "5.2.1.1") + Text("F3", 12, 108.5, 672.4, " ") + Text("F3", 12, 115.2, 672.4, "Input Data")
                   + Text("F1", 12, 72, 658.6, " ") + Text("F1", 12, 72, 644.8, "Given the selection of an approved block cipher and key, there are three inputs.");
        using var doc = Tag(Build(page));
        var all = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();
        Assert.DoesNotContain(all, e => e.S.Name == "Table");
        Assert.Contains(all, e => (e.S.Name == "P" || e.S.Name.StartsWith("H")) && TextOf(e).Contains("5.2.1.1 Input Data"));
    }

    // Clauses of a standard a line each: a number in parts, set apart from its text, in the text's own face.
    private static readonly string[] Clauses = { "The covers are sewn evenly and no thread is left loose.", "The frame carries the load of the test without a crack.", "The fittings are fastened where the drawing sets them." };

    private static string Clause(int at, double y) => Text("F1", 12, 72, y, "4.1." + (at + 7)) + Text("F1", 12, 112, y, Clauses[at]);

    private static void AssertClausesReadOn(Document doc, int count)
    {
        var all = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();
        Assert.DoesNotContain(all, e => e.S.Name == "Table");
        // Each clause reads its number and then its text, none a column of numbers beside a column of texts.
        for (var at = 0; at < count; at++)
            Assert.Contains(all, e => (e.S.Name == "P" || e.S.Name == "LI" || e.S.Name.StartsWith("H")) && TextOf(e).Replace(" ", "").Contains(("4.1." + (at + 7) + Clauses[at]).Replace(" ", "")));
        Assert.DoesNotContain(all, e => TextOf(e).Replace(" ", "").Contains("4.1.74.1.8"));
        // ... and each is a paragraph of its own.
        Assert.DoesNotContain(all, e => e.S.Name == "P" && TextOf(e).Contains("4.1.7") && TextOf(e).Contains("4.1.8"));
    }

    [Fact]
    public void TwoNumberedClausesALineEachAreNoTable()
    {
        var page = Text("F1", 12, 72, 740, "The seat meets the requirements of this standard and of the drawings approved for it.")
                   + Clause(0, 700) + Clause(1, 684)
                   + Text("F1", 12, 72, 650, "The parts bought in meet the standards that apply to them and are inspected.");
        using var doc = Tag(Build(page));
        AssertClausesReadOn(doc, 2);
    }

    [Fact]
    public void ThreeNumberedClausesALineEachAreNoColumns()
    {
        var page = Text("F1", 12, 72, 740, "The seat meets the requirements of this standard and of the drawings approved for it.")
                   + Clause(0, 700) + Clause(1, 684) + Clause(2, 668)
                   + Text("F1", 12, 72, 634, "The parts bought in meet the standards that apply to them and are inspected.");
        using var doc = Tag(Build(page));
        AssertClausesReadOn(doc, 3);
    }

    [Fact]
    public void HeadingsNumberedInPartsOverTheirParagraphsFirstLineAreNoTable()
    {
        // A standard's headings, each a number in parts and its title set apart in the text's own weight, and under them
        // the paragraph's first line, whose first word stands a little off the figures after it - as a script's letters
        // stand off Latin figures: two pieces, as each heading is, the word ending where the longer number does.
        var page = Text("F1", 12, 72, 760, "value.")
                   + Text("F1", 12, 72, 736, "4.4.13") + Text("F1", 12, 116, 736, "Height adjustment durability")
                   + Text("F1", 12, 72, 712, "4.4.13.1") + Text("F1", 12, 126, 712, "Criteria")
                   + Text("F1", 12, 93, 688, "Run") + Text("F1", 12, 117.6, 688, "6000 cycles; before and after them the speed of the pan is noted, and")
                   + Text("F1", 12, 72, 672, "the wiring and the noise of the motor are checked.");
        using var doc = Tag(Build(page));

        var all = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();
        Assert.DoesNotContain(all, e => e.S.Name == "Table");
        Assert.Contains(all, e => e.S.Name == "P" && TextOf(e).Replace(" ", "").Contains("Run6000cycles") && TextOf(e).Contains("are checked."));
    }

    [Fact]
    public void EquationsALineEachAreNoTable()
    {
        // The key beside a plot: each line a symbol and, a little off it, the value it stands for.
        var page = Text("F1", 12, 72, 740, "The loads the seat is tested under are these, each held for two seconds.")
                   + Text("F1", 12, 300, 700, "W2") + Text("F1", 12, 322, 700, "= 980N")
                   + Text("F1", 12, 300, 684, "W3") + Text("F1", 12, 322, 684, "= 98N")
                   + Text("F1", 12, 72, 650, "The curve is drawn from the loads and the sizes measured under each.");
        using var doc = Tag(Build(page));

        Assert.DoesNotContain(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true), e => e.S.Name == "Table");
    }

    [Fact]
    public void AClauseItsFormulaAndTheLineAfterItAreReadDownThePageNotInTwoColumns()
    {
        // A clause - its number in parts, its text set apart after it - a formula set in under it and a short line at the
        // margin after the formula: the number and the short line end left of where the clause's text starts.
        var page = Text("F1", 10.5, 70.8, 420, "4.5.2.6.2.5") + Text("F1", 10.5, 138.8, 420, "The seat is set at the angle the design states for it.")
                   + Text("F1", 10.5, 70.8, 351, "4.5.2.6.3.1") + Text("F1", 10.5, 138.8, 351, "The rate is worked out by the formula under here.")
                   + Text("F1", 10.5, 276.2, 327, "Tf = Py over Px")
                   + Text("F1", 10.5, 91.8, 305, "where")
                   + Text("F1", 10.5, 91.8, 289, "Py is the density measured on the model, and Px the density measured on the body.");
        using var doc = Tag(Build(page));

        var read = string.Concat(doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text));
        int At(string text) => read.IndexOf(text, StringComparison.Ordinal);
        Assert.True(At("4.5.2.6.3.1") < At("The rate is worked out") && At("The rate is worked out") < At("Tf = Py") && At("Tf = Py") < At("where"), read);
    }

    // A root's sign over a fraction set on one line, drawn in strokes: the sign's three strokes, its bar and the slash.
    private const string RootAndSlash = "0.5 w 300 331.4 m 301.1 332.1 l S 301.1 331.8 m 302.7 327.6 l S 303 327.6 m 305.4 340.5 l S 305.4 340.5 m 330.3 340.5 l S 316.1 328.2 m 319.1 337.8 l S\n";

    [Fact]
    public void ALineStatingWhatASymbolEqualsWithASignDrawnAmongItsLettersIsAFormula()
    {
        // "Tf = root of Py/Px": the letters text in the text's own face, the root's sign and the slash strokes.
        var formula = Text("F1", 10.5, 276.2, 327, "Tf=") + Text("F1", 9.5, 319.8, 328.1, "Px") + Text("F1", 9.5, 305.8, 328.1, "Py");
        string Page(bool drawn) => Text("F1", 10.5, 70.8, 351, "The rate is worked out by the formula under here, from the two densities measured.")
                                   + formula + (drawn ? RootAndSlash : string.Empty)
                                   + Text("F1", 10.5, 91.8, 305, "where Py is the density measured on the model, and Px the one on the body.");
        using var doc = Tag(Build(Page(drawn: true)));
        var found = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true), e => e.S.Name == "Formula");
        Assert.Contains("Tf=", TextOf(found).Replace(" ", ""));
        // (the same line with nothing drawn in it is a paragraph)
        using var plain = Tag(Build(Page(drawn: false)));
        Assert.DoesNotContain(plain.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true), e => e.S.Name == "Formula");
    }

    [Fact]
    public void AmountsBesideFiguresALineEachStayATable()
    {
        // (figures with a full stop beside other figures are a table's amounts, no section's number)
        var page = Text("F1", 12, 72, 740, "The retention times measured for each sample are listed below.")
                   + Text("F1", 12, 72, 700, "5.0") + Text("F1", 12, 160, 700, "25.0 minutes")
                   + Text("F1", 12, 72, 684, "7.5") + Text("F1", 12, 160, 684, "30.0 minutes");
        using var doc = Tag(Build(page));
        Assert.Contains(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true), e => e.S.Name == "Table");
    }
}
