using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Text shown wholly outside the box its content is clipped to is no text of the page: a page placed into
/// another brings its own number along, drawn under the box the placing clips it to, and the outer page draws its own
/// beside it. The clipped number is left out of the document; what else stands on its line stays.</summary>
public class AutoTagClippedAwayTextTests
{
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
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

    private static string Text(double size, double x, double y, string text)
        => System.FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    // The placed page is clipped to a box from ClipFoot up; its own number stands under that, the outer page's number
    // a little lower beside it and the week's label at the left on the inner number's line.
    private const double ClipFoot = 52.753, ClipHeight = 732.444, InnerNumberFoot = 33.3, OuterNumberFoot = 26.3;

    private static string Page()
        => Text(10, 290.7, OuterNumberFoot, "6.7") + Text(10, 70.9, InnerNumberFoot, "Wk37/31")
           + System.FormattableString.Invariant($"q 0.275 {ClipFoot} 595 {ClipHeight} re W n\n") + Text(10, 290.8, InnerNumberFoot, "6.6")
           + Text(9, 50.3, 720, "The family looking after the lower meadow and the orchard is the miller's, who keep a")
           + Text(9, 50.3, 709, "careful record of the water in the pond through the whole of the dry season.") + "Q\n";

    [Fact]
    public void ANumberDrawnUnderTheBoxItsPageIsClippedToIsLeftOut()
    {
        using var doc = new Document(new MemoryStream(Build(Page())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var said = string.Join(" ", doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text.Trim()));
        var hidden = string.Join(" ", doc.Pages[1].GetArtifactContent().Select(a => a.Text.Trim()));
        // The clipped number is no text of the page; the text shown within the clip is.
        Assert.DoesNotContain("6.6", said);
        Assert.Contains("6.6", hidden);
        Assert.Contains("careful record", said);
        // What else stands on the clipped number's line is not taken down with it.
        Assert.DoesNotContain("Wk37/31", hidden.Replace("6.6", ""));
    }
    // A foot line the clip hides whole - the paper's own, of words set far apart in one show and its number in
    // another - with the publication's number on a line of its own above it.
    private static string PageWithAHiddenFootLine()
        => System.FormattableString.Invariant($"q 0 {ClipFoot} 595 {ClipHeight} re W n\n")
           + Text(9, 39, InnerNumberFoot - 10, "Paper No. 736                              Alderbrook") + Text(9, 480, InnerNumberFoot - 10, "Page 1 of 8")
           + Text(9, 50.3, 720, "The family looking after the lower meadow and the orchard is the miller's, who keep a")
           + Text(9, 50.3, 709, "careful record of the water in the pond through the whole of the dry season.") + "Q\n"
           + Text(9, 290, InnerNumberFoot + 6, "195");

    [Fact]
    public void ALineClippedAwayWholeIsReadAsBefore()
    {
        using var doc = new Document(new MemoryStream(Build(PageWithAHiddenFootLine())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var read = string.Join(" ", doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text.Trim()));
        // No piece of the hidden line is taken out of it: it garbles no line that is seen.
        Assert.Contains("Paper No. 736", read);
        Assert.Contains("Alderbrook", read);
        Assert.Contains("Page 1 of 8", read);
    }
}
