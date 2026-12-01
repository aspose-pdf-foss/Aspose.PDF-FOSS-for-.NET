using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

// A BOX'S SHAPE (the column and positioned claims'): the rounded corners `border-radius` gives its
// border box - its background fills the rounded box and a border of one width all round strokes it
// (a card's soft frame, a pill's badge, a circle a 100px box with a 50px radius makes) - and the
// rectangle `clip: rect(top, right, bottom, left)` cuts an absolutely positioned box to, in the box's
// own space (inside its transform: a pie slice is a disc's half turned about its centre). A rounded
// box that spans sheets paints square; a corner is a circle's quarter (an elliptical radius's
// first length), the radii scaled down together when two of them overrun a side.
internal static partial class HtmlToPdfConverter
{
    /// <summary>The four corner radii (top left, top right, bottom right, bottom left): a length in pt,
    /// or a percentage of the box's shorter side.</summary>
    private sealed class FbRadii
    {
        public readonly double[] Value = new double[4];
        public readonly bool[] Percent = new bool[4];
    }

    private static readonly string[] FbCornerProps =
        { "border-top-left-radius", "border-top-right-radius", "border-bottom-right-radius", "border-bottom-left-radius" };

    private static readonly Regex FbClipRectRx = new(@"^rect\(\s*([^,\s)]+)\s*,?\s*([^,\s)]+)\s*,?\s*([^,\s)]+)\s*,?\s*([^,\s)]+)\s*\)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>Read the box's corner radii and, for an absolutely positioned box, its clip rectangle.</summary>
    private static void FbReadShapes(FbState fb, HtmlNode el, FbBoxProps p, double emPx)
    {
        p.Radii = FbReadRadii(fb, el, emPx);
        var clip = (FbDecl(fb, el, "clip") ?? "").Trim();
        if (clip.Length == 0 || (FbDecl(fb, el, "position") ?? "").Trim().ToLowerInvariant() is not ("absolute" or "fixed")) return;
        var m = SafeRegex.Match(FbClipRectRx, clip);
        if (!m.Success) return;
        // (auto keeps the border box's own edge: NaN until the box's size is known)
        double Side(int g) => m.Groups[g].Value.Equals("auto", StringComparison.OrdinalIgnoreCase) ? double.NaN : FbLengthPx(m.Groups[g].Value, emPx) * FbPxPt;
        p.ClipRect = new FbEdges { T = Side(1), R = Side(2), B = Side(3), L = Side(4) };
    }

    /// <summary>The `border-radius` shorthand (one to four lengths, the part before a slash) and its
    /// corner longhands; null when no corner is rounded.</summary>
    private static FbRadii? FbReadRadii(FbState fb, HtmlNode el, double emPx)
    {
        var r = new FbRadii();
        var any = false;
        var shorthand = (FbDecl(fb, el, "border-radius") ?? "").Split('/')[0].Trim();
        if (shorthand.Length > 0)
        {
            var parts = shorthand.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < 4 && parts.Length > 0; i++)
            {
                // (CSS fills the missing corners from the opposite one: 1 -> all, 2 -> tl/br + tr/bl, 3 -> bl = tr)
                var part = parts.Length switch { 1 => parts[0], 2 => parts[i % 2], 3 => parts[i == 3 ? 1 : i], _ => parts[Math.Min(i, parts.Length - 1)] };
                any |= FbSetCorner(r, i, part, emPx);
            }
        }
        for (var i = 0; i < 4; i++)
            if (FbDecl(fb, el, FbCornerProps[i]) is { } corner && corner.Trim().Length > 0)
                any |= FbSetCorner(r, i, corner.Trim().Split(' ')[0], emPx);
        return any ? r : null;
    }

    private static bool FbSetCorner(FbRadii r, int i, string value, double emPx)
    {
        var v = value.Trim();
        if (v.EndsWith('%') && FbNumber(v[..^1], out var pct)) { r.Value[i] = Math.Max(0, pct) / 100; r.Percent[i] = true; }
        else { r.Value[i] = Math.Max(0, FbLengthPx(v, emPx) * FbPxPt); r.Percent[i] = false; }
        return r.Value[i] > 0;
    }

