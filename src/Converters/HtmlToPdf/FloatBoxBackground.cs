using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

// A box's background picture (the column claim's): drawn at its natural size from the padding box's
// top left corner over the background colour, tiled along the axes its `background-repeat` allows and
// clipped to the padding box - cut at the sheet bottoms like a fill, so a page box taller than one
// sheet carries the rest of its picture onto the next (a certificate's page boxes, each a 1122 x 793 px
// picture over a grey or yellow box).
internal static partial class HtmlToPdfConverter
{
    private const int FbMaxBackgroundTiles = 400;             // a tiled background past this many tiles is not drawn

    private static readonly Regex FbBackgroundUrlRx = new(@"url\(\s*[""']?([^)""']+?)[""']?\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>One picture of a box's background: its source, the axes it tiles along, where it is seated
    /// (`background-position`) and how large it is drawn (`background-size`).</summary>
    private sealed class FbBgLayer
    {
        public string Src = "";
        public bool RepeatX = true, RepeatY = true;
        public string Position = "", Size = "";
    }

    /// <summary>The element's background picture and repeat, from `background-image` or the shorthand; a
    /// list of pictures, or one the sheet seats or sizes, is kept layer by layer.</summary>
    private static void FbReadBackgroundImage(FbState fb, HtmlNode el, FbBoxProps p, double emPx)
    {
        var image = FbDecl(fb, el, "background-image");
        var shorthand = FbDecl(fb, el, "background");
        var src = image ?? shorthand;
        if (string.IsNullOrEmpty(src)) return;
        if (SafeRegex.Match(FbBackgroundUrlRx, src) is { Success: true } url) p.BgImage = url.Groups[1].Value.Trim();
        else if ((p.BgStripe = FbReadStripe(fb, el, emPx)) is null) return;
        var repeat = (FbDecl(fb, el, "background-repeat")
            ?? (shorthand is not null && SafeRegex.Match(shorthand, @"\b(no-repeat|repeat-x|repeat-y|repeat)\b", RegexOptions.IgnoreCase) is { Success: true } r ? r.Value : "repeat"))
            .Trim().ToLowerInvariant();
        p.BgRepeatX = repeat is "repeat" or "repeat-x";
        p.BgRepeatY = repeat is "repeat" or "repeat-y";
        if (p.BgImage is not null && image is not null) p.BgLayers = FbReadBackgroundLayers(fb, el, image, repeat);
    }

    /// <summary>The layers of a `background-image` list, each with its own entry of the repeat, position and
    /// size lists (a shorter list starts over); null for one picture the sheet neither seats nor sizes, which
    /// is drawn from the corner at its own size as before.</summary>
    private static System.Collections.Generic.List<FbBgLayer>? FbReadBackgroundLayers(FbState fb, HtmlNode el, string image, string repeat)
    {
        var position = FbDecl(fb, el, "background-position");
        var size = FbDecl(fb, el, "background-size");
        var sources = FbCommaList(image);
        if (sources.Length < 2 && string.IsNullOrWhiteSpace(position) && string.IsNullOrWhiteSpace(size)) return null;
        var repeats = FbCommaList(repeat);
        var positions = FbCommaList(position ?? "");
        var sizes = FbCommaList(size ?? "");
        var layers = new System.Collections.Generic.List<FbBgLayer>();
        for (var i = 0; i < sources.Length; i++)
        {
            if (SafeRegex.Match(FbBackgroundUrlRx, sources[i]) is not { Success: true } url) continue;
            var rep = repeats.Length > 0 ? repeats[i % repeats.Length].ToLowerInvariant() : "repeat";
            layers.Add(new FbBgLayer
            {
                Src = url.Groups[1].Value.Trim(),
                RepeatX = rep is "repeat" or "repeat-x",
                RepeatY = rep is "repeat" or "repeat-y",
                Position = positions.Length > 0 ? positions[i % positions.Length] : "",
                Size = sizes.Length > 0 ? sizes[i % sizes.Length] : "",
            });
        }
        return layers.Count > 0 ? layers : null;
    }

    /// <summary>The entries of a comma-separated value, a function's own commas left inside it.</summary>
    private static string[] FbCommaList(string value)
    {
        var parts = new System.Collections.Generic.List<string>();
        foreach (var part in SafeRegex.Split(value, @",(?![^(]*\))"))
            if (part.Trim().Length > 0) parts.Add(part.Trim());
        return parts.ToArray();
    }

    /// <summary>Paint a box's background pictures under its borders and content, clipped to its padding box:
    /// the first of a list on top.</summary>
    private static void FbPaintBackgroundImage(FbState fb, FbBox box)
    {
        var p = box.P;
        if (p.BgLayers is { } layers)
        {
            for (var i = layers.Count - 1; i >= 0; i--) FbPaintBackgroundLayer(fb, box, layers[i]);
            return;
        }
        FbPaintBackgroundLayer(fb, box, new FbBgLayer { Src = p.BgImage!, RepeatX = p.BgRepeatX, RepeatY = p.BgRepeatY });
    }

    private static void FbPaintBackgroundLayer(FbState fb, FbBox box, FbBgLayer layer)
    {
        var p = box.P;
        var bytes = FbPictureBytes(fb, layer.Src);
        if (bytes is null || TryReadImagePixelSize(bytes) is not (var pw, var ph) || pw <= 0 || ph <= 0) return;
        double x0 = box.X + p.Border.L, y0 = box.Y + p.Border.T;
        double w = box.W - p.Border.H, h = box.H - p.Border.V;
        if (w <= 0 || h <= 0) return;
        var (tileW, tileH) = FbBackgroundTile(layer.Size, pw * FbPxPt, ph * FbPxPt, w, h, box.St.Px);
        if (tileW <= FbEpsilon || tileH <= FbEpsilon) return;
        var (seatX, seatY) = FbBackgroundSeat(layer.Position, w - tileW, h - tileH, box.St.Px);
        // (a tiled axis starts at the tile that reaches the padding box's edge; an untiled one holds the seated picture alone)
        var firstX = layer.RepeatX ? seatX - Math.Ceiling(seatX / tileW) * tileW : seatX;
        var firstY = layer.RepeatY ? seatY - Math.Ceiling(seatY / tileH) * tileH : seatY;
        var cols = layer.RepeatX ? (int)Math.Ceiling((w - firstX) / tileW) : 1;
        var rows = layer.RepeatY ? (int)Math.Ceiling((h - firstY) / tileH) : 1;
        if ((long)cols * rows > FbMaxBackgroundTiles) return;
        // (each sheet the padding box crosses draws the tiles that reach into its band, clipped to both)
        var y = y0;
        while (y < y0 + h - FbEpsilon)
        {
            var (page, py) = FbPageOf(fb, y);
            var cut = Math.Min(y0 + h, FbPageBottom(fb, page));
            if (page >= fb.pageObjs.Count) return;
            var shift = py - y;                                // continuous y -> distance from this sheet's top
            FbFlushPageOps(fb, page);
            fb.pageObjs[page].AddContentStream(Encoding.ASCII.GetBytes(Compat.Format(fb.invc,
                $"q {x0:0.###} {fb.pageH - (cut + shift):0.###} {w:0.###} {cut - y:0.###} re W n\n")));
            for (var r = 0; r < rows; r++)
            {
                var top = y0 + firstY + r * tileH;
                if (top >= cut || top + tileH <= y) continue;
                for (var c = 0; c < cols; c++)
                    FbStampAt(fb, bytes, page, x0 + firstX + c * tileW, fb.pageH - (top + shift) - tileH, tileW, tileH);
            }
            fb.pageObjs[page].AddContentStream(Encoding.ASCII.GetBytes("Q\n"));
            y = cut;
        }
    }

    /// <summary>The size a background picture is drawn at: its own, or what `background-size` states - `cover`
    /// and `contain` against the padding box, one or two lengths or percentages of the box (a missing or `auto`
    /// side keeps the picture's proportions).</summary>
    private static (double W, double H) FbBackgroundTile(string size, double ownW, double ownH, double boxW, double boxH, double emPx)
    {
        var parts = size.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return (ownW, ownH);
        if (parts[0] is "cover" or "contain")
        {
            var fit = parts[0] == "cover" ? Math.Max(boxW / ownW, boxH / ownH) : Math.Min(boxW / ownW, boxH / ownH);
            return (ownW * fit, ownH * fit);
        }
        double? width = parts[0] == "auto" ? null : FbSizePt(parts[0], boxW, emPx);
        double? height = parts.Length < 2 || parts[1] == "auto" ? null : FbSizePt(parts[1], boxH, emPx);
        if (width is null && height is null) return (ownW, ownH);
        return (width ?? height!.Value * ownW / ownH, height ?? width!.Value * ownH / ownW);
    }

    /// <summary>Where a background picture's top left corner stands in the padding box, from a
    /// `background-position`: the free space each way (the box less the picture) is shared by a percentage,
    /// a keyword puts the picture at that edge or the centre, and a length after an edge keyword
    /// (`right 70px top 140px`) insets it from that edge; a lone length is from the left, or the top.</summary>
    private static (double X, double Y) FbBackgroundSeat(string position, double freeW, double freeH, double emPx)
    {
        var tokens = position.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        double? x = null, y = null;
        var plain = 0;
        for (var i = 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            var inset = i + 1 < tokens.Length && t is "left" or "right" or "top" or "bottom" ? FbSizePt(tokens[i + 1], t is "left" or "right" ? freeW : freeH, emPx, allowNegative: true) : null;
            if (inset is not null) i++;
            switch (t)
            {
                case "left": x = inset ?? 0; break;
                case "right": x = freeW - (inset ?? 0); break;
                case "top": y = inset ?? 0; break;
                case "bottom": y = freeH - (inset ?? 0); break;
                case "center": if (x is null && plain == 0) x = freeW / 2; else y ??= freeH / 2; plain++; break;
                default:
                    if (plain == 0 && x is null) x = FbSizePt(t, freeW, emPx, allowNegative: true);
                    else y ??= FbSizePt(t, freeH, emPx, allowNegative: true);
                    plain++;
                    break;
            }
        }
        if (tokens.Length == 0) return (0, 0);
        return (x ?? freeW / 2, y ?? freeH / 2);
    }

    /// <summary>A picture's bytes by its source, loaded once per document (null when it does not load).</summary>
    private static byte[]? FbPictureBytes(FbState fb, string src)
    {
        if (fb.pictureBytes.TryGetValue(src, out var bytes)) return bytes;
        try { bytes = FbInlineDrawing(fb, src) ?? LoadConverterImage(src, fb.options); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { bytes = null; }
        fb.pictureBytes[src] = bytes;
        return bytes;
    }

    /// <summary>The ops a sheet holds so far go down ahead of what is stamped on it next.</summary>
    private static void FbFlushPageOps(FbState fb, int page)
    {
        if (page >= fb.pages.Count) return;
        FbSuspendClips(fb, page, reopen: false);
        if (fb.pages[page].Length > 0)
        {
            fb.pageObjs[page].AddContentStream(Encoding.ASCII.GetBytes(fb.pages[page].ToString()));
            fb.pages[page].Clear();
        }
        FbSuspendClips(fb, page, reopen: true);
    }

    /// <summary>Stamp a picture at a rect in a sheet's own space (an undecodable one stamps nothing).</summary>
    private static void FbStampAt(FbState fb, byte[] bytes, int page, double x, double y, double w, double h)
    {
        try
        {
            var stamp = ImageStamp.FromEncodedBytes(bytes);
            stamp.XIndent = x;
            stamp.YIndent = y;
            stamp.DisplayWidth = w;
            stamp.DisplayHeight = h;
            stamp.ApplyTo(fb.pageObjs[page]);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException or FormatException or System.IO.IOException)
        {
            // an undecodable picture leaves its box to its colour
        }
    }
}
