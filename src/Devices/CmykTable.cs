using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aspose.Pdf.Devices;

/// <summary>
/// A CMYK to sRGB conversion held as a grid of 9 samples per channel (C, M, Y, K, the C index most
/// significant; an R, G, B byte triple per node) and blended quadrilinearly between the 16 nearest
/// nodes. The generic table (<see cref="CmykToRgbLut"/>) is one; a document's own CMYK profile is
/// sampled into another (<see cref="IccCmykProfile"/>), so every place that converts CMYK can take
/// the table of the colour space it is in.
/// </summary>
/// <remarks>For 8-bit samples (0 = no ink), the form an image's pixels come in, the blend is folded
/// along K once per table - for each of the 256 K samples the grid's C/M/Y cube, blended to that K -
/// and each cube entry holds its R, G and B in one vector, so a pixel takes the seven blends of a
/// trilinear step once for all three channels. It agrees with <see cref="Convert"/> to within a level.</remarks>
internal sealed class CmykTable
{
    internal const int Grid = 9;
    internal const int Channels = 3;
    internal const int Nodes = Grid * Grid * Grid * Grid;
    private const int ByteLevels = 256;
    private const float RoundingHalf = 0.5f;
    private const double MaxLevel = 255;

    // Entry strides of one grid step along Y, M and C inside a K plane.
    private const int PlaneStepY = 1;
    private const int PlaneStepM = Grid * PlaneStepY;
    private const int PlaneStepC = Grid * PlaneStepM;
    private const int PlaneSize = Grid * PlaneStepC;

    // Per byte sample and axis: the offset of the grid cell it falls in, and its weight toward the
    // cell's upper side, as Convert places it.
    private static readonly int[] CellC = BuildCellOffsets(PlaneStepC);
    private static readonly int[] CellM = BuildCellOffsets(PlaneStepM);
    private static readonly int[] CellY = BuildCellOffsets(PlaneStepY);
    private static readonly float[] CellWeight = BuildCellWeights();

    private readonly byte[] _table;
    private readonly object _lock = new();
    private Vector4[]? _kPlanes;

    /// <param name="table">The grid: <see cref="Nodes"/> R, G, B byte triples, node index
    /// ((c * Grid + m) * Grid + y) * Grid + k.</param>
    internal CmykTable(byte[] table)
    {
        if (table.Length < Nodes * Channels) throw new ArgumentException("A CMYK table holds 9^4 RGB triples.", nameof(table));
        _table = table;
    }

    private static int[] BuildCellOffsets(int stride)
    {
        var offsets = new int[ByteLevels];
        for (var v = 0; v < ByteLevels; v++) offsets[v] = CellOf(v).index * stride;
        return offsets;
    }

    private static float[] BuildCellWeights()
    {
        var weights = new float[ByteLevels];
        for (var v = 0; v < ByteLevels; v++) weights[v] = (float)CellOf(v).fraction;
        return weights;
    }

    // The grid cell a byte sample falls in and how far along it, as Convert places it.
    private static (int index, double fraction) CellOf(int v)
    {
        var f = v / (double)(ByteLevels - 1) * (Grid - 1);
        var i = Math.Min((int)f, Grid - 2);
        return (i, f - i);
    }

    /// <summary>CMYK (each channel 0..1, clamped) to sRGB bytes.</summary>
    public (byte r, byte g, byte b) Convert(double c, double m, double y, double k)
    {
        var (r, g, b) = ConvertExact(c, m, y, k);
        return ((byte)Compat.Clamp(r + 0.5, 0, MaxLevel), (byte)Compat.Clamp(g + 0.5, 0, MaxLevel), (byte)Compat.Clamp(b + 0.5, 0, MaxLevel));
    }

