using System.Runtime.CompilerServices;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Devices;

/// <summary>
/// A document's own CMYK profile (an ICCBased colour space of four components), sampled into a
/// <see cref="CmykTable"/> per rendering intent so its colours are shown as the profile describes
/// them, as mature viewers show them: under the relative colorimetric intent (the default) through
/// its A2B1 table with black point compensation - its darkest printable black, A2B1 of B2A0 of L* 0,
/// made the display's black; under the perceptual intent through A2B0 as it stands, under the
/// saturation intent through A2B2 (else A2B0), under the absolute one through A2B1 uncompensated;
/// then from D50 to sRGB. Read from the profile's lut8 and lut16
/// tables ('mft1', 'mft2') over a Lab or XYZ connection space; any other profile is left to the
/// generic table. A newspaper page whose photos and fills carry their own profile came out lighter
/// and brighter than the page as printed.
/// </summary>
internal static class IccCmykProfile
{
    private const int HeaderSize = 128;
    private const int TagEntrySize = 12;
    private const int LutHeaderSize = 48;
    private const int Inks = 4;
    private const int PcsChannels = 3;
    private const uint CmykSpace = 0x434D594B;        // 'CMYK'
    private const uint LabSpace = 0x4C616220;         // 'Lab '
    private const uint XyzSpace = 0x58595A20;         // 'XYZ '
    private const uint Lut8 = 0x6D667431;             // 'mft1'
    private const uint Lut16 = 0x6D667432;            // 'mft2'
    private const uint Perceptual = 0x41324230;       // 'A2B0'
    private const uint Colorimetric = 0x41324231;     // 'A2B1'
    private const uint Saturation = 0x41324232;       // 'A2B2'
    private const int Intents = 4;
    private const uint ToDevicePerceptual = 0x42324130; // 'B2A0'

    // D50, the profile connection space's white.
    private const double WhiteX = 0.9642, WhiteY = 1.0, WhiteZ = 0.8249;
    private const double LabMaxL = 100, LabOffset = 128, LabScale = 255;
    // A lut16 connection space states L* 0..100 over 0..0xFF00 (ICC v2 legacy Lab encoding).
    private const double Lut16LabL = 65535.0 / 65280.0;
    private const double Lut16LabAb = 65535.0 / 256.0;
    private const double Epsilon = 216.0 / 24389.0, Kappa = 24389.0 / 27.0;
    private const double MaxLevel = 255;

    private static readonly ConditionalWeakTable<PdfStream, Holder> Tables = new();

    private sealed class Holder
    {
        public byte[]? Bytes;
        public readonly CmykTable?[] Tables = new CmykTable?[Intents];
        public readonly bool[] Built = new bool[Intents];
    }

    // The rendering intents, by their PDF names; an unknown name is the default, relative colorimetric.
    private static int IntentIndex(string? intent) => intent switch
    {
        "Perceptual" => 0,
        "Saturation" => 2,
        "AbsoluteColorimetric" => 3,
        _ => 1,
    };

    /// <summary>The table of the profile stream of an ICCBased colour space under a rendering intent
    /// (the PDF name; null or unknown: RelativeColorimetric); null when the profile is not a CMYK
    /// profile this reads (the generic table then stands).</summary>
    internal static CmykTable? For(PdfStream profile, PdfReader reader, string? intent = null)
    {
        var holder = Tables.GetValue(profile, _ => new Holder());
        var index = IntentIndex(intent);
        lock (holder)
        {
            if (!holder.Built[index])
            {
                holder.Bytes ??= reader.DecodeStream(profile);
                holder.Tables[index] = Build(holder.Bytes, intent);
                holder.Built[index] = true;
            }
            return holder.Tables[index];
        }
    }

    /// <summary>The profile stream of a colour space object that is an ICCBased space of four components, else null.</summary>
    internal static PdfStream? ProfileOf(PdfObject? space, PdfReader reader) =>
        reader.Resolve(space) is PdfArray { Count: > 1 } array
        && reader.Resolve(array[0]) is PdfName { Value: "ICCBased" }
        && reader.ResolveStream(array[1]) is { } profile
        && profile.Dict.GetInt("N") == Inks
            ? profile
            : null;

    /// <summary>The table of a colour space object under the default intent: an ICCBased space of a
    /// CMYK profile, else null.</summary>
    internal static CmykTable? ForSpace(PdfObject? space, PdfReader reader) =>
        ProfileOf(space, reader) is { } profile ? For(profile, reader) : null;

