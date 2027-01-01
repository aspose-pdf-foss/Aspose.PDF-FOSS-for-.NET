using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>A list item's own items, each a dash and its text set where the item's text starts, are the item's: the line a
/// dashed one wraps to starts under that one's text, further in than the item's, and neither ends the list nor stands as
/// a paragraph after it. Out of a list - an item gone on from the page before - a dashed line and the line it wraps to
/// are one paragraph, hanging from the dash, and the next dashed line another. An item whose first line's text is set a
/// blank further in than the other items' wraps to where theirs start, and stays whole.</summary>
public class AutoTagDashedItemsTests
{
    private const string Bullet = "\u0095", Dash = "\u0096";

    private static string Text(double x, double y, string text)
        => FormattableString.Invariant($"BT /F1 10 Tf 1 0 0 1 {x} {y} Tm ({text}) Tj ET\n");

    // A dashed line as a manual sets it: the dash, three quarters of an em, then its text, in one string.
    private static string Dashed(double x, double y, string text)
        => FormattableString.Invariant($"BT /F1 10 Tf 1 0 0 1 {x} {y} Tm [({Dash})-750({text})] TJ ET\n");

    private static Document Tagged(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        };
        var ms = new MemoryStream();
        void Write(string s) { var b = Encoding.GetEncoding("ISO-8859-1").GetBytes(s); ms.Write(b, 0, b.Length); }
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
        ms.Position = 0;
        var doc = new Document(ms);
        using var log = new MemoryStream();
        doc.Convert(new PdfFormatConversionOptions(log, PdfFormat.PDF_UA_1, ConvertErrorAction.None) { AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true } });
        return doc;
    }

    // The elements of the structure tagged so, in order, each with all the text it holds.
    private static List<(string Tag, string Text)> Elements(Document doc, string tag)
    {
        var found = new List<(string, string)>();
        void Walk(Element e)
        {
            if (e is not StructureElement se) return;
            if (se.StructureType?.Tag == tag) found.Add((tag, string.Concat(se.GetMarkedContent(true).Select(i => i.Text))));
            foreach (var child in se.ChildElements) Walk(child);
        }
        Walk(doc.TaggedContent.StructTreeRootElement);
        return found;
    }

    private const string Head = "BT /F1 16 Tf 1 0 0 1 72 720 Tm (Planning the new garden) Tj ET\n";

    [Fact]
    public void AListItemKeepsItsDashedItemsAndTheLinesTheyWrapTo()
    {
        using var doc = Tagged(Head + Text(174, 690, "Fill in the lists below for the beds of the lower kitchen garden:")
                               + Text(174, 675, Bullet) + Text(184, 675, "The lists for the vegetables of the lower garden:")
                               + Dashed(184, 660, "The list for mending the fence of the first onion bed on")
                               + Text(196.5, 648, "page 100")
                               + Dashed(184, 633, "The list for the second onion bed, and under it:")
                               + Dashed(196.5, 618, "The list for its upper corner, which is the one that the gardener waters on")
                               + Text(209, 606, "page 114")
                               + Dashed(196.5, 591, "The list for its lower corner")
                               + Text(174, 576, Bullet) + Text(184, 576, "The list for digging the long trench.")
                               + Text(174, 561, Bullet) + Text(184, 561, "The list for planting the long trench."));
        // One list of three items; the first holds its dashed items, those under one of them, and every line they wrap to.
        Assert.Single(Elements(doc, "L"));
        var bodies = Elements(doc, "LBody");
        Assert.Equal(3, bodies.Count);
        foreach (var said in new[] { "first onion bed", "page 100", "second onion bed", "upper corner", "page 114", "lower corner" })
            Assert.Contains(said, bodies[0].Text);
        Assert.DoesNotContain(Elements(doc, "P"), p => p.Text.Contains("page 1"));
    }

    [Fact]
    public void ADashedLineOutOfAListHangsWithTheLineItWrapsTo()
    {
        using var doc = Tagged(Dashed(184, 720, "Tie the string on the first stake to the lowest branch of the pear in the")
                               + Text(196.5, 708, "corner, and to the top rail of the fence.")
                               + Dashed(184, 693, "Tie the string on the second stake to the same.")
                               + Dashed(184, 678, "Tie the string on the third stake to the lowest branch of the pear in the")
                               + Text(196.5, 666, "corner, to its neighbours and to the top rail of the fence.")
                               + Text(174, 640, "Helpers who want to pick the cherries need the following kinds of ladder, which")
                               + Text(174, 628, "the owner of the orchard keeps for them in the long shed."));
        var dashed = Elements(doc, "P").Where(p => p.Text.Contains("Tie the string")).ToList();
        // Each dashed line is a paragraph, with the line it wraps to.
        Assert.Equal(3, dashed.Count);
        Assert.Contains("top rail of the fence", dashed[0].Text);
        Assert.DoesNotContain("second stake", dashed[0].Text);
        Assert.Contains("its neighbours", dashed[2].Text);
    }

    [Fact]
    public void AnItemWhoseFirstLineIsSetABlankFurtherInWrapsWhereTheOthersStart()
    {
        using var doc = Tagged(Head + Text(174, 690, "To lift the key of the sluice and to carry it to the shed, do these steps:")
                               + Text(174, 675, "1.") + Text(190, 675, "On the bank of the mill pond, go down to the platform of the sluice.")
                               + Text(174, 660, "2.") + Text(194, 660, "In the box with the number of the old key, look for the hook of the brass")
                               + Text(190, 648, "one you want to carry to the long shed, and the label on the hook.")
                               + Text(174, 633, "3.") + Text(190, 633, "Turn the wheel that lifts the sluice."));
        // The second step's first line starts four points further in than the other steps' text; its second line starts
        // where theirs does, and is the step's.
        Assert.Single(Elements(doc, "L"));
        var bodies = Elements(doc, "LBody");
        Assert.Equal(3, bodies.Count);
        Assert.Contains("one you want to carry", bodies[1].Text);
    }
}
