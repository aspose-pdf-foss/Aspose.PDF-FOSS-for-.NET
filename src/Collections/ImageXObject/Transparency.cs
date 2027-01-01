using Aspose.Pdf.Core;

namespace Aspose.Pdf;

public partial class ImageXObject
{
    private const int MatteGray = 1;
    private const int MatteRgb = 3;

    /// <summary>The picture as it lies on white paper, for a format that carries no transparency
    /// (JPEG, BMP), when its colour samples are pre-blended against a matte (a soft mask that states
    /// one, PDF 32000 11.6.5.3): such samples are not the picture's colours - under the mask they
    /// hold the matte, black as a rule, and dark text saved from them stood on black. Null for any
    /// other picture: samples that are the picture's own colours are written as they are, its
    /// transparency left to a format that carries it.</summary>
    private IO.PixelGetter? MaskedOnWhite()
    {
        int w = Width, h = Height;
        if (SoftMaskMatte() is not { } matte) return null;
        if (MaskAlpha(w, h) is not { } alpha || alpha.Length < w * h || Array.TrueForAll(alpha, a => a == MaxByte))
            return null;
        if (GetPixelSource() is not { } getter) return null;
        return (x, y) =>
        {
            var (r, g, b) = getter(x, y);
            int a = alpha[y * w + x];
            if (a == MaxByte) return (r, g, b);
            return (OnWhite(r, a, matte[0]), OnWhite(g, a, matte[1]), OnWhite(b, a, matte[2]));
        };
    }

    // A sample pre-blended against the matte m (c' = m + a(c - m)): over white it is
    // a*c + (1 - a)*white = c' + (1 - a)(white - m).
    private static byte OnWhite(byte sample, int a, double m)
    {
        var v = sample + (MaxByte - a) * (MaxByte - m) / MaxByte;
        return (byte)(v switch { < 0 => 0, > MaxByte => MaxByte, _ => v + 0.5 });
    }

    /// <summary>The matte the soft mask says the colour samples are pre-blended against
    /// (PDF 32000 11.6.5.3), as three 0..255 levels; null when the mask names none.</summary>
    internal double[]? SoftMaskMatte()
    {
        if (_reader.ResolveStream(_stream.Dict.Get("SMask"))?.Dict.Get("Matte") is not PdfArray matte)
            return null;
        if (matte.Count != MatteGray && matte.Count != MatteRgb) return null;
        var levels = new double[MatteRgb];
        for (var i = 0; i < MatteRgb; i++)
        {
            levels[i] = _reader.Resolve(matte[matte.Count == MatteGray ? 0 : i]) switch
            {
                PdfInteger n => n.Value * (double)MaxByte,
                PdfReal r => r.Value * MaxByte,
                _ => 0,
            };
        }
        return levels;
    }

    /// <summary>Colour samples with their alpha plane, for a format that carries transparency:
    /// samples pre-blended against a matte are given back their own colour first
    /// (c = m + (c' - m) / a), so a translucent edge keeps the colour of its shape.</summary>
    private (byte[] pixels, int colorType) WithAlpha(byte[] color, byte[] alpha, int w, int h, int colorComponents)
    {
        if (SoftMaskMatte() is { } matte)
        {
            var pixels = Math.Min(Math.Min(color.Length / colorComponents, alpha.Length), w * h);
            for (var p = 0; p < pixels; p++)
            {
                int a = alpha[p];
                if (a == 0 || a == MaxByte) continue;
                var i = p * colorComponents;
                for (var c = 0; c < colorComponents && c < MatteRgb; c++)
                {
                    var v = matte[c] + (color[i + c] - matte[c]) * MaxByte / a;
                    color[i + c] = (byte)(v switch { < 0 => 0, > MaxByte => MaxByte, _ => v + 0.5 });
                }
            }
        }
        return InterleaveAlpha(color, alpha, w, h, colorComponents);
    }
}
