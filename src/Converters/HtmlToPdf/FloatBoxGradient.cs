using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

// A STRIPE GRADIENT (the column claim's): a `linear-gradient` of two stops whose second starts where the first
// ends - `linear-gradient(90deg, #333 10%, transparent 0)` - is no blend but two bands, the first colour over
// its share of the tile and the second over the rest; tiled by `background-size`, seated by
// `background-position` and repeated as `background-repeat` says, it draws the dotted leader a label's row
// carries along its foot (a 10 x 1 px tile, its first px dark). Across (90deg, `to right`) the bands stand
// side by side, down (180deg, `to bottom`, the default) one over the other. A transparent band paints nothing.
// Other gradients are not drawn.
internal static partial class HtmlToPdfConverter
{
    private const int FbMaxStripeTiles = 4000;                // a striped ground past this many tiles is not drawn (a page of leaders holds ~1000)

    /// <summary>A stripe gradient's tile: its first band's colour (null: transparent) over its share of the
    /// tile, the second's over the rest, side by side when across; the tile's size in pt (0: the padding box).</summary>
    private sealed record FbStripe(string? First, string? Second, double Share, bool Across, double TileW, double TileH, string PosY);

    private static readonly Regex FbStripeRx = new(@"^\s*linear-gradient\(\s*(?:(?<dir>[\d.]+deg|to\s+(?:right|bottom))\s*,)?\s*(?<c1>[^,]+?|[a-z]+\([^)]*\))\s+(?<p1>[\d.]+)%\s*,\s*(?<c2>[^,]+?|[a-z]+\([^)]*\))\s+(?<p2>[\d.]+)%?\s*\)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    private static readonly Regex FbAlphaZeroRx = new(@"^(?:rgba|hsla)\(.*,\s*0(?:\.0*)?\s*\)$|^transparent$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>The element's stripe gradient from `background-image`, or null when it states none (or another gradient).</summary>
    private static FbStripe? FbReadStripe(FbState fb, HtmlNode el, double emPx)
    {
        var image = FbDecl(fb, el, "background-image");
        if (string.IsNullOrEmpty(image) || SafeRegex.Match(FbStripeRx, image) is not { Success: true } m) return null;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        double p1 = double.Parse(m.Groups["p1"].Value, inv), p2 = double.Parse(m.Groups["p2"].Value, inv);
        if (p2 > p1 || p1 <= 0 || p1 >= 100) return null;     // (a blend, not two bands)
        var dir = m.Groups["dir"].Value.Trim().ToLowerInvariant();
        bool across;
        if (dir is "90deg" or "to right") across = true;
        else if (dir is "" or "180deg" or "to bottom") across = false;
        else return null;
        string? Band(string c) => SafeRegex.IsMatch(FbAlphaZeroRx, c.Trim()) ? null : FbRgb(c.Trim()) ?? null;
        var first = Band(m.Groups["c1"].Value);
        var second = Band(m.Groups["c2"].Value);
        if (first is null && second is null) return null;
        var size = (FbDecl(fb, el, "background-size") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        double TileSide(int i) => size.Length > i && FbSizePt(size[i], 0, emPx) is { } pt ? pt : 0;
        var tileW = TileSide(0);
        var tileH = size.Length > 1 ? TileSide(1) : tileW;
        var pos = (FbDecl(fb, el, "background-position") ?? "").Trim().ToLowerInvariant();
        var posY = pos.Split(' ').FirstOrDefault(w => w is "top" or "bottom" or "center") ?? "top";
        return new FbStripe(first, second, p1 / 100, across, tileW, tileH, posY);
    }

    /// <summary>Paint the stripe's tiles inside the box's padding box: repeated along each axis its repeat allows
    /// (a tile the axis does not repeat stands once, at its position), each cut at the padding box.</summary>
    private static void FbPaintStripe(FbState fb, FbBox box, FbStripe s)
    {
        var p = box.P;
        double x0 = box.X + p.Border.L, y0 = box.Y + p.Border.T;
        double w = box.W - p.Border.H, h = box.H - p.Border.V;
        if (w <= 0 || h <= 0) return;
        double tw = s.TileW > 0 ? s.TileW : w, th = s.TileH > 0 ? s.TileH : h;
        var cols = p.BgRepeatX ? (int)Math.Ceiling(w / tw) : 1;
        var rows = p.BgRepeatY ? (int)Math.Ceiling(h / th) : 1;
        if ((long)cols * rows > FbMaxStripeTiles) return;
        double top0;
        if (p.BgRepeatY) top0 = y0;
        else if (s.PosY == "bottom") top0 = y0 + h - th;
        else if (s.PosY == "center") top0 = y0 + (h - th) / 2;
        else top0 = y0;
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                double tx = x0 + c * tw, ty = top0 + r * th;
                FbStripeBand(fb, s.First, tx, ty, s.Across ? tw * s.Share : tw, s.Across ? th : th * s.Share, x0, y0, w, h);
                FbStripeBand(fb, s.Second, s.Across ? tx + tw * s.Share : tx, s.Across ? ty : ty + th * s.Share,
                    s.Across ? tw * (1 - s.Share) : tw, s.Across ? th : th * (1 - s.Share), x0, y0, w, h);
            }
    }

    /// <summary>One band of a tile, cut at the padding box (nothing for a transparent band).</summary>
    private static void FbStripeBand(FbState fb, string? rgb, double x, double y, double w, double h, double bx, double by, double bw, double bh)
    {
        if (rgb is null) return;
        double l = Math.Max(x, bx), t = Math.Max(y, by), r = Math.Min(x + w, bx + bw), b = Math.Min(y + h, by + bh);
        FbFillRect(fb, l, t, r - l, b - t, rgb);
    }
}
