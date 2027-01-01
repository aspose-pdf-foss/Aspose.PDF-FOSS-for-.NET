using System.Reflection;

namespace Aspose.Pdf.Devices;

/// <summary>
/// CMYK→sRGB conversion via a baked-in 9⁴ ICC-based lookup table.
///
/// Background: PDF 32000 §6.2.4.2's algebraic CMYK→RGB formula
/// <c>R = (1−C)(1−K)</c> is *spec-correct* but produces results that
/// differ markedly from what GDI+ or Acrobat emit when rasterising
/// CMYK fills. Those products run CMYK through an ICC profile
/// (typically a SWOP-style transform) — non-linear, per-channel,
/// with explicit dot-gain compensation. The result is usually
/// 20-30% brighter per channel than the naïve subtractive formula.
///
/// Implementation: at build time we sample 9 levels per CMYK channel
/// (6561 samples) through macOS's <c>Generic CMYK Profile.icc</c>
/// chained to <c>sRGB Profile.icc</c> (via ImageMagick) and store the
/// resulting RGB triples (~19 KB) as an <c>EmbeddedResource</c>. At
/// runtime we quadrilinear-interpolate between the 16 nearest grid
/// corners.
///
/// For <c>/IC [0.2 0.3 0.7 0.6]</c> this gives sRGB (91, 81, 50)
/// versus GDI+'s (102, 102, 51) — every channel within 30 levels,
/// where the naïve formula's (82, 71, 31) was off by 31 on G.
/// </summary>
internal static class CmykToRgbLut
{
    private static CmykTable? _generic;
    private static readonly object _lock = new();

    /// <summary>The generic table: the baked grid below, loaded once.</summary>
    internal static CmykTable Generic
    {
        get
        {
            if (_generic is not null) return _generic;
            lock (_lock)
            {
                if (_generic is not null) return _generic;
                var asm = typeof(CmykToRgbLut).Assembly;
                // Default resource name: <RootNamespace>.<relative-path-with-dots>
                using var stream = asm.GetManifestResourceStream("Aspose.Pdf.Devices.CmykToRgbLut.bin")
                    ?? throw new InvalidOperationException(
                        "Embedded CMYK LUT resource not found. Check csproj <EmbeddedResource> entry.");
                var data = new byte[stream.Length];
                stream.ReadExactly(data);
                _generic = new CmykTable(data);
                return _generic;
            }
        }
    }

    /// <summary>
    /// Convert CMYK (each channel in 0..1) to sRGB bytes via quadrilinear
    /// interpolation. Inputs are clamped to [0,1] so callers don't have
    /// to defensively guard.
    /// </summary>
    public static (byte r, byte g, byte b) Convert(double c, double m, double y, double k) => Generic.Convert(c, m, y, k);

    /// <summary>The table's own answer before it is rounded to bytes (each channel 0..255): what
    /// a search for the inks of a given colour steps along.</summary>
    internal static (double r, double g, double b) ConvertExact(double c, double m, double y, double k) => Generic.ConvertExact(c, m, y, k);

    /// <summary><see cref="Convert"/> for 8-bit samples (0 = no ink).</summary>
    public static (byte r, byte g, byte b) ConvertBytes(byte c, byte m, byte y, byte k) => Generic.ConvertBytes(c, m, y, k);

    /// <summary>
    /// <see cref="ConvertBytes"/> that skips the blend while the colour repeats the one before it,
    /// as a flat area's pixels do. Not thread-safe: one per decode or blit.
    /// </summary>
    internal sealed class Memo
    {
        private readonly CmykTable.Memo _memo = new(Generic);

        public (byte r, byte g, byte b) Convert(byte c, byte m, byte y, byte k) => _memo.Convert(c, m, y, k);
    }
}
