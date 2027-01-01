using System.Text;
using Aspose.Pdf.Text;

namespace Aspose.Pdf.Devices;

public sealed partial class SvgDevice
{
    /// <summary>The first text rendering mode that adds the glyphs to the clipping path (4 to 7, PDF 32000-1 §9.3.6).</summary>
    private const int FirstClippingTextMode = 4;

    private static bool TextModeClips(int mode) => mode >= FirstClippingTextMode;

    /// <summary>Add the outline of one glyph shown in a clipping mode to the text object's clip, in device space through
    /// the glyph's place on the page. A glyph the face cannot outline adds nothing.</summary>
    private static void AddToTextClip(SvgRenderState sv, int code, string decoded, double[] textToDevice)
    {
        if (sv.gs.Face?.Outline(code, decoded) is not { } glyph || glyph.Outline.Contours.Length == 0) return;
        var scale = 1.0 / (glyph.UnitsPerEm > 0 ? glyph.UnitsPerEm : 1000);
        var m = MulAffine(new[] { scale, 0, 0, scale, 0, 0 }, textToDevice);
        foreach (var contour in glyph.Outline.Contours)
            AppendContour(sv.textClip, contour, m);
    }

    /// <summary>The end of a text object: the glyphs it showed in a clipping mode, together, clip what follows - where
    /// they clipped nothing, and a fill meant to show through the letters painted the whole box.</summary>
    private void EndTextObject(SvgRenderState sv)
    {
        if (sv.textClip.Length == 0) return;
        sv.gs.ClipId = AddClipPath(sv.textClip.ToString().Trim(), false, sv.gs.ClipId);
        sv.textClip.Clear();
    }

    /// <summary>One closed contour of quadratic outline points as path data through <paramref name="m"/>: an off-curve
    /// point is a quadratic control point, written as the cubic segment it is, and two in a row imply the on-curve
    /// point midway between them.</summary>
    private static void AppendContour(StringBuilder d, ContourPoint[] contour, double[] m)
    {
        var n = contour.Length;
        if (n == 0) return;
        // Start on an on-curve point: the first one, or the midpoint of the first two when none is on the curve.
        var from = Array.FindIndex(contour, p => p.OnCurve);
        var onStart = from >= 0;
        if (!onStart) from = 0;
        var start = onStart
            ? (X: contour[from].X, Y: contour[from].Y)
            : (X: (contour[0].X + contour[1 % n].X) / 2, Y: (contour[0].Y + contour[1 % n].Y) / 2);
        var (px, py) = Apply(m, start.X, start.Y);
        d.Append($"M{F(px)} {F(py)} ");
        var current = start;
        (double X, double Y)? control = null;
        // From an on-curve start the walk ends before it; from a midpoint it takes every point, the first last.
        var steps = onStart ? n - 1 : n;
        for (var k = 1; k <= steps; k++)
        {
            var p = contour[(from + k) % n];
            if (p.OnCurve)
            {
                if (control is { } c) Quad(d, m, current, c, (p.X, p.Y));
                else { var (lx, ly) = Apply(m, p.X, p.Y); d.Append($"L{F(lx)} {F(ly)} "); }
                (current, control) = ((p.X, p.Y), null);
            }
            else if (control is { } c)
            {
                var mid = ((c.X + p.X) / 2, (c.Y + p.Y) / 2);
                Quad(d, m, current, c, mid);
                (current, control) = (mid, (p.X, p.Y));
            }
            else control = (p.X, p.Y);
        }
        if (control is { } last) Quad(d, m, current, last, start);
        d.Append("Z ");
    }

    /// <summary>A quadratic segment from <paramref name="from"/> through its control point to <paramref name="to"/>, as
    /// the cubic it is.</summary>
    private static void Quad(StringBuilder d, double[] m, (double X, double Y) from, (double X, double Y) control,
        (double X, double Y) to)
    {
        const double TwoThirds = 2.0 / 3.0;
        var (ax, ay) = Apply(m, from.X + TwoThirds * (control.X - from.X), from.Y + TwoThirds * (control.Y - from.Y));
        var (bx, by) = Apply(m, to.X + TwoThirds * (control.X - to.X), to.Y + TwoThirds * (control.Y - to.Y));
        var (ex, ey) = Apply(m, to.X, to.Y);
        d.Append($"C{F(ax)} {F(ay)} {F(bx)} {F(by)} {F(ex)} {F(ey)} ");
    }
}
