using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>A piece set larger than a line's text, on a foot of its own a little under the line's, that stands in a gap
/// the line's words leave for it - a chart's sign between "cable," and ", joining:" - is read as a piece of that line,
/// between the words round it. Read on its own foot it was a line of its own in a larger size: a heading after the
/// sentence it stands in.</summary>
public class AutoTagPieceInItsGapTests
{
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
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

    // The entry's words end at Gap, the sign - set twice their size, its foot under theirs - fills SignWidth, and the
    // words go on right after it.
    private const double TextSize = 9, SignSize = 18, Gap = 238, SignWidth = 12, SignDrop = 5.4;

    private static string Page()
        => Text(TextSize, 70, 720, "Amber meadows lie beyond the northern fjord where willow and juniper grow along the")
           + Text(TextSize, 70, 709, "quiet valley floor and the slopes above it, and the river turns east under the ridge.")
           + Text(TextSize, 70, 670, "Insert") + Text(TextSize, 141, 670, "submarine power cable,")
           + Text(SignSize, Gap, 670 - SignDrop, "S") + Text(TextSize, Gap + SignWidth, 670, ", joining the two shores")
           + Text(TextSize, 70, 640, "The cable is laid in spring, when the ice has left the sound and the water is low.");

    [Fact]
    public void APieceStandingInAGapOfALineIsReadBetweenTheWordsRoundIt()
    {
        using var doc = new Document(new MemoryStream(Build(Page())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var elements = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .Select(e => (Tag: e.StructureType?.Tag ?? "", Text: string.Concat(e.GetMarkedContent(false).Select(i => i.Text)))).Where(e => e.Text.Trim().Length > 0).ToList();
        var line = Assert.Single(elements, e => e.Text.Contains("submarine power cable,"));
        // The sign is said in its line, after the words before it and before those after it; no block of its own.
        var sign = line.Text.IndexOf("S", line.Text.IndexOf("cable,", System.StringComparison.Ordinal), System.StringComparison.Ordinal);
        Assert.True(sign > 0 && sign < line.Text.IndexOf(", joining", System.StringComparison.Ordinal), line.Text);
        Assert.DoesNotContain(elements, e => e.Text.Trim() == "S");
    }
    // A reference to the positions above stands at the right on the sign's foot, shown after a blank and the gap that
    // sets it at the positions' edge: the blank at the letters' edge, the reference a tab's room further.
    private const double LetterEdge = 368, ReferenceFoot = 6.6, ReferenceGap = 2100;

    private static string PageWithAReference()
        => Text(TextSize, 70, 720, "Amber meadows lie beyond the northern fjord where willow and juniper grow along the")
           + Text(TextSize, 70, 709, "quiet valley floor and the slopes above it, and the river turns east under the ridge.")
           + Text(TextSize, 141, 670, "legend, No 4") + Text(SignSize, 196, 670 - SignDrop, "S") + Text(TextSize, 196 + SignWidth, 670, ", within:")
           + System.FormattableString.Invariant($"BT /F1 {TextSize} Tf {LetterEdge} {670 - ReferenceFoot} Td [( ) -{ReferenceGap} (\\(a\\)-\\(d\\) )] TJ (above) Tj ET\n")
           + Text(TextSize, 70, 640, "The legend is moved in spring, when the ice has left the sound and the water is low.");

    [Fact]
    public void AMarkShownAfterItsGapOnTheFootOfALinesSignStaysInTheText()
    {
        using var doc = new Document(new MemoryStream(Build(PageWithAReference())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var read = string.Concat(doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text));
        // The mark "(a)-(d) above", read into the line of the legend it stands a little under, is text of the page still.
        Assert.Contains("(a)-(d)", read);
        Assert.Contains("above", read);
    }
}
