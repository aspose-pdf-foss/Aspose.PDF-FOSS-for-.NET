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

    /// <summary>The element's background picture and repeat, from `background-image` or the shorthand.</summary>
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
    }

    /// <summary>Paint a box's background picture under its borders and content, clipped to its padding box.</summary>
    private static void FbPaintBackgroundImage(FbState fb, FbBox box)
    {
        var p = box.P;
        var bytes = FbPictureBytes(fb, p.BgImage!);
        if (bytes is null || TryReadImagePixelSize(bytes) is not (var pw, var ph) || pw <= 0 || ph <= 0) return;
        double tileW = pw * FbPxPt, tileH = ph * FbPxPt;
        double x0 = box.X + p.Border.L, y0 = box.Y + p.Border.T;
        double w = box.W - p.Border.H, h = box.H - p.Border.V;
        if (w <= 0 || h <= 0) return;
        var cols = p.BgRepeatX ? (int)Math.Ceiling(w / tileW) : 1;
        var rows = p.BgRepeatY ? (int)Math.Ceiling(h / tileH) : 1;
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
                var top = y0 + r * tileH;
                if (top >= cut || top + tileH <= y) continue;
                for (var c = 0; c < cols; c++)
                    FbStampAt(fb, bytes, page, x0 + c * tileW, fb.pageH - (top + shift) - tileH, tileW, tileH);
            }
            fb.pageObjs[page].AddContentStream(Encoding.ASCII.GetBytes("Q\n"));
            y = cut;
        }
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
