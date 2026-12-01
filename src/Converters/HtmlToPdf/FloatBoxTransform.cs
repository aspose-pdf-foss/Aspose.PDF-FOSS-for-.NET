using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

// An out-of-flow box's TRANSFORM (the positioned claim's): a scale, a translation and a rotation -
// `scale()`, `scaleX()`, `scaleY()`, `translate()`, `rotate()`, or a `matrix()` - about the point its
// `transform-origin` names (the box's centre unless it says otherwise). The box lays out
// untransformed, at its offsets; its whole subtree then paints through the one matrix, on the sheet
// its origin stands on, and the sheet's ink and page count read its transformed extent. A PDF
// converter's page export draws every line this way: a font size four times the shown one, scaled
// by a quarter about the line's bottom left corner; a pie chart of half discs turns each slice into
// place about the disc's centre. A skew function is not modelled (no transform).
internal static partial class HtmlToPdfConverter
{
    /// <summary>The matrix (x' = Sx x + C y, y' = B x + Sy y), the origin in continuous space and the
    /// translation (pt, y down).</summary>
    private sealed record FbScale(double Sx, double Sy, double Ox, double Oy, double Tx, double Ty, double B = 0, double C = 0)
    {
        public bool Turns => Math.Abs(B) > FbEpsilon || Math.Abs(C) > FbEpsilon;
        public double MapX(double x) => Ox + Sx * (x - Ox) + Tx;
        public double MapY(double y) => Oy + Sy * (y - Oy) + Ty;

        /// <summary>The extent a rectangle's four corners reach once mapped: the largest x, or the largest y.</summary>
        public double MapMax(double left, double top, double right, double bottom, bool vertical)
        {
            var max = double.MinValue;
            foreach (var (x, y) in new[] { (left, top), (right, top), (right, bottom), (left, bottom) })
                max = Math.Max(max, vertical ? Oy + B * (x - Ox) + Sy * (y - Oy) + Ty : Ox + Sx * (x - Ox) + C * (y - Oy) + Tx);
            return max;
        }
    }

    private static readonly Regex FbTransformFnRx = new(@"([a-zA-Z]+)\(([^)]*)\)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>Read the box's transform once its untransformed box is laid out and seated.</summary>
    private static void FbReadTransform(FbState fb, FbBox box, HtmlNode el)
    {
        var value = FbDecl(fb, el, "transform");
        if (string.IsNullOrWhiteSpace(value) || FbTransformMatrix(value, box.St.Px, box.W, box.H) is not var (sx, b, c, sy, tx, ty)) return;
        if (Math.Abs(sx - 1) < FbEpsilon && Math.Abs(sy - 1) < FbEpsilon && Math.Abs(b) < FbEpsilon && Math.Abs(c) < FbEpsilon
            && Math.Abs(tx) < FbEpsilon && Math.Abs(ty) < FbEpsilon) return;
        var (ox, oy) = FbTransformOrigin(FbDecl(fb, el, "transform-origin"), box);
        box.Xform = new FbScale(sx, sy, ox, oy, tx, ty, b, c);
    }

    /// <summary>The list of transform functions as one axis-aligned matrix (sx, sy, tx, ty in pt), or
    /// null when a function rotates, skews or does not read.</summary>
    private static (double sx, double sy, double tx, double ty)? FbAxisAlignedTransform(string value, double emPx, double boxW = 0, double boxH = 0)
    {
        if (FbTransformMatrix(value, emPx, boxW, boxH) is not var (a, b, c, d, e, f)) return null;
        return Math.Abs(b) > FbEpsilon || Math.Abs(c) > FbEpsilon ? null : (a, d, e, f);
    }

    /// <summary>The list of transform functions as one matrix (a, b, c, d, e, f in CSS's order, the
    /// translation in pt, y down), or null when a function skews or does not read; a translation's
    /// percentage is of the box's own border box (<paramref name="boxW"/>, <paramref name="boxH"/>).</summary>
    private static (double a, double b, double c, double d, double e, double f)? FbTransformMatrix(string value, double emPx, double boxW = 0, double boxH = 0)
    {
        double ma = 1, mb = 0, mc = 0, md = 1, me = 0, mf = 0;
        if (value.Trim().Equals("none", StringComparison.OrdinalIgnoreCase)) return (1, 0, 0, 1, 0, 0);
        var any = false;
        foreach (Match fn in SafeRegex.Matches(FbTransformFnRx, value))
        {
            any = true;
            var name = fn.Groups[1].Value.ToLowerInvariant();
            var args = Array.ConvertAll(fn.Groups[2].Value.Split(','), a => a.Trim());
            double a = 1, b = 0, c = 0, d = 1, e = 0, f = 0;
            switch (name)
            {
                case "matrix" when args.Length == 6:
                    if (!FbNumber(args[1], out b) || !FbNumber(args[2], out c)) return null;
                    if (!FbNumber(args[0], out a) || !FbNumber(args[3], out d) || !FbNumber(args[4], out e) || !FbNumber(args[5], out f)) return null;
                    e *= FbPxPt; f *= FbPxPt;                  // (the matrix's translation is in px)
                    break;
                case "scale":
                    if (!FbNumber(args[0], out a)) return null;
                    d = args.Length > 1 ? (FbNumber(args[1], out var s2) ? s2 : double.NaN) : a;
                    if (double.IsNaN(d)) return null;
                    break;
                case "scalex": if (!FbNumber(args[0], out a)) { return null; } break;
                case "scaley": if (!FbNumber(args[0], out d)) { return null; } break;
                case "translate":
                    e = FbTranslatePt(args[0], emPx, boxW);
                    f = args.Length > 1 ? FbTranslatePt(args[1], emPx, boxH) : 0;
                    break;
                case "translatex": e = FbTranslatePt(args[0], emPx, boxW); break;
                case "translatey": f = FbTranslatePt(args[0], emPx, boxH); break;
                case "rotate" or "rotatez":
                    if (FbAngleRadians(args[0]) is not { } turn) return null;
                    (a, b, c, d) = (Math.Cos(turn), Math.Sin(turn), -Math.Sin(turn), Math.Cos(turn));
                    break;
                default: return null;
            }
            // (functions compose left to right: the current matrix times the new one)
            (ma, mb, mc, md, me, mf) = (ma * a + mc * b, mb * a + md * b, ma * c + mc * d, mb * c + md * d,
                ma * e + mc * f + me, mb * e + md * f + mf);
        }
        return any ? (ma, mb, mc, md, me, mf) : null;
    }

    /// <summary>An angle in radians: deg, rad, grad, turn, or a bare zero; null when it does not read.</summary>
    private static double? FbAngleRadians(string arg)
    {
        var a = arg.Trim().ToLowerInvariant();
        foreach (var (unit, toRad) in new[] { ("grad", Math.PI / 200), ("deg", Math.PI / 180), ("rad", 1.0), ("turn", 2 * Math.PI) })
            if (a.EndsWith(unit, StringComparison.Ordinal) && FbNumber(a[..^unit.Length], out var n)) return n * toRad;
        return FbNumber(a, out var bare) && Math.Abs(bare) < FbEpsilon ? 0 : null;
    }

    /// <summary>A translation's distance in pt: a length, or a percentage of the box's own extent.</summary>
    private static double FbTranslatePt(string arg, double emPx, double extent)
    {
        var a = arg.Trim();
        if (a.EndsWith('%') && FbNumber(a[..^1], out var pct)) return pct / 100 * extent;
        return FbLengthPx(a, emPx) * FbPxPt;
    }

    private static bool FbNumber(string s, out double n)
        => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out n);

