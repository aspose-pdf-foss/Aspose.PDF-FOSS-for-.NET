using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Aspose.Pdf.Shading;
using GdiColor = System.Drawing.Color;
using GraphicsState = Aspose.Pdf.Content.GraphicsState;

namespace Aspose.Pdf.Devices;

public sealed partial class GdiPlusPageRenderer
{
    private const double NestTolerance = 1e-6;

    /// <summary>True when one circle of the shading lies inside the other: the blend between
    /// them is then a disc with its focus off-centre, which a path gradient paints. Circles that
    /// stand apart sweep a cone no such brush describes.</summary>
    private static bool CirclesAreNested(RadialShading ra)
    {
        var apart = Math.Sqrt((ra.X1 - ra.X0) * (ra.X1 - ra.X0) + (ra.Y1 - ra.Y0) * (ra.Y1 - ra.Y0));
        return apart + Math.Min(ra.R0, ra.R1) <= Math.Max(ra.R0, ra.R1) + NestTolerance;
    }

    /// <summary>Paint a radial shading whose circles stand apart, pixel by pixel over the clip:
    /// each pixel takes the colour of the circle of the blend that passes through it (the last
    /// such circle, as the blend paints them in order), and stays untouched where none does.
    /// Painted as a gradient round its larger circle, the cone between the circles was missing -
    /// only the end disc showed.</summary>
    private void DrawRadialCone(RadialShading ra, GraphicsState state, GdiColor[] colors)
    {
        var saved = _g.Transform;
        using var world = WorldMatrix(state.Ctm);
        if (!world.IsInvertible) { saved.Dispose(); return; }
        _g.ResetTransform();
        var clip = _g.ClipBounds;
        int x0 = Math.Max(0, (int)Math.Floor(clip.Left)), y0 = Math.Max(0, (int)Math.Floor(clip.Top));
        int x1 = Math.Min(_bitmap.Width, (int)Math.Ceiling(clip.Right)), y1 = Math.Min(_bitmap.Height, (int)Math.Ceiling(clip.Bottom));
        int width = x1 - x0, height = y1 - y0;
        if (width <= 0 || height <= 0) { _g.Transform = saved; saved.Dispose(); return; }

        using var toShading = world.Clone();
        toShading.Invert();
        var m = toShading.Elements;
        var argb = new int[width * height];
        var last = colors.Length - 1;
        for (var py = 0; py < height; py++)
        {
            var dy = y0 + py + 0.5;
            for (var px = 0; px < width; px++)
            {
                var dx = x0 + px + 0.5;
                var t = ra.ParameterAt(m[0] * dx + m[2] * dy + m[4], m[1] * dx + m[3] * dy + m[5]);
                if (!double.IsNaN(t)) argb[py * width + px] = colors[(int)Math.Round(t * last)].ToArgb();
            }
        }

        using var picture = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var bits = picture.LockBits(new System.Drawing.Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(argb, 0, bits.Scan0, argb.Length); }
        finally { picture.UnlockBits(bits); }

        var interpolation = _g.InterpolationMode;
        var offset = _g.PixelOffsetMode;
        try
        {
            _g.InterpolationMode = InterpolationMode.NearestNeighbor;
            _g.PixelOffsetMode = PixelOffsetMode.Half;
            _g.DrawImage(picture, new System.Drawing.Rectangle(x0, y0, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
        }
        finally
        {
            _g.InterpolationMode = interpolation;
            _g.PixelOffsetMode = offset;
            _g.Transform = saved;
            saved.Dispose();
        }
    }

    /// <summary>A shading pattern's /Background: the colour its fill takes wherever the shading
    /// itself paints nothing (PDF 32000 8.7.4.3) - laid over the fill's clip before the shading.
    /// It was not painted, and what the shading left open showed the page.</summary>
    private void PaintPatternBackground(ShadingBase shading, double fillAlpha)
    {
        if (shading.Background is not { Length: > 0 } background) return;
        var (r, g, b) = SoftwarePageRenderer.ComponentsToRgb(background, shading.ColorSpaceName, shading.TintTransform, shading.AltSpaceName);
        var saved = _g.Transform;
        try
        {
            _g.ResetTransform();
            using var brush = new SolidBrush(GdiColor.FromArgb((byte)Clamp255(fillAlpha), r, g, b));
            _g.FillRectangle(brush, _g.ClipBounds);
        }
        finally
        {
            _g.Transform = saved;
            saved.Dispose();
        }
    }
}
