using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>
/// A document's own CMYK profile read into a CMYK table: its lut16 table to Lab, black point
/// compensated, D50 to sRGB. The profile here is made by hand - four inks to Lab over a grid of two
/// points a channel, lightness falling with each ink, neutral throughout - so the expected colours
/// follow from the Lab arithmetic alone.
/// </summary>
public class IccCmykProfileTests
{
    // L* = 100 * (1 - c)(1 - m)(1 - y)(1 - k) at the 16 grid nodes; a* = b* = 0; identity curves.
    private static byte[] Profile(string space = "CMYK", string pcs = "Lab ")
    {
        var lut = new List<byte>();
        void U16(int v) { lut.Add((byte)(v >> 8)); lut.Add((byte)v); }
        void U32(uint v) { lut.Add((byte)(v >> 24)); lut.Add((byte)(v >> 16)); lut.Add((byte)(v >> 8)); lut.Add((byte)v); }
        lut.AddRange("mft2"u8.ToArray()); U32(0);
        lut.Add(4); lut.Add(3); lut.Add(2); lut.Add(0);
        for (var i = 0; i < 9; i++) U32(i % 4 == 0 ? 0x10000u : 0);      // identity matrix (s15Fixed16)
        U16(2); U16(2);                                                     // curve entries
        for (var c = 0; c < 4; c++) { U16(0); U16(0xFFFF); }               // input curves
        for (var node = 0; node < 16; node++)
        {
            var inked = 0;
            for (var bit = 0; bit < 4; bit++) inked += (node >> bit) & 1;
            var l = inked == 0 ? 0xFF00 : 0;                                // white only where no ink lies
            U16(l); U16(0x8000); U16(0x8000);
        }
        for (var c = 0; c < 3; c++) { U16(0); U16(0xFFFF); }               // output curves
        var data = lut.ToArray();

        const int tags = 1;
        var header = new byte[128 + 4 + tags * 12];
        void Put32(int at, uint v) { header[at] = (byte)(v >> 24); header[at + 1] = (byte)(v >> 16); header[at + 2] = (byte)(v >> 8); header[at + 3] = (byte)v; }
        System.Text.Encoding.ASCII.GetBytes(space).CopyTo(header, 16);
        System.Text.Encoding.ASCII.GetBytes(pcs).CopyTo(header, 20);
        Put32(128, tags);
        Put32(132, 0x41324231);                                             // 'A2B1'
        Put32(136, (uint)header.Length);
        Put32(140, (uint)data.Length);
        var profile = header.Concat(data).ToArray();
        Put32(0, (uint)profile.Length);
        return profile;
    }

    [Fact]
    public void PaperIsWhiteAndInkFollowsTheProfile()
    {
        var table = IccCmykProfile.Build(Profile());

        Assert.NotNull(table);
        Assert.Equal(((byte)255, (byte)255, (byte)255), table!.Convert(0, 0, 0, 0));
        Assert.Equal(((byte)0, (byte)0, (byte)0), table.Convert(0, 0, 0, 1));
        // Half black lies half way along the grid edge: L* 50, a neutral grey (sRGB 119).
        var (r, g, b) = table.Convert(0, 0, 0, 0.5);
        Assert.InRange(r, 116, 122);
        Assert.Equal(r, g);
        Assert.Equal(r, b);
    }

    [Fact]
    public void ByteSamplesAgreeWithTheDoubles()
    {
        var table = IccCmykProfile.Build(Profile())!;
        var (r, g, b) = table.Convert(0, 0, 0, 128 / 255.0);
        var (br, bg, bb) = table.ConvertBytes(0, 0, 0, 128);
        Assert.InRange(br - r, -1, 1);
        Assert.InRange(bg - g, -1, 1);
        Assert.InRange(bb - b, -1, 1);
    }

    [Theory]
    [InlineData("RGB ", "Lab ")]
    [InlineData("CMYK", "GRAY")]
    public void AProfileThatIsNotCmykToLabOrXyzIsLeftToTheGenericTable(string space, string pcs)
        => Assert.Null(IccCmykProfile.Build(Profile(space, pcs)));

    [Fact]
    public void ACutShortProfileIsLeftToTheGenericTable()
    {
        var profile = Profile();
        Assert.Null(IccCmykProfile.Build(profile.Take(profile.Length - 40).ToArray()));
    }
}
