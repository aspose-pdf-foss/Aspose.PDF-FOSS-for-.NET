namespace Aspose.Pdf.Devices;

/// <summary>
/// The table of a CMYK output profile that goes from the profile connection space to the
/// device's inks (ICC.1 tags B2A0 - perceptual - or B2A1), in its 8-bit (<c>mft1</c>) or
/// 16-bit (<c>mft2</c>) lookup form over a Lab connection space: input curves, a grid over
/// L*, a*, b*, output curves. An sRGB colour reaches it as D50 Lab.
/// </summary>
internal sealed class IccOutputTable
{
    private const int HeaderSize = 128;
    private const int TagEntrySize = 12;
    private const int LutHeaderSize = 48;       // signature, reserved, channel counts, grid points, pad, 3x3 matrix
    private const int LabChannels = 3;
    private const int Inks = 4;
    private const uint CmykSpace = 0x434D594B;  // 'CMYK'
    private const uint LabSpace = 0x4C616220;   // 'Lab '
    private const uint Lut8 = 0x6D667431;       // 'mft1'
    private const uint Lut16 = 0x6D667432;      // 'mft2'
    private const uint PerceptualTag = 0x42324130;          // 'B2A0'
    private const uint ColorimetricTag = 0x42324131;        // 'B2A1'

    private readonly double[][] _inputCurves = new double[LabChannels][];
    private readonly double[][] _outputCurves = new double[Inks][];
    private readonly double[] _grid;            // gridPoints^3 nodes of four inks, L most significant
    private readonly int _gridPoints;
    private readonly bool _wide;                // the 16-bit form states Lab on its own scale

    private IccOutputTable(byte[] p, int at, bool wide)
    {
        _wide = wide;
        _gridPoints = p[at + 10];
        var inputEntries = wide ? U16(p, at + LutHeaderSize) : 256;
        var outputEntries = wide ? U16(p, at + LutHeaderSize + 2) : 256;
        var pos = at + LutHeaderSize + (wide ? 4 : 0);
        var width = wide ? 2 : 1;
        double scale = wide ? ushort.MaxValue : byte.MaxValue;
        double Next() { var v = wide ? U16(p, pos) : p[pos]; pos += width; return v / scale; }

        for (var c = 0; c < LabChannels; c++)
        {
            _inputCurves[c] = new double[inputEntries];
            for (var i = 0; i < inputEntries; i++) _inputCurves[c][i] = Next();
        }
        _grid = new double[_gridPoints * _gridPoints * _gridPoints * Inks];
        for (var i = 0; i < _grid.Length; i++) _grid[i] = Next();
        for (var c = 0; c < Inks; c++)
        {
            _outputCurves[c] = new double[outputEntries];
            for (var i = 0; i < outputEntries; i++) _outputCurves[c][i] = Next();
        }
    }

    /// <summary>The profile's table, or null when the bytes are not a CMYK profile over Lab
    /// with a lookup table of the forms above (or are cut short).</summary>
    public static IccOutputTable? Read(byte[] p)
    {
        if (p.Length < HeaderSize + 4 || U32(p, 16) != CmykSpace || U32(p, 20) != LabSpace) return null;
        var at = TagOffset(p, PerceptualTag);
        if (at < 0) at = TagOffset(p, ColorimetricTag);
        if (at < 0 || at + LutHeaderSize + 4 > p.Length) return null;
        var kind = U32(p, at);
        if (kind is not (Lut8 or Lut16) || p[at + 8] != LabChannels || p[at + 9] != Inks || p[at + 10] < 2) return null;
        var wide = kind == Lut16;
        long points = p[at + 10];
        long inputEntries = wide ? U16(p, at + LutHeaderSize) : 256, outputEntries = wide ? U16(p, at + LutHeaderSize + 2) : 256;
        if (inputEntries < 2 || outputEntries < 2) return null;
        var samples = LabChannels * inputEntries + points * points * points * Inks + Inks * outputEntries;
        var need = at + LutHeaderSize + (wide ? 4 : 0) + samples * (wide ? 2 : 1);
        return need > p.Length ? null : new IccOutputTable(p, at, wide);
    }

