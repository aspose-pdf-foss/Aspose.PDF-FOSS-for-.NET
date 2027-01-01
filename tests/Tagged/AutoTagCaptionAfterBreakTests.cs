using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a paragraph running on over a page break whose next page opens with a table's caption:
/// the caption, in the tables' size, goes on with no text.</summary>
public class AutoTagCaptionAfterBreakTests
{
    /// <summary>Letter pages, each drawing its content with F1 Courier.</summary>
    private static byte[] Build(params string[] pages)
    {
        var kids = string.Join(" ", pages.Select((_, i) => $"{4 + 2 * i} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {pages.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
        };
        for (var i = 0; i < pages.Length; i++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {5 + 2 * i} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            objects.Add($"<< /Length {pages[i].Length} >>\nstream\n{pages[i]}\nendstream");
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

    private static string Text(double x, double y, string text, double size = 10)
        => FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    // Full lines of a paragraph (Courier: each 78 characters, from 72 to 540 pt), the last ending in no stop.
    private static readonly string[] Full =
    {
        "Amber meadows lie beyond the northern fjord where willow and juniper grow all",
        "along the quiet valley floor and the slopes above it, and the river turns out",
        "east under the ridge before it reaches the lake, whose shore is followed with",
    };

    private static string Paragraph(double top) => string.Concat(Full.Select((l, i) => Text(72, top - 14 * i, l)));

    // What the paragraph goes on with after the break: its last lines.
    private static string Tail(double top)
        => Text(72, top, "the road for a mile before the pass, where the party of the survey made its") + Text(72, top - 14, "last camp of the summer.");

    private static Document Tag(params string[] pages)
    {
        var doc = new Document(new MemoryStream(Build(pages)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    private static List<string> Tagged(Document doc)
        => doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).SelectMany(e => e.GetMarkedContent(false)).Select(i => i.Text).ToList();

    private static List<string> Paragraphs(Document doc)
        => doc.TaggedContent.StructTreeRootElement.FindElements<ParagraphElement>(true)
            .Select(p => string.Concat(p.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Text).Select(i => i.Text))).ToList();

    [Fact]
    public void ANumberedCaptionInTheTablesSizeOpeningAPageGoesOnWithNoParagraph()
    {
        // The paragraph ends its page mid-sentence, at the page's foot; the next page opens with a table's caption in
        // 9 pt, the table's rows under it, and the paragraph's last lines under those.
        using var doc = Tag(
            Paragraph(100),
            Text(72, 700, "Table 2: Heights of the stations of the survey, as they were read.", 9) + Text(72, 684, "Station", 9) + Text(300, 684, "Height", 9)
            + Text(72, 672, "Upper lake", 9) + Text(300, 672, "412", 9) + Text(72, 660, "Lower lake", 9) + Text(300, 660, "388", 9)
            + Tail(600));
        Assert.DoesNotContain(Paragraphs(doc), p => p.Contains("Table 2:") && p.Contains("Amber meadows"));
    }

    [Fact]
    public void ASentenceOpeningWithATablesNumberInTheTextsSizeGoesOnWithItsParagraph()
    {
        // The same break, the next page opening in the text's own size with a line that names the table.
        using var doc = Tag(
            Paragraph(100),
            Text(72, 700, "Table 2. of the survey, which sets out the heights of the stations along it,") + Tail(686));
        Assert.Contains(Paragraphs(doc), p => p.Contains("Table 2.") && p.Contains("Amber meadows"));
    }
}
