using System.Text;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>
/// A radial shading pattern whose two circles stand apart, with a /Background. The blend sweeps
/// a cone from the one circle to the other; a pixel takes the colour of the last circle of the
/// blend through it, which past the end circle's centre is the SMALLER root of the circle
/// equation (the larger lies beyond the end); and the fill takes the background wherever the
/// shading paints nothing. The native surface drew the end disc alone, the software renderer
/// left the far side of the end circle open, and neither painted the background.
/// </summary>
public class RadialConeShadingTests
{
    private const int Page = 200;
    private const int Tolerance = 6;
    private const int BackgroundLevel = 128;

    private static byte[] Pdf()
    {
        var content = Encoding.ASCII.GetBytes("/Pattern cs /P0 scn 0 0 200 200 re f\n");
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Page} {Page}] /Contents 4 0 R /Resources << /Pattern << /P0 5 0 R >> >> >>"),
            Join("<< /Length " + content.Length + " >>\nstream\n", content, "\nendstream"),
            Encoding.ASCII.GetBytes("<< /Type /Pattern /PatternType 2 /Shading << /ShadingType 3 /ColorSpace /DeviceGray /Coords [20 20 10 150 150 20] /Background [0.5] /Function 6 0 R >> >>"),
            Encoding.ASCII.GetBytes("<< /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>"),
        };
        using var ms = new MemoryStream();
        void Write(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        Write("%PDF-1.6\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            Write($"{i + 1} 0 obj\n");
            ms.Write(objects[i], 0, objects[i].Length);
            Write("\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static byte[] Join(string head, byte[] data, string tail)
    {
        using var ms = new MemoryStream();
        var h = Encoding.ASCII.GetBytes(head);
        var t = Encoding.ASCII.GetBytes(tail);
        ms.Write(h, 0, h.Length);
        ms.Write(data, 0, data.Length);
        ms.Write(t, 0, t.Length);
        return ms.ToArray();
    }

    // The grey level at a point of the page (y up, as the shading states it).
    private static int Level(byte[] rgba, int x, int y) => rgba[((Page - y) * Page + x) * 4];

    private static void AssertTheConeAndItsBackground(byte[] rgba)
    {
        // On the axis between the circles: the circle through (85, 85) has parameter 0.586.
        Assert.InRange(Level(rgba, 85, 85), 149 - Tolerance, 149 + Tolerance);
        // Past the end circle's centre the larger root (1.196) is beyond the end; the circle
        // that paints the point is the smaller root's, 0.970.
        Assert.InRange(Level(rgba, 160, 160), 247 - Tolerance, 247 + Tolerance);
        // Near the start circle the blend is dark.
        Assert.InRange(Level(rgba, 22, 22), 0, 40);
        // Beside the cone no circle of the blend passes: the pattern's background.
        Assert.InRange(Level(rgba, 30, 170), BackgroundLevel - Tolerance, BackgroundLevel + Tolerance);
        Assert.InRange(Level(rgba, 170, 30), BackgroundLevel - Tolerance, BackgroundLevel + Tolerance);
    }

    [Fact]
    public void TheSoftwareRendererPaintsTheConeOverTheBackground()
        => AssertTheConeAndItsBackground(new SoftwarePageRenderer().RenderPage(Pdf(), 1, 72).Data);

#pragma warning disable CA1416 // Windows-only renderer, guarded by the attribute
    [WindowsOnlyFact]
    public void TheNativeSurfacePaintsTheConeOverTheBackground()
        => AssertTheConeAndItsBackground(new GdiPlusPageRenderer().RenderPage(Pdf(), 1, 72).Data);
#pragma warning restore CA1416
}
