using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a page of notices set in two columns in type a size smaller than the document's body: its
/// text is no footnotes, though a band of the page ends under it - its column goes on down the page, with headings of
/// the body's size under it; a clause's sub-clauses end where the next clause starts further left with its label; and a
/// second telephone number set under the first, after its label, is set at a stop, not flush right.</summary>
public class AutoTagNoticePageTests
{
    /// <summary>Letter pages drawing each of <paramref name="contents"/> with F1 Courier (0.6 of its size a character).</summary>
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
        => FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text.Replace("(", "\\(").Replace(")", "\\)")}) Tj ET\n");

    private const string Words = "the pilot boards the vessel off the fairway buoy and the master reports the draught and the speed of the ship ";

    /// <summary>Lines of prose of <paramref name="chars"/> characters each from (x, top) down, a size and a fifth apart.</summary>
    private static string Prose(double size, double x, double top, int lines, int chars)
        => string.Concat(Enumerable.Range(0, lines).Select(i => Show(size, x, top - 1.2 * size * i,
            string.Concat(Enumerable.Range(i * chars, chars).Select(k => Words[k % Words.Length])).Trim())));

    /// <summary>A first page of the document's body, 9 pt, and the page of notices after it.</summary>
    private static List<StructureElement> Tagged(string notices)
    {
        var doc = new Document(new MemoryStream(Build(Prose(9, 72, 720, 45, 80), notices)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();
    }

    private static string Said(StructureElement e) => string.Join(" ", e.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Text).Select(i => i.Text.Trim()).Where(t => t.Length > 0));

    private static string Dump(List<StructureElement> elements)
        => string.Join(" / ", elements.Where(e => e.S.Name is "P" or "Note" or "LBody" or "H1" or "H2" or "H3").Select(e => e.S.Name + ":" + (Said(e) is { Length: > 70 } said ? said[..70] : Said(e))));

    /// <summary>Where the notices' line <paramref name="row"/> stands: 8 pt lines, 9.6 pt apart, from 726 down.</summary>
    private static double Row(int row) => 726 - 9.6 * row;

    /// <summary>The page of notices: two columns of 8 pt text under 9 pt headings - the left one three lines of prose,
    /// then <paramref name="left"/> from its fifth line, then prose again - a heading across both columns half way down,
    /// and two columns again under it, the left one wider than over the heading.</summary>
    private static string Notices(string left)
        => Show(9, 36, 740, "Port") + Prose(8, 36, Row(0), 3, 52) + left + Prose(8, 36, Row(11), 2, 52)
           + Show(9, 320, 740, "Pilots") + Prose(8, 320, Row(0), 13, 48)
           + Show(9, 36, 560, "NOTICE 287, NEW HARBOUR, approaches and pilotage: delete the section and replace it by what follows")
           + Show(9, 36, 536, "Tugs") + Prose(8, 36, 522, 10, 54)
           + Show(9, 320, 536, "Berths") + Prose(8, 320, 522, 10, 48);

    [Fact]
    public void SmallTextOverABandsEndWithBodyHeadingsUnderItInItsColumnIsNoFootnote()
    {
        var left = Show(8, 36, Row(4), "(4) Pilot boards in these positions, by day and by night:") + Show(8, 47, Row(5), "off the north mole and off the fairway buoy")
                   + Show(8, 36, Row(7), "+00 00 0000 0000 is the number of the keeper's hut.") + Show(8, 36, Row(8), "It is manned by day.");
        var elements = Tagged(Notices(left));
        Assert.True(!elements.Any(e => e.S.Name == "Note"), Dump(elements));
        Assert.True(elements.Any(e => e.S.Name == "P" && Said(e).StartsWith("(4) Pilot boards")), Dump(elements));
    }

    [Fact]
    public void AClausesSubClausesEndWhereTheNextClauseStartsFurtherLeftWithItsLabel()
    {
        var left = Show(8, 36, Row(4), "(a) Northern passes, for the vessels bound north:")
                   + Show(8, 47, Row(5), "(i) 34 26.47S (Centre)") + Show(8, 47, Row(6), "(ii) 34 27.53S (Tankers)")
                   + Show(8, 36, Row(7), "(b) Southern pass: 33 18.40S 142 06.92E (for Lido,")
                   + Show(8, 47, Row(8), "by helicopter.)");
        var elements = Tagged(Notices(left));
        var paragraphs = elements.Where(e => e.S.Name == "P").Select(Said).ToList();
        Assert.True(paragraphs.Contains("(ii) 34 27.53S (Tankers)") && paragraphs.Any(p => p.StartsWith("(b) Southern pass")), Dump(elements));
    }

    [Fact]
    public void ANumberSetUnderTheNumberOverItAfterItsLabelIsSetAtAStopNotFlushRight()
    {
        // "Telephone: " is 11 characters, 4.8 pt each at 8 pt: the second number starts where the first does.
        var left = Show(8, 36, Row(4), "Harbour Master") + Show(8, 47, Row(5), "Telephone: +00 0000 000104") + Show(8, 47 + 11 * 4.8, Row(6), "+00 0000 000107");
        var elements = Tagged(Notices(left));
        var numbers = elements.Where(e => e.S.Name == "P" && Said(e).Contains("000107")).ToList();
        Assert.True(numbers.Count == 1 && Said(numbers[0]) == "Telephone: +00 0000 000104 +00 0000 000107", Dump(elements));
        Assert.NotEqual("End", numbers[0].Attributes.GetAttributes(AttributeOwnerStandard.Layout).GetAttribute(AttributeKey.TextAlign)?.GetNameValue()?.ToString());
    }
}
