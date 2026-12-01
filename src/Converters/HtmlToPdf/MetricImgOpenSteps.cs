using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
// The steps of the in-cell metric <img>: the natural-box reserve, the jpeg source read, the absolute placement.

    /// <summary>Reserves the image box from the natural size of a file-backed source when no size is declared.</summary>
    private static void ReserveMetricImgNaturalBox(MetricImgOpenState mi)
    {
        if (Environment.GetEnvironmentVariable("ASPOSE_TRACE_CELL") == "1"
            && mi.tok.Attributes is { } trA && trA.TryGetValue("src", out var trSrc))
            TraceImgOpen(mi, trSrc, Console.Error);
        if (mi.mps.cell!.ImgWPt <= 0 && mi.mps.cell.ImgHPt <= 0
            && mi.tok.Attributes is { } iaN
            && iaN.TryGetValue("src", out var nsrc)
            && (!nsrc.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || nsrc.Contains("base64,R0lGOD", StringComparison.Ordinal)
                || MislabelledPngDataUri(nsrc))
            && LoadConverterImage(DecodeEntities(nsrc), mi.loadOptions) is { Length: > 0 } nbytes
            && TryReadImagePixelSize(nbytes) is (var npw, var nph))
        {
            mi.mps.cell.ImgBytes = nbytes;
            mi.mps.cell.ImgWPt = npw * PxPt;
            mi.mps.cell.ImgHPt = nph * PxPt;
        }
        // A file the loader cannot find, with no alt to show, is the browser's broken-image
        // box: a 34 pt square, its 1 pt bevel dark on top and left, light below and right
        // (probed on the missing header logo: frame 98.25..132.25, the row 34 + its paddings).
        // …and a missing picture the markup SIZED is the broken-image box at that size, its alt
        // unseen, inline after the line's text (measured on the valuation report: 20 × 16 px print
        // and mail icons beside their link text, no alt drawn).
        // …and a REMOTE picture with no alt is the same broken-image box at its declared size, a
        // 6 px gutter on either side of its bevel (probed on the safety data sheet's header logo:
        // a 72 × 79 px remote gif in a 1 px column draws its bevel 100.55..156.55 and holds the
        // column at 65 = 4.5 + 56 + 4.5; a remote picture WITH alt keeps the alt-text model).
        // …and a REMOTE picture with alt that states its width alone - or no side - outside full quirks mode, is Chrome's
        // broken icon and its alt in a box of that width (or after the icon), one icon tall (probed: a 314 px wide picture of a mail's value band holds
        // its red cell 12 pt tall, the icon at the cell's left and the alt after it; report and form cells keep the
        // alt-text model)
        else if (mi.stdSerif && mi.mps.cell.ImgBytes is null && (!_quirksRowStrut || _limitedQuirks)
            && !mi.reportCells && !mi.mps.uaFormCells && !mi.styleSized
            && mi.tok.Attributes is { } iaW && !iaW.ContainsKey("height")
            && (iaW.ContainsKey("width") ? mi.mps.cell.ImgWPt > 0 : mi.mps.cell.ImgWPt <= 0 && mi.mps.cell.ImgHPt <= 0)
            && iaW.TryGetValue("src", out var wsrc) && wsrc.TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase)
            && iaW.TryGetValue("alt", out var walt) && !string.IsNullOrWhiteSpace(walt)
            && !ImageWasFetchedByReference(wsrc)
            && (LoadConverterImage(DecodeEntities(wsrc), mi.loadOptions) is not { Length: > 0 } wBytes || TryReadImagePixelSize(wBytes) is null))
        {
            mi.mps.cell.ImgPlaceholder = true;
            mi.mps.cell.ImgAltText = DecodeEntities(walt).Trim();
            mi.mps.cell.ImgHPt = BrokenImageIconPt;
            // (with no width stated the box is the icon, its alt running on to the cell's edge)
            if (!iaW.ContainsKey("width")) { mi.mps.cell.ImgWPt = BrokenImageIconPt; mi.mps.cell.ImgAltToCellEdge = true; }
        }
        else if (mi.stdSerif && mi.mps.cell.ImgBytes is null
            && mi.tok.Attributes is { } iaB
            && iaB.TryGetValue("src", out var bsrc)
            && !bsrc.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            // (…unless the reference fetched it through the document's remote base: no box then)
            && !ImageWasFetchedByReference(bsrc)
            && (!bsrc.TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase)
                || (!iaB.TryGetValue("alt", out var ralt) || string.IsNullOrWhiteSpace(ralt))
                    && (mi.mps.cell.ImgWPt > 0 || mi.mps.cell.ImgHPt > 0))
            && (!iaB.TryGetValue("alt", out var balt) || string.IsNullOrWhiteSpace(balt)
                || mi.mps.cell.ImgWPt > 0 || mi.mps.cell.ImgHPt > 0)
            // (a source that yields no DECODABLE picture is broken too: a remote host answering a
            // fetch with an error page)
            && (LoadConverterImage(DecodeEntities(bsrc), mi.loadOptions) is not { Length: > 0 } brokenBytes
                || TryReadImagePixelSize(brokenBytes) is null))
        {
            mi.mps.cell.ImgPlaceholder = true;
            mi.mps.cell.ImgRemoteBroken = bsrc.TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase);
            if (Environment.GetEnvironmentVariable("ASPOSE_TRACE_CELL") == "1")
                Console.Error.WriteLine($"[imgph] src={bsrc[..Math.Min(40, bsrc.Length)]} w={mi.mps.cell.ImgWPt:0.#} h={mi.mps.cell.ImgHPt:0.#} remote={mi.mps.cell.ImgRemoteBroken}");
            if (mi.mps.cell.ImgWPt <= 0 && mi.mps.cell.ImgHPt <= 0)
            {
                mi.mps.cell.ImgWPt = BrokenImageBoxPt;
                mi.mps.cell.ImgHPt = BrokenImageBoxPt;
            }
            // (one side alone, outside full quirks mode: Chrome draws the broken icon by itself, the stated side unused)
            else if ((mi.mps.cell.ImgWPt > 0) != (mi.mps.cell.ImgHPt > 0) && (!_quirksRowStrut || _limitedQuirks)
                && mi.mps.cell.ImgRemoteBroken && !mi.styleSized && iaB.ContainsKey("width") != iaB.ContainsKey("height"))
            {
                mi.mps.cell.ImgWPt = BrokenImageIconPt;
                mi.mps.cell.ImgHPt = BrokenImageIconPt;
            }
            else
            {
                if (mi.mps.cell.ImgWPt <= 0) mi.mps.cell.ImgWPt = mi.mps.cell.ImgHPt;
                if (mi.mps.cell.ImgHPt <= 0) mi.mps.cell.ImgHPt = mi.mps.cell.ImgWPt;
                // (the bevel stands OUTSIDE the declared box: a 20 × 16 px icon frames 17 × 14 pt)
                mi.mps.cell.ImgWPt += 2 * BrokenImageBevelPt;
                mi.mps.cell.ImgHPt += 2 * BrokenImageBevelPt;
                mi.mps.cell.ImgAfterText = !MetricTextIsBlank(mi.text);
            }
        }
    }

    /// <summary>The lengths the picture's own style states for its box (`style="height: 24px; width: 24px"`): a
    /// style's length stands over the tag's attribute, as the cascade has it.</summary>
    private static void ReadMetricImgStyleBox(MetricImgOpenState mi)
    {
        if (!mi.stdSerif) return;
        var cell = mi.mps.cell!;
        // (the sheet's rule for the pictures under a scope the table stands in: `#overview img { width: 64px }`)
        var style = "";
        foreach (var scope in mi.mps.hostTableClassNames.Concat(mi.mps.tableClassNames))
            if (ScopedRule(mi.css, scope, "img") is { } imgRule) style += DeclsAsStyle(imgRule);
        if (mi.tok.Attributes is { } attrs && attrs.TryGetValue("style", out var own) && own is not null) style += own;
        if (style.Length == 0) return;
        cell.ImgMarginTopPt = LastStyleLength(style, "margin-top") ?? 0;
        cell.ImgMarginBottomPt = LastStyleLength(style, "margin-bottom") ?? 0;
        if (LastStyleLength(style, "height") is { } hPt)
        {
            cell.ImgHPt = mi.imgH = hPt;
            mi.styleSized = true;
        }
        if (LastStyleLength(style, "width") is { } wPt)
        {
            cell.ImgWPt = mi.imgW = wPt;
            mi.styleSized = true;
        }
    }

    /// <summary>The positive length the last declaration of a property states in a style string; null where the
    /// last one states none (a percent, `auto`).</summary>
    private static double? LastStyleLength(string style, string property)
    {
        var all = SafeRegex.Matches(style, @"(?<![-\w])" + property + @"\s*:\s*([^;]+?)\s*(?:;|$)", RegexOptions.IgnoreCase);
        return all.Count > 0 && TryParseLength(all[^1].Groups[1].Value.Trim()) is { } pt && pt > 0 ? pt : null;
    }

    /// <summary>A picture its style sized draws at that box: the file is loaded, and a side the style leaves out
    /// follows the picture's own aspect.</summary>
    private static void LoadMetricImgAtStyleBox(MetricImgOpenState mi)
    {
        var cell = mi.mps.cell!;
        if (!mi.styleSized || cell.ImgBytes is not null || cell.ImgPlaceholder
            || mi.tok.Attributes is not { } attrs || !attrs.TryGetValue("src", out var src)
            || src.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || LoadConverterImage(DecodeEntities(src), mi.loadOptions) is not { Length: > 0 } bytes
            || TryReadImagePixelSize(bytes) is not (var pw, var ph) || pw <= 0 || ph <= 0) return;
        cell.ImgBytes = bytes;
        cell.ImgStyleSized = true;
        if (cell.ImgWPt <= 0) cell.ImgWPt = cell.ImgHPt * pw / ph;
        if (cell.ImgHPt <= 0) cell.ImgHPt = cell.ImgWPt * ph / pw;
    }

    /// <summary>Sizes every picture declared as a percent of its cell to that share of the cell's
    /// content box, its height following its own aspect - once, after the columns are solved.</summary>
    /// <remarks>Idempotent: a second solve re-derives the share from the box and rescales the height by the
    /// ratio, so a re-solved grid keeps the aspect.</remarks>
    private static void ResolveMetricImgFractions(MetricTableState mt)
    {
        foreach (var r in mt.rows)
            for (var c = 0; c < r.Count && c < mt.nCols; c++)
            {
                var mc = r[c];
                if (mc.ImgWFrac <= 0 || mc.ImgWPt <= 0 || mc.ImgHPt <= 0) continue;
                var boxW = mt.colW[c] + 2 * mt.p;
                for (var k = 1; k < mc.ColSpan && c + k < mt.nCols; k++) boxW += mt.s + mt.colW[c + k] + 2 * mt.p;
                var contentW = boxW - (mc.PadLeft >= 0 ? mc.PadLeft : mt.p) - (mc.PadRight >= 0 ? mc.PadRight : mt.p)
                    - mc.BorderLeftW - mc.BorderRightW;
                if (contentW <= 0) continue;
                var w = contentW * mc.ImgWFrac;
                mc.ImgHPt *= w / mc.ImgWPt;
                mc.ImgWPt = w;
            }
    }

    /// <summary>Where a cell's picture stands: the cell's text-align seats an inline picture at the left, the
    /// centre or the right of the cell's content box; a picture made a block keeps the left.</summary>
    private static double MetricCellImgX(MetricRowsState mr, double boxW)
    {
        var mc = mr.mc;
        var padL = mc.PadLeft >= 0 ? mc.PadLeft : mr.p;
        var x = mr.colX + mc.BorderLeftW + padL;
        if (mc.ImgBlock || mc.Align is not (HorizontalAlignment.Right or HorizontalAlignment.Center)) return x;
        var contentW = boxW - padL - (mc.PadRight >= 0 ? mc.PadRight : mr.p) - mc.BorderLeftW - mc.BorderRightW;
        var free = contentW - mc.ImgWPt;
        if (free <= 0) return x;
        return x + (mc.Align == HorizontalAlignment.Right ? free : free / 2);
    }

    /// <summary>The broken-image box a missing picture without alt text draws, in pt (probed: 34 × 34).</summary>
    /// <summary>ASPOSE_TRACE_CELL=1: the state an in-cell image opens with.</summary>
    private static void TraceImgOpen(MetricImgOpenState mi, string src, System.IO.TextWriter err)
    {
        byte[]? loaded = null;
        try { loaded = LoadConverterImage(DecodeEntities(src), mi.loadOptions); } catch (Exception e) { err.WriteLine("[imgopen] load threw " + e.GetType().Name); }
        err.WriteLine($"[imgopen] src={src[..Math.Min(40, src.Length)]} serif={mi.stdSerif} bytes={(mi.mps.cell!.ImgBytes?.Length ?? 0)} w={mi.mps.cell.ImgWPt:0.#} h={mi.mps.cell.ImgHPt:0.#} loaded={(loaded?.Length ?? 0)} alt={(mi.tok.Attributes is { } a && a.TryGetValue("alt", out var al) ? "'" + al + "'" : "-")}");
    }

    internal const double BrokenImageBoxPt = 34.0;
    /// <summary>The broken-image icon a browser draws alone, in pt (16 px).</summary>
    private const double BrokenImageIconPt = 12.0;

    /// <summary>The gap between a broken picture's icon and the alt it shows after it (Chrome: none past the icon's box).</summary>
    private const double AltAfterIconGapPt = 0.0;
    /// <summary>The broken-image bevel: 1 pt, dark (#555) top and left, light (#aaa) bottom and right.</summary>
    private const double BrokenImageBevelPt = 1.0;
    /// <summary>The 6 px gutter a remote broken image's bevel keeps on either side in its cell
    /// (probed: bevel 100.55..156.55 in a cell starting at 96; the column holds 4.5 + 56 + 4.5).</summary>
    private const double RemoteBrokenImageGutterPt = 4.5;
    private const double BrokenImageDarkGray = 0.333;
    private const double BrokenImageLightGray = 0.667;

    /// <summary>Reads an inline base64 jpeg source into the cell.</summary>
    private static void ReadMetricImgJpegSource(MetricImgOpenState mi)
    {
        if (mi.tok.Attributes is { } iaJ && iaJ.TryGetValue("src", out var jsrc)
            && SafeRegex.Match(jsrc, @"^data:image/jpe?g;base64,(.+)$",
                RegexOptions.IgnoreCase | RegexOptions.Singleline)
                is { Success: true } jdm)
        {
            byte[]? jb = null;
            try { jb = Base64Payload(jdm.Groups[1].Value); }
            catch { /* malformed base64 - no image */ }
            if (jb is not null && JpegDims(jb) is { w: > 0, h: > 0 } jd)
            {
                // (a side the tag leaves out follows the picture's aspect; a max-width rule caps the box whole,
                //  and only a picture that declares no side is held to the viewport)
                // (a length the tag's own style states is its box as much as an attribute is)
                var ownStyle = iaJ.TryGetValue("style", out var ownSt) ? ownSt ?? "" : "";
                // (…and a side the sheet's `img` rule states as auto is the picture's own: the report sheet's
                //  `img { width: auto; max-width: 175mm; height: auto }` draws a 1024×768 px photo declared
                //  622×229 at 496.06 × 372.05)
                var declW = ImgRuleSideAuto(mi.css, "width") ? 0 : mi.imgW > 0 ? mi.imgW : StyleOwnLenPt(ownStyle, "width");
                var declH = ImgRuleSideAuto(mi.css, "height") ? 0 : mi.imgH > 0 ? mi.imgH : StyleOwnLenPt(ownStyle, "height");
                var declared = declW > 0 || declH > 0;
                var jBoxW = declW > 0 ? declW : (declH > 0 ? declH * jd.w / jd.h : jd.w * PxPt);
                var jBoxH = declH > 0 ? declH : jBoxW * jd.h / jd.w;
                var jCapW = ImgRuleMaxWidthPt(mi.css) ?? (declared ? jBoxW : JpegViewportPt);
                if (jBoxW > jCapW) (jBoxW, jBoxH) = (jCapW, jBoxH * jCapW / jBoxW);
                mi.mps.cell!.ImgBytes = jb;
                mi.mps.cell.ImgWPt = jBoxW;
                mi.mps.cell.ImgHPt = jBoxH;
            }
        }
    }

    /// <summary>Places an inline base64 png source absolutely when a pending left fraction asks for it.</summary>
    private static void PlaceMetricImgAbsolute(MetricImgOpenState mi)
    {
        if (mi.mps.pendingAbsLeftFrac >= 0 && mi.mps.cell!.AbsPng is null
            && mi.tok.Attributes is { } iaP
            && iaP.TryGetValue("src", out var psrc)
            && SafeRegex.Match(psrc, @"^data:image/png;base64,(.+)$",
                RegexOptions.IgnoreCase | RegexOptions.Singleline)
                is { Success: true } pdm)
        {
            try
            {
                mi.mps.cell.AbsPng = Base64Payload(pdm.Groups[1].Value);
                mi.mps.cell.AbsPngLeftFrac = mi.mps.pendingAbsLeftFrac;
            }
            catch { /* malformed base64 - no image */ }
        }
    }
}