    /// <summary>The table's own answer before it is rounded to bytes (each channel 0..255): what
    /// a search for the inks of a given colour steps along.</summary>
    internal (double r, double g, double b) ConvertExact(double c, double m, double y, double k)
    {
        if (c < 0) c = 0; else if (c > 1) c = 1;
        if (m < 0) m = 0; else if (m > 1) m = 1;
        if (y < 0) y = 0; else if (y > 1) y = 1;
        if (k < 0) k = 0; else if (k > 1) k = 1;

        var lut = _table;
        var cf = c * (Grid - 1);
        var mf = m * (Grid - 1);
        var yf = y * (Grid - 1);
        var kf = k * (Grid - 1);
        var c0 = (int)cf; if (c0 >= Grid - 1) c0 = Grid - 2;
        var m0 = (int)mf; if (m0 >= Grid - 1) m0 = Grid - 2;
        var y0 = (int)yf; if (y0 >= Grid - 1) y0 = Grid - 2;
        var k0 = (int)kf; if (k0 >= Grid - 1) k0 = Grid - 2;
        var dc = cf - c0;
        var dm = mf - m0;
        var dy = yf - y0;
        var dk = kf - k0;

        double r = 0, g = 0, b = 0;
        for (var dci = 0; dci <= 1; dci++)
            for (var dmi = 0; dmi <= 1; dmi++)
                for (var dyi = 0; dyi <= 1; dyi++)
                    for (var dki = 0; dki <= 1; dki++)
                    {
                        var idx = (((c0 + dci) * Grid + m0 + dmi) * Grid + y0 + dyi) * Grid + k0 + dki;
                        var p = idx * Channels;
                        var w = (dci == 1 ? dc : 1 - dc)
                              * (dmi == 1 ? dm : 1 - dm)
                              * (dyi == 1 ? dy : 1 - dy)
                              * (dki == 1 ? dk : 1 - dk);
                        r += lut[p] * w;
                        g += lut[p + 1] * w;
                        b += lut[p + 2] * w;
                    }
        return (r, g, b);
    }

    // For every K sample, the grid's C/M/Y cube blended to that K.
    private Vector4[] KPlanes
    {
        get
        {
            if (_kPlanes is not null) return _kPlanes;
            lock (_lock)
            {
                if (_kPlanes is not null) return _kPlanes;
                var lut = _table;
                var planes = new Vector4[ByteLevels * PlaneSize];
                for (var k = 0; k < ByteLevels; k++)
                {
                    var (ki, dk) = CellOf(k);
                    for (var cmy = 0; cmy < PlaneSize; cmy++)
                    {
                        var p = (cmy * Grid + ki) * Channels;
                        double Blended(int ch) => lut[p + ch] * (1 - dk) + lut[p + Channels + ch] * dk;
                        planes[k * PlaneSize + cmy] = new Vector4((float)Blended(0), (float)Blended(1), (float)Blended(2), 0);
                    }
                }
                _kPlanes = planes;
                return planes;
            }
        }
    }

    /// <summary><see cref="Convert"/> for 8-bit samples (0 = no ink).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (byte r, byte g, byte b) ConvertBytes(byte c, byte m, byte y, byte k)
    {
        var planes = _kPlanes ?? KPlanes;
        var p = k * PlaneSize + CellC[c] + CellM[m] + CellY[y];
        float wc = CellWeight[c], wm = CellWeight[m], wy = CellWeight[y];
        var c0 = Vector4.Lerp(Vector4.Lerp(planes[p], planes[p + PlaneStepY], wy),
            Vector4.Lerp(planes[p + PlaneStepM], planes[p + PlaneStepM + PlaneStepY], wy), wm);
        var q = p + PlaneStepC;
        var c1 = Vector4.Lerp(Vector4.Lerp(planes[q], planes[q + PlaneStepY], wy),
            Vector4.Lerp(planes[q + PlaneStepM], planes[q + PlaneStepM + PlaneStepY], wy), wm);
        var rgb = Vector4.Lerp(c0, c1, wc);
        return ((byte)(rgb.X + RoundingHalf), (byte)(rgb.Y + RoundingHalf), (byte)(rgb.Z + RoundingHalf));
    }

    /// <summary>
    /// <see cref="ConvertBytes"/> that skips the blend while the colour repeats the one before it,
    /// as a flat area's pixels do. Not thread-safe: one per decode or blit.
    /// </summary>
    internal sealed class Memo
    {
        private const int CyanShift = 24;
        private const int MagentaShift = 16;
        private const int YellowShift = 8;

        private readonly CmykTable _table;
        private int _lastKey;
        private (byte r, byte g, byte b) _last;

        /// <param name="table">The table to convert through; the generic one when null.</param>
        public Memo(CmykTable? table = null)
        {
            _table = table ?? CmykToRgbLut.Generic;
            _last = _table.ConvertBytes(0, 0, 0, 0);
        }

        public (byte r, byte g, byte b) Convert(byte c, byte m, byte y, byte k)
        {
            var key = (c << CyanShift) | (m << MagentaShift) | (y << YellowShift) | k;
            if (key == _lastKey) return _last;
            _lastKey = key;
            _last = _table.ConvertBytes(c, m, y, k);
            return _last;
        }
    }
}
