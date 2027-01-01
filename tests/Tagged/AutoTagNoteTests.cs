using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of footnotes: small print at the foot of a column opening with a note
/// label is a Note, read after the page's text, and a paragraph the page breaks goes on past it.</summary>
public class AutoTagNoteTests
{
    /// <summary>Letter pages drawing <paramref name="pages"/> with F1 Helvetica.</summary>
    private static byte[] Build(params string[] pages)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(" ", pages.Select((_, i) => $"{4 + 2 * i} 0 R"))}] /Count {pages.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        foreach (var content in pages)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {objects.Count + 2} 0 R " +
                        "/Resources << /Font << /F1 3 0 R >> >> >>");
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

    private static readonly string[] BodyLines =
    {
        "Amber meadows lie beyond the northern fjord where willow and juniper grow along",
        "the quiet valley floor and the slopes above it, and the river turns east under",
        "the ridge before it reaches the lake, whose shore the road follows for a mile",
        "until the village, where the bridge crosses to the mill and the old orchard on",
        "the far bank, with its rows of apple trees and the beehives by the wall, and",
    };

    /// <summary>Body lines of 12 pt from (72, <paramref name="top"/>) down at a 14 pt pitch.</summary>
    private static string Body(double top, params string[] lines)
        => FormattableString.Invariant($"BT /F1 12 Tf 72 {top} Td ") + string.Join(" 0 -14 Td ", lines.Select(l => $"({l}) Tj")) + " ET\n";

    private const string Footnote = "BT /F1 8 Tf 72 100 Td (1 The code and the models are available at the project page.) Tj ET\n";
    private const string NextPage = "then the road climbs again toward the pass and the huts above the tree line.";

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        var options = new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        };
        doc.Convert(options);
        return doc;
    }

    private static string Text(StructureElement el) => string.Concat(el.GetMarkedContent(true).Select(i => i.Text));

    [Fact]
    public void AFooterOfTheOddPagesAndAnotherOfTheEvenOnesAreBothRunningLines()
    {
        // Five pages: the first with a footer of its own; on the others the title stands at the left of the odd
        // pages and at the right of the even ones, the page's number at the other side - each on two pages only.
        string Page(int n) => Body(700, BodyLines) + (n == 1 ? "BT /F1 9 Tf 250 30 Td (Survey office, the county) Tj ET\n"
            : n % 2 == 1 ? $"BT /F1 9 Tf 72 30 Td (Field notes of the season) Tj ET\nBT /F1 9 Tf 530 30 Td ({n}) Tj ET\n"
            : $"BT /F1 9 Tf 72 30 Td ({n}) Tj ET\nBT /F1 9 Tf 420 30 Td (Field notes of the season) Tj ET\n");
        using var doc = Tag(Build(Enumerable.Range(1, 5).Select(Page).ToArray()));

        var content = Text(doc.TaggedContent.StructTreeRootElement);
        Assert.DoesNotContain("Field notes", content);
        Assert.Contains("Amber meadows", content);
    }

    [Fact]
    public void AChaptersFooterNumberingItsPagesAsTheBooksDoesIsARunningLine()
    {
        // Twelve pages: the book's title beside the page's number at the foot of the even ones; at the foot of the odd
        // ones the title of the page's chapter - three chapters, each title on two pages only - beside the number.
        var chapters = new[] { "Soil samples of the season", "Mill records, Version 2.0.2", "River levels of the season" };
        string Page(int n) => Body(700, BodyLines) + (n % 2 == 0 ? $"BT /F1 9 Tf 72 30 Td ({n}) Tj ET\nBT /F1 9 Tf 100 30 Td (Field notes of the season) Tj ET\n"
            : $"BT /F1 9 Tf 380 30 Td ({chapters[(n - 1) / 4]}) Tj ET\nBT /F1 9 Tf 530 30 Td ({n}) Tj ET\n");
        using var doc = Tag(Build(Enumerable.Range(1, 12).Select(Page).ToArray()));

        var content = Text(doc.TaggedContent.StructTreeRootElement);
        Assert.DoesNotContain("Soil samples", content);
        Assert.DoesNotContain("Mill records", content);
        Assert.DoesNotContain("River levels", content);
        Assert.Contains("Amber meadows", content);
    }

    [Fact]
    public void AChapterOfOneOddPageHasItsFooterWhereThePagesBesideItHaveTheirs()
    {
        // Eleven pages: the book's title beside the page's number at the foot of the even ones; at the foot of the odd
        // ones the title of the page's chapter beside the number - two chapters of two odd pages each, then one whose
        // title stands on one page alone, level with the feet of the pages beside it. Another page closes its text, a
        // little over its foot, with a line ending in that page's own number.
        var chapters = new[] { "Soil samples of the season", "Mill records of the season" };
        string Page(int n) => Body(700, BodyLines) + (n == 6 ? "BT /F1 9 Tf 72 60 Td (the levels are set out in the table on page 6) Tj ET\n" : "")
            + (n % 2 == 0 ? $"BT /F1 9 Tf 72 30 Td ({n}) Tj ET\nBT /F1 9 Tf 100 30 Td (Field notes of the season) Tj ET\n"
            : $"BT /F1 9 Tf 380 30 Td ({(n == 9 ? "Notices to the reader" : chapters[(n - 1) / 4 % 2])}) Tj ET\nBT /F1 9 Tf 530 30 Td ({n}) Tj ET\n");
        using var doc = Tag(Build(Enumerable.Range(1, 11).Select(Page).ToArray()));

        var content = Text(doc.TaggedContent.StructTreeRootElement);
        Assert.DoesNotContain("Notices to the reader", content);
        Assert.DoesNotContain("Soil samples", content);
        Assert.Contains("the levels are set out in the table on page 6", content);
    }

    [Fact]
    public void TheFrontMattersFootersNumberedInRomanNumeralsAreRunningLines()
    {
        // Fourteen pages: four of front matter numbered ii to iv at their foot, ten of the body numbered 1 to 10. The
        // book's title stands beside the number on the even pages of both; the third page's foot says "Contents iii", a
        // line of that page alone; and one page of the body closes with a line opening with a word of numeral letters.
        string Page(int p)
        {
            var number = p > 4 ? (p - 4).ToString(System.Globalization.CultureInfo.InvariantCulture) : new[] { "", "ii", "iii", "iv" }[p - 1];
            var foot = p == 1 ? "" : p % 2 == 0 ? $"BT /F1 9 Tf 72 30 Td ({number}) Tj ET\nBT /F1 9 Tf 100 30 Td (Field notes of the season) Tj ET\n"
                : p == 3 ? $"BT /F1 9 Tf 480 30 Td (Contents) Tj ET\nBT /F1 9 Tf 530 30 Td ({number}) Tj ET\n"
                : p == 7 ? "BT /F1 9 Tf 72 60 Td (mix the samples by hand) Tj ET\n" : "";
            return Body(700, BodyLines) + foot;
        }
        using var doc = Tag(Build(Enumerable.Range(1, 14).Select(Page).ToArray()));

        var content = Text(doc.TaggedContent.StructTreeRootElement);
        Assert.DoesNotContain("Field notes of the season", content);
        Assert.DoesNotContain("Contents", content);
        Assert.Contains("mix the samples by hand", content);
        Assert.Contains("Amber meadows", content);
    }

    [Fact]
    public void ALineAtThePagesFootOnTwoPagesStatingNoPageNumberIsThePagesText()
    {
        // The same line closes two of twelve pages, ending in a number that is not its page's: no running line.
        string Page(int n) => Body(700, BodyLines) + (n % 2 == 0 ? $"BT /F1 9 Tf 72 30 Td ({n}) Tj ET\nBT /F1 9 Tf 100 30 Td (Field notes of the season) Tj ET\n"
            : n is 3 or 7 ? "BT /F1 9 Tf 72 60 Td (Samples were weighed on scale 40) Tj ET\n" : "");
        using var doc = Tag(Build(Enumerable.Range(1, 12).Select(Page).ToArray()));

        Assert.Contains("Samples were weighed", Text(doc.TaggedContent.StructTreeRootElement));
    }

    [Fact]
    public void AFooterWhoseLineBoxReachesAHairOverTheBandIsARunningLine()
    {
        // The footer's letters stand in the page's foot band; only the box of its line - its size over its baseline -
        // reaches over the band's edge.
        string Page(int n) => Body(700, BodyLines) + $"BT /F1 10 Tf 72 71.5 Td (Field notes of the season, page {n}) Tj ET\n";
        using var doc = Tag(Build(Enumerable.Range(1, 4).Select(Page).ToArray()));

        var content = Text(doc.TaggedContent.StructTreeRootElement);
        Assert.DoesNotContain("Field notes", content);
        Assert.Contains("Amber meadows", content);
    }

    [Fact]
    public void AFootnoteIsANoteReadAfterTheTextThePageBreaks()
    {
        using var doc = Tag(Build(Body(700, BodyLines) + Footnote, Body(700, NextPage)));
        var root = doc.TaggedContent.StructTreeRootElement;
        var note = Assert.Single(root.FindElements<NoteElement>(true));
        Assert.Equal("1 The code and the models are available at the project page.", Text(note));
        var paragraph = Assert.Single(root.FindElements<ParagraphElement>(true));
        Assert.StartsWith("Amber meadows", Text(paragraph));
        Assert.EndsWith("by the wall, and then the road climbs again toward the pass and the huts above the tree line.", Text(paragraph));
        var blocks = root.FindElements<StructureElement>(true).Where(e => e is NoteElement or ParagraphElement).ToList();
        Assert.Equal(new[] { "P", "Note" }, blocks.Select(e => e.S.Name));
    }

    // Notes hanging their wrapped lines in spaces, all lines starting at one edge, and a legend set out left under them.
    private const string SpacedNotes = "BT /F1 8 Tf 72 140 Td"
        + " ( 1.  The code and the models are available at the project page, with the data the tables of this) Tj"
        + " 0 -9 Td (      paper were computed from and the scripts that computed them.) Tj"
        + " 0 -9 Td ( 2.  Measured on the second of the two machines described in the section on the setup.) Tj"
        + " 0 -9 Td ( 3.  The survey ran over two summers, the second of them after the station was moved to the) Tj"
        + " 0 -9 Td (      ridge above the lake, where the wind is steadier and the snow melts later.) Tj"
        + " -22 -9 Td (r=revised.  n.a.=not available.) Tj ET\n";

    [Fact]
    public void FootnotesHangingInSpacesAreANoteEachWithTheirLegendAfterThem()
    {
        using var doc = Tag(Build(Body(700, BodyLines.Concat(BodyLines).ToArray()) + SpacedNotes, Body(700, NextPage)));
        var root = doc.TaggedContent.StructTreeRootElement;
        var notes = root.FindElements<NoteElement>(true).Select(Text).ToList();
        Assert.Equal(3, notes.Count);
        Assert.StartsWith(" 1.", notes[0]);
        Assert.Contains("computed them.", notes[0]);
        Assert.StartsWith(" 2.", notes[1]);
        Assert.StartsWith(" 3.", notes[2]);
        Assert.EndsWith("melts later.", notes[2].TrimEnd());
        var blocks = root.FindElements<StructureElement>(true).Where(e => e is NoteElement or ParagraphElement).ToList();
        // (the next page's text, set in the body's size, goes on with no legend set small at the foot of this one)
        Assert.Equal(new[] { "P", "Note", "Note", "Note", "P", "P" }, blocks.Select(e => e.S.Name));
        Assert.Equal("r=revised.  n.a.=not available.", Text(blocks[^2]).Trim());
    }

    [Fact]
    public void ALabelSetSmallAtTheHeadOfAPageGoesOnWithNoTextOfThePageBefore()
    {
        // A figure's label - two short lines in small type, in lower case - opens the next page over the page's text; the
        // page before ends in the middle of a sentence.
        var label = "BT /F1 7 Tf 90 720 Td (leaf) Tj 0 -8 Td (data) Tj ET\n";
        var under = Body(660, "The road climbs again toward the pass and the huts above the tree line,", "where the snow lies late into the summer.");
        using var doc = Tag(Build(Body(700, BodyLines), label + under));
        var items = doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).ToList();
        var last = Assert.Single(items, i => i.Text.Contains("beehives by the wall"));
        var leaf = Assert.Single(items, i => i.Text.Trim() == "leaf");
        Assert.NotSame(last.Element, leaf.Element);
    }

    [Fact]
    public void SmallPrintWithBodyTextBelowItIsNoNote()
    {
        var note = "BT /F1 8 Tf 72 400 Td (1 A remark set small between the body's paragraphs.) Tj ET\n";
        using var doc = Tag(Build(Body(700, BodyLines) + note + Body(300, BodyLines)));
        var root = doc.TaggedContent.StructTreeRootElement;
        Assert.Empty(root.FindElements<NoteElement>(true));
        Assert.Contains(root.FindElements<ParagraphElement>(true), p => Text(p).StartsWith("1 A remark"));
    }

    [Fact]
    public void ANumberedClauseAtTheFootOfASheetSetInSmallerTypeThroughoutIsNoNote()
    {
        // The document's body is 12 pt; this sheet of it is printed in 8 pt from top to foot, its clauses numbered.
        var sheet = "BT /F1 8 Tf 72 700 Td (The parties agree to the terms printed on this sheet and to the schedule of charges after them,) Tj"
            + " 0 -10 Td (which the buyer has read and which no later writing of either party sets aside.) Tj"
            + " 0 -24 Td (18. The seller is and remains an independent contractor in all that it does under these terms.) Tj ET\n";
        using var doc = Tag(Build(Body(700, BodyLines.Concat(BodyLines).ToArray()), sheet));
        var root = doc.TaggedContent.StructTreeRootElement;
        Assert.Empty(root.FindElements<NoteElement>(true));
        Assert.Contains(root.FindElements<StructureElement>(true), e => Text(e).StartsWith("18. The seller"));
    }
}
