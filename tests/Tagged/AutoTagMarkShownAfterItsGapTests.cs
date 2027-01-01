using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>A mark a line opens with that the page shows together with the gap before it - two wide blanks, then
/// "(a)", in one show that starts well left of the letter - is text of the line it stands on: the show ends in the
/// line, wherever its middle falls. Left out of the line it was in no element of the tree, and a reader of the tags
/// never met it.</summary>
public class AutoTagMarkShownAfterItsGapTests
{
    private static readonly string[] Marks = { "(a)", "(b)", "(c)" };

    /// <summary>A notice: lines of its text, and right of them a column of short lines, each a mark and a word, the mark
    /// shown with the gap before it.</summary>
    private static string Notice()
    {
        var c = new System.Text.StringBuilder("BT /F1 9 Tf 70 700 Td (Amber meadows lie beyond the northern fjord where willow and juniper grow along the) Tj "
            + "0 -11 Td (quiet valley floor and the slopes above it, and the river turns east under the ridge.) Tj ET\n");
        for (var k = 0; k < Marks.Length; k++)
        {
            var y = 650 - 30 * k;
            c.Append(System.FormattableString.Invariant($"BT /F1 9 Tf 70 {y} Td (Delete) Tj ET BT /F1 9 Tf 141 {y} Td (depth, close north of the mark:) Tj ET\n"));
            // (the gap is the show's own: two blanks set wide, then the mark)
            c.Append(System.FormattableString.Invariant($"BT /F1 9 Tf 368 {y} Td 8.4 Tw (  \\{Marks[k][0]}{Marks[k][1]}\\{Marks[k][2]}) Tj 0 Tw ET BT /F1 9 Tf 403 {y} Td (above) Tj ET\n"));
        }
        return c.ToString();
    }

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

    [Fact]
    public void AMarkShownWithTheGapBeforeItIsTextOfItsLine()
    {
        using var doc = new Document(new MemoryStream(Build(Notice())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var said = string.Concat(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(false)
            .SelectMany(el => el.GetMarkedContent(true)).Where(i => i.Kind == MarkedContentKind.Text).Select(i => i.Text));
        Assert.All(Marks, mark => Assert.Contains(mark, said));
    }
}
