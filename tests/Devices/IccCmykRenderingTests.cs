using System.Text;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>
/// A page whose fills and image lie in an ICCBased CMYK space are drawn through that profile, under
/// the rendering intent in force, on both surfaces. The profile is made by hand (see
/// <see cref="IccCmykProfileTests"/>): its relative colorimetric table makes half black a mid grey,
/// its perceptual table makes every ink a deep blue - so which table drew a pixel shows in its colour.
/// </summary>
public class IccCmykRenderingTests
{
    private const int Page = 100;

    private static byte[] Profile()
    {
        var tags = new List<(string Tag, byte[] Data)>
        {
            ("A2B1", Lut(inked => inked == 0 ? 0xFF00 : 0, _ => 0x8000, _ => 0x8000)),
            ("A2B0", Lut(inked => inked == 0 ? 0xFF00 : 0x6000, _ => 0x8000, inked => inked == 0 ? 0x8000 : 0x4000)),
        };
        var headerSize = 128 + 4 + tags.Count * 12;
        var profile = new List<byte>(new byte[headerSize]);
        var table = new List<(string, int, int)>();
        foreach (var (tag, data) in tags)
        {
            table.Add((tag, profile.Count, data.Length));
            profile.AddRange(data);
        }
        var bytes = profile.ToArray();
        void Put32(int at, uint v) { bytes[at] = (byte)(v >> 24); bytes[at + 1] = (byte)(v >> 16); bytes[at + 2] = (byte)(v >> 8); bytes[at + 3] = (byte)v; }
        Put32(0, (uint)bytes.Length);
        Encoding.ASCII.GetBytes("CMYK").CopyTo(bytes, 16);
        Encoding.ASCII.GetBytes("Lab ").CopyTo(bytes, 20);
        Put32(128, (uint)table.Count);
        for (var i = 0; i < table.Count; i++)
        {
            Encoding.ASCII.GetBytes(table[i].Item1).CopyTo(bytes, 132 + i * 12);
            Put32(136 + i * 12, (uint)table[i].Item2);
            Put32(140 + i * 12, (uint)table[i].Item3);
        }
        return bytes;
    }

    // A lut16 of four inks to Lab over a grid of two points a channel: L*, a*, b* of each node by how many inks it has.
    private static byte[] Lut(Func<int, int> l, Func<int, int> a, Func<int, int> b)
    {
        var lut = new List<byte>();
        void U16(int v) { lut.Add((byte)(v >> 8)); lut.Add((byte)v); }
        void U32(uint v) { lut.Add((byte)(v >> 24)); lut.Add((byte)(v >> 16)); lut.Add((byte)(v >> 8)); lut.Add((byte)v); }
        lut.AddRange("mft2"u8.ToArray()); U32(0);
        lut.Add(4); lut.Add(3); lut.Add(2); lut.Add(0);
        for (var i = 0; i < 9; i++) U32(i % 4 == 0 ? 0x10000u : 0);
        U16(2); U16(2);
        for (var c = 0; c < 4; c++) { U16(0); U16(0xFFFF); }
        for (var node = 0; node < 16; node++)
        {
            var inked = 0;
            for (var bit = 0; bit < 4; bit++) inked += (node >> bit) & 1;
            U16(l(inked)); U16(a(inked)); U16(b(inked));
        }
        for (var c = 0; c < 3; c++) { U16(0); U16(0xFFFF); }
        return lut.ToArray();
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

    // Left half: a fill of half black in the profile's space (intent as given); right half: an image of
    // the same ink in the same space (its own /Intent as given).
    private static byte[] Pdf(string fillIntent, string imageIntent)
    {
        var content = Encoding.ASCII.GetBytes(
            $"/{fillIntent} ri /CS0 cs 0 0 0 0.5 scn 0 0 50 100 re f q 50 0 0 100 50 0 cm /Im0 Do Q\n");
        var image = new byte[4 * 4 * 4];
        for (var i = 0; i < 16; i++) image[i * 4 + 3] = 128;
        var profile = Profile();
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Page} {Page}] /Contents 4 0 R /Resources << /ColorSpace << /CS0 [/ICCBased 6 0 R] >> /XObject << /Im0 5 0 R >> >> >>"),
            Join("<< /Length " + content.Length + " >>\nstream\n", content, "\nendstream"),
            Join($"<< /Type /XObject /Subtype /Image /Width 4 /Height 4 /ColorSpace [/ICCBased 6 0 R] /BitsPerComponent 8 /Intent /{imageIntent} /Length {image.Length} >>\nstream\n", image, "\nendstream"),
            Join($"<< /N 4 /Alternate /DeviceCMYK /Length {profile.Length} >>\nstream\n", profile, "\nendstream"),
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

    private static (int R, int G, int B) Pixel(byte[] rgba, int x, int y)
    {
        var i = (y * Page + x) * 4;
        return (rgba[i], rgba[i + 1], rgba[i + 2]);
    }

    private static void AssertNeutralGrey((int R, int G, int B) p, string what)
    {
        Assert.True(Math.Abs(p.R - p.G) <= 2 && Math.Abs(p.G - p.B) <= 2, $"{what} is {p}, not neutral");
        Assert.InRange(p.R, 112, 126);
    }

    private static void AssertBlue((int R, int G, int B) p, string what) =>
        Assert.True(p.B > p.R + 40 && p.B > p.G + 20, $"{what} is {p}, not the perceptual table's blue");

    private static void AssertThroughTheProfile(Func<byte[], byte[]> render)
    {
        // Relative colorimetric: half black is the profile's mid grey (L* 50), where the generic table gives a warm grey.
        var relative = render(Pdf("RelativeColorimetric", "RelativeColorimetric"));
        AssertNeutralGrey(Pixel(relative, 25, 50), "the fill");
        AssertNeutralGrey(Pixel(relative, 75, 50), "the image");
        // The perceptual intent - of the fill by ri, of the image by its own /Intent - takes the A2B0 table.
        var perceptual = render(Pdf("Perceptual", "Perceptual"));
        AssertBlue(Pixel(perceptual, 25, 50), "the fill");
        AssertBlue(Pixel(perceptual, 75, 50), "the image");
    }

    [Fact]
    public void TheSoftwareRendererShowsColoursThroughTheirProfile()
        => AssertThroughTheProfile(pdf => new SoftwarePageRenderer().RenderPage(pdf, 1, 72).Data);

#pragma warning disable CA1416 // Windows-only renderer, guarded by the attribute
    [WindowsOnlyFact]
    public void TheNativeSurfaceShowsColoursThroughTheirProfile()
        => AssertThroughTheProfile(pdf => new GdiPlusPageRenderer().RenderPage(pdf, 1, 72).Data);
#pragma warning restore CA1416
}
