using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of one picture drawn in the same band of page after page: a channel's band stamped at the foot of
/// each page by hand stands a little off from page to page, and on the pages of some parts of a book only - it is the
/// pages' own, an artifact and no figure, as a logo repeated at one place is.</summary>
public class AutoTagStampedPictureTests
{
    private const string Body = "BT\n0 0 0 rg\n/F1 12 Tf\n1 0 0 1 40 500 Tm\n[(Call for details of the new edition)] TJ\nET\n";

    /// <summary>Letter pages drawing each of <paramref name="contents"/> with F1 Courier and Im1, an opaque picture of one
    /// grey sample.</summary>
    private static byte[] BuildPages(params string[] contents)
    {
        var kids = string.Join(" ", contents.Select((_, i) => $"{5 + 2 * i} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {contents.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            "<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 /Length 1 >>\nstream\na\nendstream",
        };
        foreach (var (content, i) in contents.Select((c, i) => (c, i)))
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {6 + 2 * i} 0 R /Resources << /Font << /F1 3 0 R >> /XObject << /Im1 4 0 R >> >> >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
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

    private static Document TagPages(params string[] contents)
    {
        var doc = new Document(new MemoryStream(BuildPages(contents)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    /// <summary>Im1 drawn over a box of the page.</summary>
    private static string Picture(double x, double y, double width, double height)
        => FormattableString.Invariant($"q\n{width} 0 0 {height} {x} {y} cm\n/Im1 Do\nQ\n");

    private static int Figures(Document doc) => doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true).Count;

    [Theory]
    // The band stamped at the foot of each page by hand, a little off from page to page.
    [InlineData(4, 4, 0)]
    // A book put together from parts: the band on the pages of one part.
    [InlineData(8, 3, 0)]
    // A picture two pages happen to end with is those pages' figure.
    [InlineData(8, 2, 2)]
    public void OnePictureInTheFootBandOfPageAfterPageIsThePagesOwn(int pages, int stamped, int figures)
    {
        using var doc = TagPages(Enumerable.Range(0, pages).Select(i => Body + (i < stamped ? Picture(14 + 3 * i, 7 + i, 558, 62) : "")).ToArray());
        Assert.Equal(figures, Figures(doc));
    }
}
