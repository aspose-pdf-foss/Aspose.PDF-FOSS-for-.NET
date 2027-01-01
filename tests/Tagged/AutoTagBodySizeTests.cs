using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Of sizes set in about as many lines, the body's is the one more of the text is set in: a paper whose
/// references, set smaller in short lines, make as many lines as its body does keeps its body paragraphs.</summary>
public class AutoTagBodySizeTests
{
    private static readonly string[] BodyLines =
    {
        "Amber meadows lie beyond the northern fjord where willow and juniper grow along the",
        "quiet valley floor and the slopes above it, and the river turns east under the ridge",
        "before it reaches the lake, whose shore the road follows for a mile; the survey of the",
        "upper valley was made in two summers, and its figures are set out in the tables below,",
        "with the heights of the stations and the days on which each of them was visited by the",
        "party, the weather it met there and the state of the snow on the passes between them.",
    };

    /// <summary>A page of a paper: twenty-four full lines of its text in 10 pt, and under them as many references in 9 pt,
    /// a short line each.</summary>
    private static string Paper()
    {
        var c = new System.Text.StringBuilder("BT /F1 10 Tf 72 740 Td ");
        c.Append(string.Join(" 0 -12 Td ", Enumerable.Repeat(BodyLines, 4).SelectMany(l => l).Select(l => $"({l}) Tj"))).Append(" ET\n");
        for (var k = 0; k < 4 * BodyLines.Length; k++)
            c.Append(System.FormattableString.Invariant($"BT /F1 9 Tf 72 {440 - 11 * k} Td ([{k + 1}] A. Surveyor, Notes {1900 + k}.) Tj ET\n"));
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

    private static string Text(StructureElement el) => string.Concat(el.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Text).Select(i => i.Text));

    [Fact]
    public void TheBodyOfAPaperWithAsManyLinesOfReferencesAsOfTextIsParagraphs()
    {
        using var doc = new Document(new MemoryStream(Build(Paper())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var root = doc.TaggedContent.StructTreeRootElement;
        // The body's lines are a paragraph - where, the references' lines as many, the smaller size was the body's and
        // each line of the text a heading.
        Assert.DoesNotContain(root.FindElements<HeaderElement>(true), h => Text(h).Contains("Amber meadows") || Text(h).Contains("snow on the passes"));
        Assert.Contains(root.FindElements<ParagraphElement>(true), p => Text(p).Contains("Amber meadows") && Text(p).Contains("snow on the passes"));
    }
}
