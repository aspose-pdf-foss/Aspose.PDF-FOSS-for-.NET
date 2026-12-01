using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>The inks that print an RGB colour, by the library's own CMYK table.</summary>
public class ProcessInksTests
{
    [Theory]
    [InlineData(255, 255, 255)]
    [InlineData(0, 0, 0)]
    [InlineData(128, 128, 128)]
    [InlineData(200, 30, 40)]
    [InlineData(30, 60, 140)]
    [InlineData(240, 200, 20)]
    [InlineData(20, 120, 70)]
    [InlineData(90, 60, 30)]
    [InlineData(250, 180, 190)]
    [InlineData(17, 23, 29)]
    public void AColourTheInksCanShowReadsBackAsItself(byte r, byte g, byte b) =>
        Assert.InRange(ProcessInks.RoundTripError(r, g, b), 0, 3);

    [Fact]
    public void EveryGreyAndMutedWarmColourOfASweepReadsBackAsItself()
    {
        // Greys and muted warm colours all lie inside what four inks print; a light blue,
        // green or violet does not, and lands on the nearest the inks show instead.
        double worst = 0;
        var far = new List<string>();
        for (var r = 20; r <= 240; r += 20)
            for (var g = 20; g <= 240; g += 20)
                for (var b = 20; b <= 240; b += 20)
                {
                    if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 40 || r < g || g < b) continue;
                    var error = ProcessInks.RoundTripError((byte)r, (byte)g, (byte)b);
                    if (error > 4) far.Add($"({r},{g},{b}) by {error:0.0}");
                    worst = Math.Max(worst, error);
                }
        Assert.True(worst <= 4, string.Join("; ", far));
    }

    [Theory]
    [InlineData(140, 220, 140, 16)]
    [InlineData(220, 140, 220, 26)]
    [InlineData(140, 140, 220, 19)]
    public void AColourTheInksCannotShowLandsNearIt(byte r, byte g, byte b, double within) =>
        Assert.InRange(ProcessInks.RoundTripError(r, g, b), 0, within);

    [Fact]
    public void BlackSetByContentIsTheBlackInkAlone() =>
        Assert.Equal((0, 0, 0, 1), ProcessInks.BuiltIn.Convert(0, 0, 0));

    [Theory]
    [InlineData(0.2)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    public void AGreySetByContentIsTheBlackInkAlone(double grey)
    {
        var (c, m, y, k) = ProcessInks.BuiltIn.Convert(grey, grey, grey);
        Assert.Equal((0, 0, 0), (c, m, y));
        Assert.InRange(k, 0.02, 0.98);
    }

    [Fact]
    public void WhiteTakesNoInk()
    {
        var inks = new byte[4];
        ProcessInks.BuiltIn.Convert(255, 255, 255, inks, 0);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, inks);
    }

    [Fact]
    public void ARedIsMagentaAndYellow()
    {
        var (c, m, y, k) = ProcessInks.BuiltIn.Convert(0.93, 0.11, 0.14);
        Assert.InRange(c, 0, 0.1);
        Assert.InRange(m, 0.85, 1);
        Assert.InRange(y, 0.85, 1);
        Assert.InRange(k, 0, 0.1);
    }
}