    /// <summary>The origin a transform turns about, in continuous space: two keywords, lengths or
    /// percentages of the border box (the centre when none is declared).</summary>
    private static (double x, double y) FbTransformOrigin(string? value, FbBox box)
    {
        var parts = (value ?? "").Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var xPart = parts.Length > 0 ? parts[0] : "50%";
        var yPart = parts.Length > 1 ? parts[1] : "50%";
        // (a lone vertical keyword names the y; the x stays centred)
        if (parts.Length == 1 && xPart is "top" or "bottom") { yPart = xPart; xPart = "50%"; }
        if (xPart is "top" or "bottom" && yPart is "left" or "right") (xPart, yPart) = (yPart, xPart);
        return (box.X + FbOriginOffset(xPart, box.W, box.St.Px, "left", "right"),
                box.Y + FbOriginOffset(yPart, box.H, box.St.Px, "top", "bottom"));
    }

    private static double FbOriginOffset(string part, double extent, double emPx, string startKeyword, string endKeyword)
    {
        if (part == startKeyword) return 0;
        if (part == endKeyword) return extent;
        if (part == "center") return extent / 2;
        return FbSizePt(part, extent, emPx, allowNegative: true) ?? extent / 2;
    }

    /// <summary>Paint a transformed box: its subtree through the box's matrix, on the sheet its origin
    /// stands on (an enclosing transformed box keeps its own sheet).</summary>
    private static void FbPaintTransformed(FbState fb, FbBox box, FbScale xf)
    {
        var outer = fb.paintPage;
        var page = outer ?? FbPageOf(fb, xf.Oy).page;
        var oxPdf = xf.Ox;
        var oyPdf = fb.pageH - (xf.Oy - FbSheetTop(fb, page));
        // (y flips between the box's space and the page's: the turn terms change sign)
        FbOps(fb, page).Append(Compat.Format(fb.invc,
            $"q {xf.Sx:0.######} {-xf.B:0.######} {-xf.C:0.######} {xf.Sy:0.######} {oxPdf - xf.Sx * oxPdf + xf.C * oyPdf + xf.Tx:0.###} {oyPdf + xf.B * oxPdf - xf.Sy * oyPdf - xf.Ty:0.###} cm\n"));
        fb.paintPage = page;
        try { FbPaintStack(fb, box); }
        finally { fb.paintPage = outer; }
        FbOps(fb, page).Append("Q\n");
    }
}
