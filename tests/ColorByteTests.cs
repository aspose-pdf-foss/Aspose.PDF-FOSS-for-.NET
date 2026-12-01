using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>The software renderer stores a colour component as the nearest of the 256 levels.</summary>
public class ColorByteTests
{
    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(-0.5, 0)]
    [InlineData(1.0, 255)]
    [InlineData(1.5, 255)]
    [InlineData(220 / 255.0, 220)]
    [InlineData(0.862745098, 220)]
    [InlineData(0.5, 128)]
    [InlineData(0.001, 0)]
    public void AComponentIsTheNearestLevel(double component, int level) =>
        Assert.Equal(level, ColorByte.Of(component));
}
