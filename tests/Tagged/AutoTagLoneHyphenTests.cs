using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a word broken over its line whose hyphen the page shows in a face of its own (the text in one
/// font, its hyphens in another): the hyphen is read with the word it ends - the word goes on whole on the next line, the
/// break noted at its first part's end - where a hyphen read by itself stayed, a space after it.</summary>
public class AutoTagLoneHyphenTests
{
    /// <summary>A page drawing <paramref name="content"/> with F1 Times-Roman and F2 Helvetica.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [5 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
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

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    // A paragraph of four lines, 13 pt apart; the second line ends in a word's first part, its hyphen shown right after
    // it in the other face.
    private const string Paragraph =
        "BT /F1 11 Tf 72 700 Td (The purpose of the review, the methods of the work and the correlation between) Tj ET\n"
        + "BT /F1 11 Tf 72 687 Td (the data and the purpose of the analyses are separate, yet intercon) Tj /F2 11 Tf (-) Tj ET\n"
        + "BT /F1 11 Tf 72 674 Td (nected with the integration of the models and the analysis of the system,) Tj ET\n"
        + "BT /F1 11 Tf 72 661 Td (and with the selection of the experts or of the team.) Tj ET\n";

    [Fact]
    public void AWordBrokenWithAHyphenOfAnotherFaceGoesOnWhole()
    {
        using var doc = Tag(Build(Paragraph));
        var items = doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).ToList();

        var text = string.Concat(items.Select(i => i.Text));
        Assert.Contains("yet interconnected with", text);
        // The break is noted where the hyphen stood, and no item is the hyphen alone.
        Assert.Contains(items, i => i.Text.EndsWith("intercon", System.StringComparison.Ordinal) && i.HyphenBreaks.Contains(i.Text.Length));
        Assert.DoesNotContain(items, i => i.Text.Trim() == "-");
    }
}
