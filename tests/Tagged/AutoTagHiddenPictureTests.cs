using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a picture the page hides whole under what it paints afterwards: a page made over an older
/// one leaves the old footer's picture in its form, paints the new band's picture over its foot and a white box over
/// the rest of it - a reader sees none of it, and it is no figure of the page. A picture hidden in part, and one under
/// a picture that states a mask, are figures as they were.</summary>
public class AutoTagHiddenPictureTests
{
    private const string Body = "BT\n0 0 0 rg\n/F1 12 Tf\n1 0 0 1 61 600 Tm\n[(Let us start with the first chapter of the book)] TJ\nET\n";
    // The old footer, as its maker draws it: a form holding the picture, drawn in the page's tenths of a point.
    private const string OldFooter = "q\n0.1 0 0 0.1 0 0 cm\nq\n404.398 438.602 4803.6 510 re\nW\nn\nQ\nq\n/Fm1 Do\nQ\nQ\n";
    // The white box filled and outlined over the page's foot, down to the band's top.
    private const string Box = "1 1 1 rg\n1 1 1 RG\n1.99509 w\n16 70 575.535 127.459 re\nB\n";

    /// <summary>The new band's picture (<paramref name="name"/>) drawn across the page's foot.</summary>
    private static string Band(string name) => $"q\n557.885 0 0 62.7749 18 12 cm\n/{name} Do\nQ\n";

    /// <summary>Pages drawing each of <paramref name="contents"/> with F1 Courier, the pictures Im1 and Im2 (opaque, of
    /// one grey sample), Im3 (the same under a soft mask) and Fm1, a form drawing Im1 where the old footer stands.</summary>
    private static byte[] Build(params string[] contents)
    {
        const string form = "q\n4803.6 0 0 510 404.4 438.6 cm\n/Im1 Do\nQ\n";
        const string image = "<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8";
        var kids = string.Join(" ", contents.Select((_, i) => $"{9 + 2 * i} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {contents.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            image + " /Length 1 >>\nstream\na\nendstream",
            image + " /Length 1 >>\nstream\nb\nendstream",
            image + " /SMask 7 0 R /Length 1 >>\nstream\nc\nendstream",
            image + " /Length 1 >>\nstream\nÿ\nendstream",
            $"<< /Type /XObject /Subtype /Form /BBox [404 439 5208 949] /Resources << /XObject << /Im1 4 0 R >> >> /Length {form.Length} >>\nstream\n{form}\nendstream",
        };
        foreach (var (content, i) in contents.Select((c, i) => (c, i)))
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 594.75 841.5] /Contents {10 + 2 * i} 0 R /Resources << /Font << /F1 3 0 R >> "
                        + "/XObject << /Im1 4 0 R /Im2 5 0 R /Im3 6 0 R /Fm1 8 0 R >> >> >>");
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

    /// <summary>How many figures the tagging reads on a page drawing <paramref name="content"/>.</summary>
    private static int Figures(string content)
    {
        using var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true).Count;
    }

    [Fact]
    public void APictureUnderTheBandAndTheBoxPaintedAfterItIsNoFigure()
    {
        Assert.Equal(Figures(Body + Band("Im2") + Box), Figures(OldFooter + Body + Band("Im2") + Box));
        // Under the band alone its top shows: a figure.
        Assert.Equal(Figures(Body + Band("Im2")) + 1, Figures(OldFooter + Body + Band("Im2")));
    }

    [Fact]
    public void APictureUnderOneThatStatesAMaskIsAFigure()
    {
        Assert.Equal(Figures(Body + Band("Im3") + Box) + 1, Figures(OldFooter + Body + Band("Im3") + Box));
    }

    [Fact]
    public void APictureDrawnOverTheBoxIsAFigure()
    {
        Assert.Equal(Figures(Body + Band("Im2") + Box) + 1, Figures(Body + Band("Im2") + Box + OldFooter));
    }
}
