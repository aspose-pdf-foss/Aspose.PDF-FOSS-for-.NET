using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a page number standing alone at the page's foot: the page's number is the running line, but a
/// number the text's last line goes on in ("... for users, on page" / "273"), a line's pitch under it and starting where it
/// starts, is the text's.</summary>
public class AutoTagNumberRunsOnFromTextTests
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

    /// <summary>A page's text: lines of the body, then a line ending where its number goes on under it.</summary>
    private static string Body(string word)
        => string.Concat(Enumerable.Range(0, 6).Select(i => Text(72, 690 - 14 * i, $"The {word} goes on along this line of the page, line {(char)('a' + i)}.")));

    private static List<string> TaggedTexts(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .SelectMany(e => e.GetMarkedContent(false)).Select(i => i.Text.Trim()).ToList();
    }

    [Fact]
    public void ANumberTheTextsLastLineGoesOnInIsTheText()
    {
        // The running foot at every page's foot; on the first page the text's last line runs down into the foot band, its
        // number on a line of its own under it; on the second the page's number stands under a short line, a form's code.
        var pdf = Build(
            Body("first") + Text(72, 72, "Read as well: the chapter on pruning the old pear trees in winter, on page") + Text(72, 60, "273") + Text(400, 36, "Running foot 11"),
            Body("second") + Text(72, 72, "Form G-145 (Ed. 6/03)") + Text(72, 60, "12") + Text(400, 36, "Running foot 12"),
            Body("third") + Text(400, 36, "Running foot 13"),
            Body("fourth") + Text(400, 36, "Running foot 14"),
            Body("fifth") + Text(400, 36, "Running foot 15"));
        var tagged = TaggedTexts(pdf);
        // The number the line goes on in is the text's; the lone page number and the running foot are not.
        Assert.Contains(tagged, t => t.Contains("273"));
        Assert.DoesNotContain(tagged, t => t == "12");
        Assert.DoesNotContain(tagged, t => t.Contains("Running foot"));
    }
}