    /// <summary>The corner radii of a w x h box in pt, scaled down together so that no side is
    /// overrun (top left, top right, bottom right, bottom left).</summary>
    private static double[] FbCornerRadii(FbRadii radii, double w, double h)
    {
        var shorter = Math.Min(w, h);
        var r = new double[4];
        for (var i = 0; i < 4; i++) r[i] = radii.Percent[i] ? radii.Value[i] * shorter : radii.Value[i];
        var f = 1.0;
        void Fit(double side, double a, double b) { if (a + b > side && a + b > 0) f = Math.Min(f, side / (a + b)); }
        Fit(w, r[0], r[1]); Fit(w, r[3], r[2]); Fit(h, r[0], r[3]); Fit(h, r[1], r[2]);
        for (var i = 0; i < 4; i++) r[i] *= f;
        return r;
    }

    /// <summary>A rounded rectangle path in PDF space (x, y = its bottom left), closed.</summary>
    private static void FbRoundedPath(FbState fb, StringBuilder sb, double x, double y, double w, double h, double[] r)
    {
        var k = 1 - FbBezierArc;
        double top = y + h, right = x + w;
        sb.Append(Compat.Format(fb.invc, $"{x + r[0]:0.###} {top:0.###} m {right - r[1]:0.###} {top:0.###} l "));
        sb.Append(Compat.Format(fb.invc, $"{right - k * r[1]:0.###} {top:0.###} {right:0.###} {top - k * r[1]:0.###} {right:0.###} {top - r[1]:0.###} c "));
        sb.Append(Compat.Format(fb.invc, $"{right:0.###} {y + r[2]:0.###} l "));
        sb.Append(Compat.Format(fb.invc, $"{right:0.###} {y + k * r[2]:0.###} {right - k * r[2]:0.###} {y:0.###} {right - r[2]:0.###} {y:0.###} c "));
        sb.Append(Compat.Format(fb.invc, $"{x + r[3]:0.###} {y:0.###} l "));
        sb.Append(Compat.Format(fb.invc, $"{x + k * r[3]:0.###} {y:0.###} {x:0.###} {y + k * r[3]:0.###} {x:0.###} {y + r[3]:0.###} c "));
        sb.Append(Compat.Format(fb.invc, $"{x:0.###} {top - r[0]:0.###} l "));
        sb.Append(Compat.Format(fb.invc, $"{x:0.###} {top - k * r[0]:0.###} {x + k * r[0]:0.###} {top:0.###} {x + r[0]:0.###} {top:0.###} c h "));
    }

    /// <summary>Paint a rounded box's background and its border of one width all round; false (the
    /// caller paints square) when no corner is rounded, the box spans sheets or its sides differ.</summary>
    private static bool FbPaintRoundedChrome(FbState fb, FbBox box)
    {
        var p = box.P;
        if (p.Radii is not { } radii || box.W <= 0 || box.H <= 0 || p.BgImage is not null) return false;
        var b = p.Border;
        var framed = p.HasVisibleBorder;
        if (framed && (Math.Abs(b.T - b.R) > FbEpsilon || Math.Abs(b.R - b.B) > FbEpsilon || Math.Abs(b.B - b.L) > FbEpsilon)) return false;
        // (a frame of transparent sides is no ink; sides of their own colours are drawn square)
        if (framed && p.BorderSideRgb is { } sides)
        {
            if (Array.Exists(sides, s => s != "")) return false;
            framed = false;
        }
        var (page, py) = FbPageOf(fb, box.Y);
        if (fb.paintPage is null && FbPageOf(fb, box.Y + box.H - FbEpsilon).page != page) return false;
        var r = FbCornerRadii(radii, box.W, box.H);
        var y = fb.pageH - py - box.H;
        var sb = FbOps(fb, page);
        if (p.BgRgb is { } bg)
        {
            sb.Append(Compat.Format(fb.invc, $"q {bg} rg "));
            FbRoundedPath(fb, sb, box.X, y, box.W, box.H, r);
            sb.Append("f Q\n");
        }
        if (framed && box.Img is not { UaChrome: true })
        {
            var half = b.T / 2;
            var inner = Array.ConvertAll(r, v => Math.Max(0, v - half));
            sb.Append(Compat.Format(fb.invc, $"q {p.BorderRgb} RG {b.T:0.###} w "));
            FbRoundedPath(fb, sb, box.X + half, y + half, box.W - b.T, box.H - b.T, inner);
            sb.Append("S Q\n");
        }
        return true;
    }

