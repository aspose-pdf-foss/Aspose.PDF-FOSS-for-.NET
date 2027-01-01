using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a chapter's heading set at the head of its first page, whose words the running title repeats
/// small on the pages after it: the heading is the page's text, the small lines are the running title.</summary>
public class AutoTagHeadingOverRunningTitleTests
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

    /// <summary>A page's running text: lines of the body under the head band.</summary>
    private static string Body(string word)
        => string.Concat(Enumerable.Range(0, 6).Select(i => Text(72, 690 - 14 * i, $"The {word} goes on along this line of the page, line {(char)('a' + i)}.")));

    [Fact]
    public void AHeadingWhoseWordsTheRunningTitleRepeatsSmallIsThePagesText()
    {
        // The running title, 8 pt, at the head of every page; on the first the chapter's heading, 18 pt, in its words.
        var pdf = Build(
            Text(72, 745, "INTRODUCTION", 18) + Text(480, 752, "INTRODUCTION", 8) + Body("first"),
            Text(480, 752, "INTRODUCTION", 8) + Body("second"),
            Text(480, 752, "INTRODUCTION", 8) + Body("third"));
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });

        var tagged = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .SelectMany(e => e.GetMarkedContent(false)).Where(i => i.Text.Contains("INTRODUCTION")).ToList();
        // The heading alone is tagged: the three small lines are the running title.
        var heading = Assert.Single(tagged);
        Assert.True(heading.Rectangle.Height > 12);
    }
}
