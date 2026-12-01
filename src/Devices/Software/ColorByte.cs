namespace Aspose.Pdf.Devices;

/// <summary>A colour or alpha component of 0..1 as the byte a raster stores: the nearest of the 256 levels,
/// as the GDI+ path stores it. Truncating put a component one level low wherever its
/// value came out a hair under its level (0.862745098 - Gainsboro's 220 - became 219), so a fill drew darker
/// than on the other path and a light grey crossed the line where a page comparison counts ink.</summary>
internal static class ColorByte
{
    private const double Levels = 255;

    public static byte Of(double v)
    {
        if (v <= 0) return 0;
        if (v >= 1) return byte.MaxValue;
        return (byte)(v * Levels + 0.5);
    }
}