    /// <summary>Paint the border of a box whose sides differ in colour (or are transparent) as CSS
    /// draws it: each side a trapezoid from the border box's edge to the padding box's, mitred at the
    /// corners - a zero-width box of transparent left and right sides under a coloured top is a
    /// triangle pointing down (a chart's group marker). False (the caller strokes the sides) for one
    /// colour all round, outside the column claims, or a box spanning sheets.</summary>
    private static bool FbPaintBorderSides(FbState fb, FbBox box)
    {
        var p = box.P;
        if (!fb.columns || p.BorderSideRgb is not { } colours || box.W <= 0 || box.H <= 0) return false;
        var (page, py) = FbPageOf(fb, box.Y);
        if (fb.paintPage is null && FbPageOf(fb, box.Y + box.H - FbEpsilon).page != page) return false;
        double x0 = box.X, x1 = box.X + box.W, yt = fb.pageH - py, yb = yt - box.H;
        double t = p.Border.T, r = p.Border.R, b = p.Border.B, l = p.Border.L;
        var quads = new (double x, double y)[][]
        {
            new[] { (x0, yt), (x1, yt), (x1 - r, yt - t), (x0 + l, yt - t) },
            new[] { (x1, yt), (x1, yb), (x1 - r, yb + b), (x1 - r, yt - t) },
            new[] { (x1, yb), (x0, yb), (x0 + l, yb + b), (x1 - r, yb + b) },
            new[] { (x0, yb), (x0, yt), (x0 + l, yt - t), (x0 + l, yb + b) },
        };
        var widths = new[] { t, r, b, l };
        var sb = FbOps(fb, page);
        for (var i = 0; i < 4; i++)
        {
            var rgb = colours[i] ?? p.BorderRgb;
            if (widths[i] <= 0 || rgb.Length == 0) continue;
            var q = quads[i];
            sb.Append(Compat.Format(fb.invc, $"q {rgb} rg {q[0].x:0.###} {q[0].y:0.###} m {q[1].x:0.###} {q[1].y:0.###} l {q[2].x:0.###} {q[2].y:0.###} l {q[3].x:0.###} {q[3].y:0.###} l h f Q\n"));
        }
        return true;
    }

    /// <summary>Where an absolutely positioned box's `clip: rect()` ends what it holds - its right and bottom cut
    /// edges on the sheet - or null when it has none.</summary>
    private static (double right, double bottom)? FbRectClipEnd(FbBox box)
    {
        if (box.P.ClipRect is not { } c || !box.P.OutOfFlow) return null;
        return (box.X + (double.IsNaN(c.R) ? box.W : c.R), box.Y + (double.IsNaN(c.B) ? box.H : c.B));
    }

    /// <summary>Open an absolutely positioned box's `clip: rect()` on its sheet (in the box's own space:
    /// it is opened inside the box's transform), or null when it has none.</summary>
    private static FbOpenClip? FbOpenRectClip(FbState fb, FbBox box)
    {
        if (box.P.ClipRect is not { } c || !box.P.OutOfFlow) return null;
        double l = double.IsNaN(c.L) ? 0 : c.L, t = double.IsNaN(c.T) ? 0 : c.T;
        double r = double.IsNaN(c.R) ? box.W : c.R, btm = double.IsNaN(c.B) ? box.H : c.B;
        double w = Math.Max(0, r - l), h = Math.Max(0, btm - t);
        var (page, py) = FbPageOf(fb, box.Y + t);
        var ops = Compat.Format(fb.invc, $"q {box.X + l:0.###} {fb.pageH - py - h:0.###} {w:0.###} {h:0.###} re W n\n");
        FbOps(fb, page).Append(ops);
        var clip = new FbOpenClip(page, ops);
        fb.openClips.Add(clip);
        return clip;
    }
}