    /// <summary>The sampled table of a profile's bytes under a rendering intent; null when they are not
    /// a profile this reads.</summary>
    internal static CmykTable? Build(byte[] profile, string? intent = null)
    {
        try
        {
            if (profile.Length < HeaderSize + 4 || U32(profile, 16) != CmykSpace) return null;
            var pcs = U32(profile, 20);
            if (pcs != LabSpace && pcs != XyzSpace) return null;
            var index = IntentIndex(intent);
            var toPcs = index switch
            {
                0 => Lut.Read(profile, Perceptual),
                2 => Lut.Read(profile, Saturation) ?? Lut.Read(profile, Perceptual),
                _ => Lut.Read(profile, Colorimetric),
            } ?? Lut.Read(profile, Perceptual);
            if (toPcs is null || toPcs.Inputs != Inks || toPcs.Outputs != PcsChannels) return null;
            var lab = pcs == LabSpace;
            // Only the relative colorimetric intent compensates the black point.
            (double X, double Y, double Z) black = index == 1 ? BlackPoint(profile, toPcs, lab) : (0, 0, 0);

            var table = new byte[CmykTable.Nodes * CmykTable.Channels];
            var inks = new double[Inks];
            var node = 0;
            for (var c = 0; c < CmykTable.Grid; c++)
                for (var m = 0; m < CmykTable.Grid; m++)
                    for (var y = 0; y < CmykTable.Grid; y++)
                        for (var k = 0; k < CmykTable.Grid; k++)
                        {
                            inks[0] = c / (double)(CmykTable.Grid - 1);
                            inks[1] = m / (double)(CmykTable.Grid - 1);
                            inks[2] = y / (double)(CmykTable.Grid - 1);
                            inks[3] = k / (double)(CmykTable.Grid - 1);
                            var (r, g, b) = ToSrgb(Compensated(ToXyz(toPcs.Evaluate(inks), lab, toPcs.Wide), black));
                            table[node++] = r;
                            table[node++] = g;
                            table[node++] = b;
                        }
            return new CmykTable(table);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    // The darkest black the profile prints: the inks its perceptual table gives for L* 0, back
    // through the table the colours are read with; else the colour of all four inks at full.
    private static (double X, double Y, double Z) BlackPoint(byte[] profile, Lut toPcs, bool lab)
    {
        var allInks = new[] { 1.0, 1.0, 1.0, 1.0 };
        var toDevice = lab ? Lut.Read(profile, ToDevicePerceptual) : null;
        if (toDevice is { Inputs: PcsChannels, Outputs: Inks })
        {
            var zeroL = new[] { 0.0, LabOffset / LabScale, LabOffset / LabScale };
            if (toDevice.Wide) zeroL = new[] { 0.0, 0x8000 / 65535.0, 0x8000 / 65535.0 };
            allInks = toDevice.Evaluate(zeroL);
        }
        return ToXyz(toPcs.Evaluate(allInks), lab, toPcs.Wide);
    }

    // Black point compensation: each of X, Y, Z scaled so the profile's black lands on zero and
    // its white stays where it is.
    private static (double X, double Y, double Z) Compensated((double X, double Y, double Z) v, (double X, double Y, double Z) black) =>
        (Scale(v.X, black.X, WhiteX), Scale(v.Y, black.Y, WhiteY), Scale(v.Z, black.Z, WhiteZ));

    private static double Scale(double v, double black, double white) =>
        black >= white ? v : (v - black) * white / (white - black);

    // A connection-space triple (0..1 each) as D50 XYZ.
    private static (double X, double Y, double Z) ToXyz(double[] pcs, bool lab, bool wide)
    {
        if (!lab) return (pcs[0] * 2, pcs[1] * 2, pcs[2] * 2);   // XYZ over 0..1.99997
        var l = wide ? pcs[0] * Lut16LabL * LabMaxL : pcs[0] * LabMaxL;
        var a = wide ? pcs[1] * Lut16LabAb - LabOffset : pcs[1] * LabScale - LabOffset;
        var b = wide ? pcs[2] * Lut16LabAb - LabOffset : pcs[2] * LabScale - LabOffset;
        var fy = (l + 16) / 116;
        var fx = fy + a / 500;
        var fz = fy - b / 200;
        return (WhiteX * Inverse(fx), WhiteY * Inverse(fy), WhiteZ * Inverse(fz));
    }

    private static double Inverse(double t) => t * t * t > Epsilon ? t * t * t : (116 * t - 16) / Kappa;

    // D50 XYZ, adapted to D65 (Bradford), as sRGB bytes.
    private static (byte r, byte g, byte b) ToSrgb((double X, double Y, double Z) d50)
    {
        var x = 0.9555766 * d50.X - 0.0230393 * d50.Y + 0.0631636 * d50.Z;
        var y = -0.0282895 * d50.X + 1.0099416 * d50.Y + 0.0210077 * d50.Z;
        var z = 0.0122982 * d50.X - 0.0204830 * d50.Y + 1.3299098 * d50.Z;
        return (Encode(3.2404542 * x - 1.5371385 * y - 0.4985314 * z),
                Encode(-0.9692660 * x + 1.8760108 * y + 0.0415560 * z),
                Encode(0.0556434 * x - 0.2040259 * y + 1.0572252 * z));
    }

    private static byte Encode(double linear)
    {
        if (linear <= 0) return 0;
        if (linear >= 1) return (byte)MaxLevel;
        var v = linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
        return (byte)(v * MaxLevel + 0.5);
    }

    private static uint U32(byte[] p, int at) => (uint)(p[at] << 24 | p[at + 1] << 16 | p[at + 2] << 8 | p[at + 3]);
    private static int U16(byte[] p, int at) => p[at] << 8 | p[at + 1];

    // The tag's data offset, or -1.
    private static int TagOffset(byte[] p, uint signature)
    {
        var count = (int)U32(p, HeaderSize);
        for (var i = 0; i < count; i++)
        {
            var at = HeaderSize + 4 + i * TagEntrySize;
            if (at + TagEntrySize > p.Length) break;
            if (U32(p, at) == signature) return (int)U32(p, at + 4);
        }
        return -1;
    }

    /// <summary>An ICC lut8 or lut16 table: input curves, a grid over the inputs, output curves,
    /// every value 0..1.</summary>
    private sealed class Lut
    {
        public int Inputs { get; private init; }
        public int Outputs { get; private init; }
        public bool Wide { get; private init; }
        private int _points;
        private double[][] _inputCurves = Array.Empty<double[]>();
        private double[][] _outputCurves = Array.Empty<double[]>();
        private double[] _grid = Array.Empty<double>();

        public static Lut? Read(byte[] p, uint tag)
        {
            var at = TagOffset(p, tag);
            if (at < 0 || at + LutHeaderSize > p.Length) return null;
            var type = U32(p, at);
            if (type != Lut8 && type != Lut16) return null;
            var wide = type == Lut16;
            var lut = new Lut { Inputs = p[at + 8], Outputs = p[at + 9], Wide = wide, _points = p[at + 10] };
            if (lut.Inputs < 1 || lut.Outputs < 1 || lut._points < 2) return null;
            var inputEntries = wide ? U16(p, at + LutHeaderSize) : 256;
            var outputEntries = wide ? U16(p, at + LutHeaderSize + 2) : 256;
            var pos = at + LutHeaderSize + (wide ? 4 : 0);
            double scale = wide ? ushort.MaxValue : byte.MaxValue;
            double Next() { var v = wide ? U16(p, pos) : p[pos]; pos += wide ? 2 : 1; return v / scale; }
            lut._inputCurves = new double[lut.Inputs][];
            for (var c = 0; c < lut.Inputs; c++)
            {
                lut._inputCurves[c] = new double[inputEntries];
                for (var i = 0; i < inputEntries; i++) lut._inputCurves[c][i] = Next();
            }
            var cells = 1;
            for (var i = 0; i < lut.Inputs; i++) cells *= lut._points;
            lut._grid = new double[cells * lut.Outputs];
            for (var i = 0; i < lut._grid.Length; i++) lut._grid[i] = Next();
            lut._outputCurves = new double[lut.Outputs][];
            for (var c = 0; c < lut.Outputs; c++)
            {
                lut._outputCurves[c] = new double[outputEntries];
                for (var i = 0; i < outputEntries; i++) lut._outputCurves[c][i] = Next();
            }
            return lut;
        }

        private static double Curve(double[] curve, double v)
        {
            if (v <= 0) return curve[0];
            if (v >= 1) return curve[^1];
            var x = v * (curve.Length - 1);
            var i = (int)x;
            return curve[i] + (curve[i + 1] - curve[i]) * (x - i);
        }

        /// <summary>The table's outputs for inputs 0..1, blended multilinearly over the grid.</summary>
        public double[] Evaluate(double[] inputs)
        {
            var n = Inputs;
            var cell = new int[n];
            var fraction = new double[n];
            for (var i = 0; i < n; i++)
            {
                var x = Curve(_inputCurves[i], inputs[i]) * (_points - 1);
                var c = Math.Min((int)x, _points - 2);
                cell[i] = c;
                fraction[i] = x - c;
            }
            var sum = new double[Outputs];
            for (var corner = 0; corner < 1 << n; corner++)
            {
                var weight = 1.0;
                var index = 0;
                for (var i = 0; i < n; i++)
                {
                    var upper = (corner >> (n - 1 - i)) & 1;
                    weight *= upper == 1 ? fraction[i] : 1 - fraction[i];
                    index = index * _points + cell[i] + upper;
                }
                if (weight == 0) continue;
                for (var o = 0; o < Outputs; o++) sum[o] += weight * _grid[index * Outputs + o];
            }
            for (var o = 0; o < Outputs; o++) sum[o] = Curve(_outputCurves[o], sum[o]);
            return sum;
        }
    }
}