    /// <summary>The inks (each 0..1) the profile prints an sRGB colour with (each channel 0..255).</summary>
    public (double c, double m, double y, double k) InksOf(double r, double g, double b)
    {
        var (l, a, bb) = LabOf(r / 255.0, g / 255.0, b / 255.0);
        // Lab on the table's scale: the 16-bit form puts L* 100 at FF00 and a*, b* 0 at 8000;
        // the 8-bit form spreads L* over the whole byte and seats a*, b* 0 at 128.
        double l0, a0, b0;
        if (_wide)
        {
            l0 = l * 652.80 / ushort.MaxValue;
            a0 = (a + 128) * 256 / ushort.MaxValue;
            b0 = (bb + 128) * 256 / ushort.MaxValue;
        }
        else
        {
            l0 = l / 100;
            a0 = (a + 128) / 255;
            b0 = (bb + 128) / 255;
        }
        var x = Curve(_inputCurves[0], l0) * (_gridPoints - 1);
        var y = Curve(_inputCurves[1], a0) * (_gridPoints - 1);
        var z = Curve(_inputCurves[2], b0) * (_gridPoints - 1);
        int x0 = Math.Min((int)x, _gridPoints - 2), y0 = Math.Min((int)y, _gridPoints - 2), z0 = Math.Min((int)z, _gridPoints - 2);
        double fx = x - x0, fy = y - y0, fz = z - z0;
        Span<double> inks = stackalloc double[Inks];
        inks.Clear();
        for (var corner = 0; corner < 8; corner++)
        {
            int dx = corner >> 2, dy = (corner >> 1) & 1, dz = corner & 1;
            var weight = (dx == 1 ? fx : 1 - fx) * (dy == 1 ? fy : 1 - fy) * (dz == 1 ? fz : 1 - fz);
            if (weight <= 0) continue;
            var at = ((((x0 + dx) * _gridPoints) + y0 + dy) * _gridPoints + z0 + dz) * Inks;
            for (var i = 0; i < Inks; i++) inks[i] += _grid[at + i] * weight;
        }
        return (Curve(_outputCurves[0], inks[0]), Curve(_outputCurves[1], inks[1]),
                Curve(_outputCurves[2], inks[2]), Curve(_outputCurves[3], inks[3]));
    }

    private static double Curve(double[] curve, double v)
    {
        v = v < 0 ? 0 : v > 1 ? 1 : v;
        var at = v * (curve.Length - 1);
        var i = Math.Min((int)at, curve.Length - 2);
        return curve[i] + (curve[i + 1] - curve[i]) * (at - i);
    }

    /// <summary>sRGB (0..1) as CIE L*a*b* under the D50 white the connection space is stated in.</summary>
    private static (double l, double a, double b) LabOf(double r, double g, double b)
    {
        r = Linear(r); g = Linear(g); b = Linear(b);
        // sRGB primaries adapted to D50 (Bradford), over the D50 white.
        var x = (0.4360747 * r + 0.3850649 * g + 0.1430804 * b) / 0.9642;
        var y = 0.2225045 * r + 0.7168786 * g + 0.0606169 * b;
        var z = (0.0139322 * r + 0.0971045 * g + 0.7141733 * b) / 0.8249;
        double fx = LabRoot(x), fy = LabRoot(y), fz = LabRoot(z);
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    private static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);

    private static double LabRoot(double t) => t > 216.0 / 24389 ? Math.Pow(t, 1.0 / 3) : (24389.0 / 27 * t + 16) / 116;

    private static int TagOffset(byte[] p, uint tag)
    {
        var count = U32(p, HeaderSize);
        for (long i = 0; i < count; i++)
        {
            var entry = HeaderSize + 4 + i * TagEntrySize;
            if (entry + TagEntrySize > p.Length) return -1;
            if (U32(p, (int)entry) != tag) continue;
            var offset = U32(p, (int)entry + 4);
            return offset < p.Length ? (int)offset : -1;
        }
        return -1;
    }

    private static uint U32(byte[] p, int at) => (uint)(p[at] << 24 | p[at + 1] << 16 | p[at + 2] << 8 | p[at + 3]);

    private static int U16(byte[] p, int at) => p[at] << 8 | p[at + 1];
}
