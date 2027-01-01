using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a journal's running head whose odd-page form stands on one page only: the title with the
/// page's number at its other end is the running head of the facing page, no text of it.</summary>
public class AutoTagFacingRunningLineTests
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

    [Fact]
    public void TheOddPagesHeadStandingOnOnePageAloneIsTheRunningHeadOfTheFacingPage()
    {
        // A paper of five pages: a title page, a back cover, and between them the even pages headed by their number
        // and the journal's name, the one odd page by the name and its number.
        using var doc = Tag(
            Text(72, 700, "A Study of the Northern Fjord", 18) + Body("title"),
            Text(72, 752, "2") + Text(380, 752, "Survey Research Quarterly") + Body("second"),
            Text(72, 752, "Survey Research Quarterly") + Text(534, 752, "3") + Body("third"),
            Text(72, 752, "4") + Text(380, 752, "Survey Research Quarterly") + Body("fourth"),
            Body("cover"));
        Assert.DoesNotContain(Tagged(doc), t => t.Contains("Survey Research Quarterly"));
    }

    [Fact]
    public void ALineOfTheNamesWordsNumberingAnotherPageIsThePagesText()
    {
        // The same paper, its third page opening with a line of the body that ends in a figure: no number of the page.
        using var doc = Tag(
            Text(72, 700, "A Study of the Northern Fjord", 18) + Body("title"),
            Text(72, 752, "2") + Text(380, 752, "Survey Research Quarterly") + Body("second"),
            Text(72, 752, "Survey Research Quarterly") + Text(534, 752, "1987") + Body("third"),
            Text(72, 752, "4") + Text(380, 752, "Survey Research Quarterly") + Body("fourth"),
            Body("cover"));
        Assert.Contains(Tagged(doc), t => t.Contains("Survey Research Quarterly"));
    }
}
