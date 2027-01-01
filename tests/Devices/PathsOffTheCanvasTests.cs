using System.Collections.Generic;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>A path lying wholly off the canvas is not drawn - but its stroke is as wide as its pen,
/// and a line under the page's edge still paints the part of its width that reaches the page.</summary>
public class PathsOffTheCanvasTests
{
    private const int PageSide = 200;
    private static readonly (byte R, byte G, byte B) Red = (255, 0, 0);
    private static readonly (byte R, byte G, byte B) Paper = (255, 255, 255);

    private static byte[] Pdf(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageSide} {PageSide}] /Contents 4 0 R >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        };
        var body = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(body.Length);
            body.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = body.Length;
        body.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) body.Append(offset.ToString("D10")).Append(" 00000 n \n");
        body.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xref).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(body.ToString());
    }

    // The colour at a point of the page, in points from its lower left corner.
    private static (byte R, byte G, byte B) At(RgbaBuffer picture, int x, int y)
    {
        var sample = ((PageSide - y) * picture.Width + x) * 4;
        return (picture.Data[sample], picture.Data[sample + 1], picture.Data[sample + 2]);
    }

    [Fact]
    public void ALineUnderThePagesEdge_PaintsTheWidthThatReachesThePage()
    {
        // A line five points under the page, twenty wide: its upper five points are on the page.
        using var document = Document.Open(Pdf("1 0 0 RG 20 w 20 -5 m 180 -5 l S"));

        var picture = new SoftwarePageRenderer().RenderPage(document.Pages[1], 72);

        Assert.Equal(Red, At(picture, 100, 3));
        Assert.Equal(Paper, At(picture, 100, 8));
    }

    [Fact]
    public void AMitreUnderThePagesEdge_PaintsItsPointOnThePage()
    {
        // A sharp corner whose path stays ten points under the page: its mitre points up into it.
        using var document = Document.Open(Pdf("1 0 0 RG 8 w 10 M 90 -60 m 100 -10 l 110 -60 l S"));

        var picture = new SoftwarePageRenderer().RenderPage(document.Pages[1], 72);

        Assert.Equal(Paper, At(picture, 100, 20));
        Assert.Equal(Red, At(picture, 100, 4));
    }

    [Fact]
    public void AFigureOffThePage_LeavesThePageBare()
    {
        using var document = Document.Open(Pdf("1 0 0 rg 20 -90 160 40 re f 1 0 0 RG 4 w 20 260 m 180 260 l S"));

        var picture = new SoftwarePageRenderer().RenderPage(document.Pages[1], 72);

        Assert.Equal(Paper, At(picture, 100, 2));
        Assert.Equal(Paper, At(picture, 100, 198));
        Assert.Equal(Paper, At(picture, 100, 100));
    }
}
