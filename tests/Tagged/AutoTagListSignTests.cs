using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of lists marked by a face of signs: the face draws its bullet under a letter's code, so the
/// items open with that letter in the page's text; they are list items all the same, their labels bullets.</summary>
public class AutoTagListSignTests
{
    /// <summary>A Letter page with F1 Helvetica and F2 a second face, used for signs, each of them a third of an em wide.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [5 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding /FirstChar 32 /LastChar 126 /Widths [" + string.Join(" ", Enumerable.Repeat("330", 95)) + "] >>",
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

    private static string Text(double x, double y, string text, string face = "F1")
        => FormattableString.Invariant($"BT /{face} 10 Tf {x} {y} Td ({text}) Tj ET\n");

    private static readonly string[] Items = { "Amber meadows beyond the northern fjord", "Willow and juniper along the valley floor", "The river turning east under the ridge" };

    /// <summary>A paragraph, then three items of two lines each, every item opening with <paramref name="sign"/> set in
    /// <paramref name="signFace"/> before its text; <paramref name="tail"/> is set in the signs' face under them.</summary>
    private static string Page(string signFace, string tail = "", string sign = "v")
    {
        var s = new System.Text.StringBuilder();
        s.Append(Text(72, 700, "The survey covers the following parts of the district, each walked in spring:"));
        for (var i = 0; i < Items.Length; i++)
        {
            var y = 682 - 27 * i;
            s.Append(Text(72, y, sign, signFace)).Append(Text(83, y, Items[i] + ", as far as the lake")).Append(Text(83, y - 12, "and the road that follows its shore."));
        }
        s.Append(Text(72, 590, "The parts were walked in that order, and the notes of each walk are given below."));
        if (tail.Length > 0) s.Append(Text(72, 570, tail, signFace));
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

    private static List<StructureElement> Named(Document doc, string name) =>
        doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == name).ToList();

    [Fact]
    public void TheSignOfAFaceOfSignsOpeningLinesIsTheirItemsBullet()
    {
        using var doc = Tag(Build(Page("F2")));
        Assert.Equal(Items.Length, Named(doc, "LI").Count);
        Assert.All(Named(doc, "Lbl"), l => Assert.Equal("•", l.ActualText));
    }

    [Fact]
    public void ALetterOpeningLinesInAFaceThatSetsWordsIsTheLinesText()
    {
        // The same letter in the text's own face, and in a second face that sets words elsewhere: no sign of a face of signs.
        using var own = Tag(Build(Page("F1")));
        Assert.Empty(Named(own, "LI"));
        using var worded = Tag(Build(Page("F2", "Notes of the walks")));
        Assert.Empty(Named(worded, "LI"));
        // A capital in a face of its own - an X ticking each line - is the X it shows.
        using var ticked = Tag(Build(Page("F2", sign: "X")));
        Assert.Empty(Named(ticked, "LI"));
    }
}
