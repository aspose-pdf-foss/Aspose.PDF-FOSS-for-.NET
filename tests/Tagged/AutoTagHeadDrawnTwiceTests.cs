using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>A running head drawn twice where it stands - a page placed into another brings its head along, and the
/// outer page draws its own over it - says its words once: read as "VI VI" it was no line the other pages repeat, and
/// stood in the page's text as a heading.</summary>
public class AutoTagHeadDrawnTwiceTests
{
    private static byte[] Build(IReadOnlyList<string> contents)
    {
        const int First = 4;
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(" ", contents.Select((_, k) => $"{First + 2 * k} 0 R"))}] /Count {contents.Count} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        for (var k = 0; k < contents.Count; k++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {First + 2 * k + 1} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            objects.Add($"<< /Length {contents[k].Length} >>\nstream\n{contents[k]}\nendstream");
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

    private static string Text(double size, double x, double y, string text)
        => System.FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    private const double HeadSize = 14, OuterHeadSize = 12, HeadLeft = 289.9, HeadFoot = 789.8, Again = 1.7;
    private const int Pages = 5, DrawnTwiceOn = 2;

    /// <summary>A page under the head "VI": drawn once, or twice a little apart as a placed page's head under its outer
    /// page's is.</summary>
    private static string Page(int n, bool twice)
        => Text(HeadSize, HeadLeft, HeadFoot, "VI") + (twice ? Text(OuterHeadSize, HeadLeft + Again, HeadFoot, "VI") : "")
           + Text(9, 50, 700, $"Vessels bound for berth {n} should send their time of arrival a day in advance and")
           + Text(9, 50, 689, "confirm it on the morning of arrival through the port's control station.");

    [Fact]
    public void AHeadDrawnTwiceIsTheRunningHeadTheOtherPagesRepeat()
    {
        using var doc = new Document(new MemoryStream(Build(Enumerable.Range(1, Pages).Select(n => Page(n, n <= DrawnTwiceOn)).ToList())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var said = doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text.Trim()).ToList();
        // No page says its head in its text - the pages drawing it twice no more than the others.
        Assert.DoesNotContain("VI", said);
        Assert.Contains(said, t => t.Contains("berth 1"));
    }
}
