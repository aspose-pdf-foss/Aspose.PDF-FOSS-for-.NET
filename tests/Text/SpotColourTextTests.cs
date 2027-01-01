using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>
/// The colour of text set in a spot colour space. The tints `scn` carries in a Separation or
/// DeviceN space say nothing by their count - one tint is no grey level - they go through the
/// space's tint transform to its alternate space; read by their count, such text reported white.
/// </summary>
public class SpotColourTextTests
{
    private const int Digits = 3;

    private static byte[] Pdf()
    {
        var content = Encoding.ASCII.GetBytes(
            "BT /F1 24 Tf 72 700 Td\n" +
            "/CS0 cs 1 scn (Spot) Tj 0 -40 Td\n" +
            "/CS0 cs 0.5 scn (Half) Tj 0 -40 Td\n" +
            "/CS1 cs 0.2 0.9 scn (Pair) Tj 0 -40 Td\n" +
            "q 0.5 g (Gray) Tj 0 -40 Td Q\n" +
            "(Again) Tj 0 -40 Td\n" +
            "0 0 1 rg 1 scn (Device) Tj ET\n");
        var pair = Encoding.ASCII.GetBytes("{ 0 0 }");
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> /ColorSpace << /CS0 [/Separation /Brand#20Red /DeviceCMYK 6 0 R] /CS1 [/DeviceN [/Cyan /Magenta] /DeviceCMYK 7 0 R] >> >> >>"),
            Stream("<< /Length " + content.Length + " >>", content),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Encoding.ASCII.GetBytes("<< /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [0 1 0.8 0.04] /N 1 >>"),
            Stream("<< /FunctionType 4 /Domain [0 1 0 1] /Range [0 1 0 1 0 1 0 1] /Length " + pair.Length + " >>", pair),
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

    private static byte[] Stream(string dict, byte[] data)
    {
        using var ms = new MemoryStream();
        var head = Encoding.ASCII.GetBytes(dict + "\nstream\n");
        var tail = Encoding.ASCII.GetBytes("\nendstream");
        ms.Write(head, 0, head.Length);
        ms.Write(data, 0, data.Length);
        ms.Write(tail, 0, tail.Length);
        return ms.ToArray();
    }

    private static Dictionary<string, Color> Colours()
    {
        using var doc = new Document(new MemoryStream(Pdf()));
        var absorber = new TextFragmentAbsorber();
        doc.Pages.Accept(absorber);
        var colours = new Dictionary<string, Color>();
        foreach (TextFragment fragment in absorber.TextFragments)
            colours[fragment.Text] = fragment.TextState.ForegroundColor!;
        return colours;
    }

    private static void AssertInks(Color colour, params double[] inks)
    {
        Assert.Equal(ColorSpace.DeviceCMYK, colour.ColorSpace);
        Assert.Equal(inks.Length, colour.Data!.Length);
        for (var i = 0; i < inks.Length; i++)
            Assert.Equal(inks[i], colour.Data![i], Digits);
    }

    [Fact]
    public void ATintOfASeparationIsTheColourItsTransformGives()
    {
        var colours = Colours();
        AssertInks(colours["Spot"], 0, 1, 0.8, 0.04);
        AssertInks(colours["Half"], 0, 0.5, 0.4, 0.02);
    }

    [Fact]
    public void TheTintsOfADeviceNSpaceGoThroughItsTransform()
        => AssertInks(Colours()["Pair"], 0.2, 0.9, 0, 0);

    [Fact]
    public void TheSpotSpaceIsSavedAndRestoredWithTheGraphicsState()
    {
        var colours = Colours();
        Assert.Equal(ColorSpace.DeviceRGB, colours["Gray"].ColorSpace);
        Assert.Equal(0.5, colours["Gray"].Data![0], 2);
        AssertInks(colours["Again"], 0.2, 0.9, 0, 0);
    }

    [Fact]
    public void ADeviceColourOperatorLeavesTheSpotSpace()
    {
        // `rg` selects DeviceRGB: the single operand after it is read by its count, a grey.
        var device = Colours()["Device"];
        Assert.Equal(ColorSpace.DeviceRGB, device.ColorSpace);
        Assert.Equal(1.0, device.Data![0], 2);
    }
}
