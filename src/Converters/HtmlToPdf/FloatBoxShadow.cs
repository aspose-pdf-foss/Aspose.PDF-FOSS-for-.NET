using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Converters;

// A BOX'S SHADOW (the column and positioned claims'): `box-shadow: [dx] [dy] [blur] [spread] [colour]`, outer
// shadows only (an inset one is not drawn), each painted under the box's ground in its own shape - the
// rounded box a radius makes, offset by dx / dy and grown by its spread - the last listed lowest. The blur
// is the Gaussian CSS asks for (deviation half the blur radius), stepped: layer m of K, outermost first, is the
// shape grown by the deviation times the normal quantile of 1 - (m - 1/2) / K, at the alpha that brings the
// cover inside it to m / K - so the cover falls off the shape's edge as the Gaussian's does: a disc's 3px
// shadow 1px down and left rims it dark at the bottom left and fades out at its top right.
internal static partial class HtmlToPdfConverter
{
    // (the standard normal quantiles of 1 - (m - 1/2) / 6, m = 1..6: the layers' edges in deviations)
    private static readonly double[] FbShadowQuantiles = { 1.383, 0.6745, 0.2104, -0.2104, -0.6745, -1.383 };

    /// <summary>One outer shadow: its offsets, blur and spread in pt and its colour.</summary>
    private sealed record FbShadow(double Dx, double Dy, double Blur, double Spread, string Rgb);

    /// <summary>The box's outer shadows from `box-shadow` (comma-separated, the first on top), or null for none.</summary>
    private static List<FbShadow>? FbReadShadows(FbState fb, HtmlNode el, double emPx)
    {
        var v = (FbDecl(fb, el, "box-shadow") ?? "").Trim();
        if (v.Length == 0 || v.Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
        List<FbShadow>? shadows = null;
        foreach (var one in SafeRegex.Split(v, @",(?![^(]*\))"))
        {
            var lengths = new List<double>();
            string? rgb = null;
            var inset = false;
            foreach (var tok in SafeRegex.Split(one.Trim(), @"\s+(?![^(]*\))").Where(t => t.Length > 0))
            {
                if (tok.Equals("inset", StringComparison.OrdinalIgnoreCase)) inset = true;
                else if (char.IsDigit(tok[0]) || tok[0] is '-' or '+' or '.') lengths.Add(FbLengthPx(tok, emPx) * FbPxPt);
                else rgb = FbRgb(tok) ?? rgb;
            }
            if (inset || lengths.Count < 2) continue;
            (shadows ??= new List<FbShadow>()).Add(new FbShadow(lengths[0], lengths[1], lengths.Count > 2 ? Math.Max(0, lengths[2]) : 0,
                lengths.Count > 3 ? lengths[3] : 0, rgb ?? "0 0 0"));
        }
        return shadows;
    }

    /// <summary>Paint the box's outer shadows under its ground, the last listed first; none for a box spanning sheets.</summary>
    private static void FbPaintShadows(FbState fb, FbBox box)
    {
        if (box.P.Shadows is not { } shadows || box.W <= 0 || box.H <= 0) return;
        var (page, py) = FbPageOf(fb, box.Y);
        if (fb.paintPage is { } painting) page = painting;
        else if (FbPageOf(fb, box.Y + box.H - FbEpsilon).page != page) return;
        if (page >= fb.pageObjs.Count) return;
        var y = fb.pageH - py - box.H;
        var r = box.P.Radii is { } radii ? FbCornerRadii(radii, box.W, box.H) : new double[4];
        var sb = FbOps(fb, page);
        for (var i = shadows.Count - 1; i >= 0; i--)
        {
            var s = shadows[i];
            var steps = s.Blur > FbEpsilon ? FbShadowQuantiles.Length : 1;
            for (var m = 1; m <= steps; m++)
            {
                // (layer m, outermost first: the spread shape grown by the deviation times its quantile)
                var grow = s.Spread + (steps == 1 ? 0 : s.Blur / 2 * FbShadowQuantiles[m - 1]);
                double w = box.W + 2 * grow, h = box.H + 2 * grow;
                if (w <= 0 || h <= 0) continue;
                var gs = FbAlphaGState(fb.pageObjs[page], 1.0 / (steps - m + 1));
                sb.Append(Compat.Format(fb.invc, $"q /{gs} gs {s.Rgb} rg "));
                FbRoundedPath(fb, sb, box.X + s.Dx - grow, y - s.Dy - grow, w, h, Array.ConvertAll(r, c => c > 0 ? Math.Max(0, c + grow) : 0));
                sb.Append("f Q\n");
            }
        }
    }
}
