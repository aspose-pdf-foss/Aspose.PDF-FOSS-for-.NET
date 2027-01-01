using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Reading back what an author's tags hold when a shading paints it: a gradient through an outline is a drawing
/// over the outline's box, in no one colour.</summary>
public class MarkedShadingReadTests
{
    /// <summary>A tagged page: a Figure (MCID 0), a logo's ring 34 pt across at (470, 708) painted by a gradient through its
    /// outline (`W* n`, `sh`); and a heading's paragraph (MCID 1).</summary>
    private static byte[] BuildTagged()
    {
        const string ring = "504 725 m 504 734.4 496.4 742 487 742 c 477.6 742 470 734.4 470 725 c 470 715.6 477.6 708 487 708 c "
                            + "496.4 708 504 715.6 504 725 c h 496 725 m 496 730 492 734 487 734 c 482 734 478 730 478 725 c "
                            + "478 720 482 716 487 716 c 492 716 496 720 496 725 c h ";
        const string content =
            "/Figure <</MCID 0>> BDC q " + ring + "W* n /Sh1 sh Q EMC\n" +
            "/P <</MCID 1>> BDC BT /F1 12 Tf 80 605 Td (Linked basics) Tj ET EMC\n";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R /MarkInfo << /Marked true >> /StructTreeRoot 4 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /StructParents 0 /Contents 9 0 R "
                + "/Resources << /Font << /F1 10 0 R >> /Shading << /Sh1 11 0 R >> >> >>",
            "<< /Type /StructTreeRoot /K 5 0 R /ParentTree 8 0 R >>",
            "<< /Type /StructElem /S /Document /P 4 0 R /K [6 0 R 7 0 R] >>",
            "<< /Type /StructElem /S /Figure /P 5 0 R /Pg 3 0 R /K 0 >>",
            "<< /Type /StructElem /S /P /P 5 0 R /Pg 3 0 R /K 1 >>",
            "<< /Nums [0 [6 0 R 7 0 R]] >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 612 0] /Extend [true true] "
                + "/Function << /FunctionType 2 /Domain [0 1] /C0 [0.2 0.6 0.7] /C1 [0.1 0.3 0.4] /N 1 >> >>",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    [Fact]
    public void AGradientThroughAnOutlineIsADrawingOverTheOutlinesBoxInNoOneColour()
    {
        using var doc = new Document(new MemoryStream(BuildTagged()));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        var drawing = Assert.Single(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing);
        Assert.InRange(drawing.Rectangle.LLX, 469, 471);
        Assert.InRange(drawing.Rectangle.URY, 741, 743);
        Assert.Null(drawing.ForegroundColor);
    }
}
