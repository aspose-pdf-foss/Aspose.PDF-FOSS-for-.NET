using System.Runtime.InteropServices;
using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.Devices.Rasterizer;
using Aspose.Pdf.IO;
using Aspose.Pdf.Shading;
using Aspose.Pdf.Text;

namespace Aspose.Pdf.Devices;

public sealed partial class SoftwarePageRenderer
{
    private static void DrawFormXObject(RenderContext ctx, PdfStream formStream, GraphicsState state)
    {
        var fo = new FormXObjectDrawState();
        fo.ctx = ctx;
        fo.formStream = formStream;
        fo.state = state;
        // A form hidden by the default optional-content configuration renders as
        // if absent (e.g. a print-only /Background layer wrapping the page scan).
        if (IsOcHidden(fo.formStream.Dict.Get("OC"), fo.ctx.Reader, fo.ctx.OcgHidden)) return;
        if (_formDepth > 64 || !OpenStream(fo.formStream)) return;
        _formDepth++;
        try
        {
        try { fo.formContent = fo.ctx.Reader.DecodeStream(fo.formStream); }
        catch { return; }

        fo.formResources = fo.ctx.Reader.ResolveDict(fo.formStream.Dict.Get("Resources"));
        fo.formFontDicts = ResolveFontDicts(fo.formResources, fo.ctx.Reader);
        fo.formExtGStates = ResolveExtGStates(fo.formResources, fo.ctx.Reader);
        fo.formXObjects = ResolveAllXObjects(fo.formResources, fo.ctx.Reader);

        // Merge parent resources for fallback
        if (fo.ctx.FontDicts is not null)
            foreach (var kv in fo.ctx.FontDicts)
                fo.formFontDicts.TryAdd(kv.Key, kv.Value);
        if (fo.ctx.AllXObjects is not null)
            foreach (var kv in fo.ctx.AllXObjects)
                fo.formXObjects.TryAdd(kv.Key, kv.Value);

        fo.formMatrix = ExtractFormMatrix(fo.formStream.Dict);
        fo.effectiveCtm = fo.formMatrix is not null
            ? GraphicsState.MultiplyMatrices(fo.formMatrix, fo.state.Ctm)
            : (double[])fo.state.Ctm.Clone();

        // A form whose box lies off the canvas draws nothing on it: of a page drawn in strips
        // most forms lie off most strips, and each would still take a mask of the canvas's size.
        if (fo.ctx.Target is null && FormBoxOnCanvas(fo.ctx, fo.formStream.Dict, fo.effectiveCtm) is { } formBox
            && MissesCanvas(fo.ctx, formBox.Pixels)) return;

        // On a drawing surface the form's box is clipped by the surface (see DrawFormXObjectDirect);
        // only a group, which this renderer draws itself, still needs the mask.
        fo.formClipMask = fo.ctx.Target is null
            ? BuildFormBBoxClip(fo.ctx, fo.formStream.Dict, fo.effectiveCtm, fo.ctx.ClipMask)
            : null;

        fo.groupDict = fo.ctx.Reader.ResolveDict(fo.formStream.Dict.Get("Group"));
        fo.isTransparencyGroup = fo.groupDict is not null
            && fo.groupDict.GetName("S") == "Transparency";

        if (fo.isTransparencyGroup)
        {
            DrawTransparencyGroupForm(fo);
        }
        else
        {
            DrawFormXObjectDirect(fo);
        }
        }
        finally
        {
            // The form's own clip is held by its content alone, which is drawn by now.
            if (fo.formClipMask is { } formClip && !ReferenceEquals(formClip, fo.ctx.ClipMask)) ReturnClipMask(fo.ctx, formClip);
            _formDepth--;
            CloseStream(fo.formStream);
        }
    }

    /// <summary>
    /// Composite a transparency-group's scratch RGBA buffer back into the parent
    /// pixel buffer using the supplied blend mode and group fill-alpha. PDF 32000
    /// §11.6.6: each non-zero scratch pixel multiplies its alpha by the group
    /// fill-alpha and blends with the parent at that effective alpha — unless the PARENT
    /// is a knockout group, in which case §11.4.5 applies instead and the element replaces
    /// what is under it.
    /// </summary>
    private static void CompositeGroupBuffer(RenderContext ctx, byte[] scratch, string blendMode, double groupAlpha,
        byte[]? groupSoftMask, int bandStart, int bandEnd)
    {
        var ga = (int)Math.Round(Compat.Clamp(groupAlpha, 0.0, 1.0) * 255);
        var mode = BlendModes.Parse(blendMode);
        var dst = ctx.Pixels;
        // PDF 32000 §11.4.5: inside a knockout group every element composites with the
        // group’s INITIAL backdrop rather than with the elements before it, so the last one
        // to cover a pixel is the one that shows. SetPixel already did this for direct
        // draws, but a member that is ITSELF a group arrives here already flattened and was
        // blended in like any other - four circles that should have overlapped opaquely came
        // out as multiplied mud. The initial backdrop is transparent, so there is nothing
        // for the blend mode to act on and the colour passes through unchanged.
        var knockout = ctx.IsKnockoutGroup;

        // A group that started on a copy of the parent and is laid back plainly - opaque, Normal,
        // unmasked - changes the parent only where it drew: an opaque pixel the group left as it
        // found it is written back as it is, and a clear one is passed over. Such a group is as a
        // rule a small part of the page and there are hundreds on some pages, so only the stretch
        // where the two buffers differ is composited; the rest is walked for the pixels that are
        // neither opaque nor clear, which blend with themselves and are composited as before.
        // Nothing of the group lies outside the band of rows its clip reaches (see GroupBand),
        // so no more than the band is looked at.
        var from = bandStart;
        var to = bandEnd;
        if (ga == 255 && !knockout && mode == Rasterizer.BlendMode.Normal && groupSoftMask is null && scratch.Length == dst.Length)
        {
            var first = Compat.FirstDifference(scratch, dst, bandStart, bandEnd);
            from = first < 0 ? bandEnd : first & ~3;
            to = first < 0 ? bandEnd : (Compat.LastDifference(scratch, dst, bandStart, bandEnd) | 3) + 1;
            CompositeUnchangedPixels(dst, scratch, mode, ga, bandStart, from);
            CompositeUnchangedPixels(dst, scratch, mode, ga, to, bandEnd);
        }
        CompositeGroupRange(dst, scratch, mode, ga, knockout, groupSoftMask, from, to);
    }

    /// <summary>Composites the pixels of a stretch in which the group's buffer holds what the
    /// parent holds, and which are neither opaque nor clear: each is composited on its own, the
    /// way <see cref="CompositeGroupRange"/> does every pixel.</summary>
    /// <summary>The stretch of a page-sized pixel buffer a group can draw in: the rows from the
    /// first to the last one its clip lets anything through, as byte offsets - the whole buffer
    /// for a group without a clip, and nothing for one whose clip is empty. Every draw of the
    /// group goes through that clip or a narrower one, so its buffer is seeded, converted and
    /// composited over these rows only; a page of hundreds of small groups otherwise copies and
    /// walks the whole page for each.</summary>
    private static (int start, int end) GroupBand(byte[]? clipMask, int pixelW, int pixelBytes)
    {
        const int BytesPerPixel = 4;
        if (clipMask is null || pixelW <= 0 || clipMask.Length * BytesPerPixel != pixelBytes) return (0, pixelBytes);
        var (from, to) = PaintedStretch(clipMask, pixelW);
        var first = Compat.IndexOfNonZero(clipMask, from, to);
        if (first < 0) return (0, 0);
        var last = Compat.LastIndexOfNonZero(clipMask, from, to);
        var rowBytes = pixelW * BytesPerPixel;
        return (first / pixelW * rowBytes, (last / pixelW + 1) * rowBytes);
    }

    private static void CompositeUnchangedPixels(byte[] dst, byte[] scratch, Rasterizer.BlendMode mode, int ga, int start, int end)
    {
        for (var i = start; i < end; i += 4)
        {
            var sa = scratch[i + 3];
            if (sa == 255 || sa == 0) continue;
            CompositeGroupRange(dst, scratch, mode, ga, knockout: false, groupSoftMask: null, i, i + 4);
        }
    }

    /// <summary>Composites the pixels from <paramref name="start"/> up to <paramref name="end"/>
    /// of a group's buffer into the parent's (see <see cref="CompositeGroupBuffer"/>).</summary>
    private static void CompositeGroupRange(byte[] dst, byte[] scratch, Rasterizer.BlendMode mode, int ga, bool knockout,
        byte[]? groupSoftMask, int start, int end)
    {
        for (var i = start; i < end; i += 4)
        {
            var sa = scratch[i + 3];
            if (sa == 0)
            {
                // A run of untouched pixels - all four bytes zero, most of a group's
                // page-sized buffer - is passed over in one search.
                var next = Compat.IndexOfNonZero(scratch, i + 4, end);
                if (next < 0) break;
                i = (next & ~3) - 4;
                continue;
            }
            // The /SMask that was active at the `Do` masks the GROUP as a whole (PDF 32000
            // §11.6.6): the group renders to its own buffer and that buffer composites
            // through the mask. Ignoring it here let a whole group land at full strength —
            // a soft drop-shadow group painted its dark rectangle straight across the
            // artwork it was supposed to sit behind. Direct draws already honour the mask
            // via SetPixel; this loop writes dst itself, so it has to apply it too.
            if (groupSoftMask is not null)
            {
                var gm = groupSoftMask[i >> 2];
                if (gm == 0) continue;
                sa = (byte)((sa * gm) / 255);
                if (sa == 0) continue;
            }
            int sr = scratch[i], sg = scratch[i + 1], sb = scratch[i + 2];
            // An opaque pixel composited Normally at full group alpha replaces what is under
            // it: the weighted sum below works out to exactly its own colour, fully opaque.
            if (sa == 255 && ga == 255 && !knockout && mode == Rasterizer.BlendMode.Normal)
            {
                dst[i] = (byte)sr;
                dst[i + 1] = (byte)sg;
                dst[i + 2] = (byte)sb;
                dst[i + 3] = 255;
                continue;
            }
            int dr = dst[i], dg = dst[i + 1], db = dst[i + 2];

            // The destination may itself be transparent - a group nested inside another
            // group composites into a scratch buffer that starts empty, and an empty pixel
            // still carries RGB, namely zero. Weighting the blend by the backdrop’s alpha is
            // what PDF 32000 §11.3.6 asks for and is what stops a Multiply group from coming
            // out solid black over nothing: a page of coloured circles did exactly that.
            var effAko = (sa * ga) / 255;
            if (knockout)
            {
                if (effAko <= 0) continue;
                dst[i] = (byte)sr;
                dst[i + 1] = (byte)sg;
                dst[i + 2] = (byte)sb;
                dst[i + 3] = (byte)effAko;
                continue;
            }

            var da = dst[i + 3] / 255.0;
            if (mode != Rasterizer.BlendMode.Normal)
            {
                var (br, bg, bb) = BlendModes.Blend(mode, dr, dg, db, sr, sg, sb);
                sr = (int)(sr + (br - sr) * da);
                sg = (int)(sg + (bg - sg) * da);
                sb = (int)(sb + (bb - sb) * da);
            }

            var effA = (sa * ga) / 255;
            if (effA <= 0) continue;
            var srcA = effA / 255.0;
            var keep = da * (1.0 - srcA);
            var outA = srcA + keep;
            if (outA <= 0) continue;
            dst[i]     = (byte)((sr * srcA + dr * keep) / outA);
            dst[i + 1] = (byte)((sg * srcA + dg * keep) / outA);
            dst[i + 2] = (byte)((sb * srcA + db * keep) / outA);
            dst[i + 3] = (byte)Math.Round(outA * 255);
        }
    }

    /// <summary>
    /// Render a soft-mask /SMask group (PDF 32000 §11.6.5.4) into a per-pixel alpha
    /// buffer matching the page-pixel grid. Renders the /G group as a Form XObject
    /// using the snapshotted gs-time CTM, then derives the per-pixel mask: luminance
    /// for /S /Luminosity (multiplied by the rendered alpha), the alpha channel for
    /// /S /Alpha. /BC pre-fills the scratch backdrop for Luminosity (default black =
    /// fully-masked outside the drawn area). Cached per page on the RenderContext
    /// so a single SMask referenced from many paint operations is rendered once.
    /// Returns null if the group can't be resolved.
    /// </summary>
    private static byte[]? ResolveSoftMaskAlpha(RenderContext ctx, SoftMaskInfo smInfo)
    {
        var groupObj = smInfo.Dict.Get("G");
        var cacheKey = groupObj is PdfIndirectRef gr
            ? gr.ObjectNumber
            : -System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(smInfo.Dict);
        if (ctx.SoftMaskCache.TryGetValue(cacheKey, out var cached)) return cached;

        var alphaBuf = RenderSoftMaskAlpha(ctx.Reader, ctx.PixelW, ctx.PixelH, ctx.Scale, ctx.MediaBox, smInfo);
        if (alphaBuf is not null) ctx.SoftMaskCache[cacheKey] = alphaBuf;
        return alphaBuf;
    }

    internal static byte[]? RenderSoftMaskAlpha(PdfReader reader, int pixelW, int pixelH,
        double scale, Rectangle mediaBox, SoftMaskInfo smInfo)
    {
        var groupStream = reader.ResolveStream(smInfo.Dict.Get("G"));
        if (groupStream is null || pixelW <= 0 || pixelH <= 0) return null;

        var scratchLen = pixelW * pixelH * 4;
        byte[] scratchPixels;
        var pooled = !_softMaskScratchBusy;
        if (pooled)
        {
            scratchPixels = _softMaskScratch is { } s && s.Length == scratchLen ? s : new byte[scratchLen];
            if (ReferenceEquals(scratchPixels, _softMaskScratch)) Array.Clear(scratchPixels, 0, scratchPixels.Length);
            _softMaskScratch = scratchPixels;
            _softMaskScratchBusy = true;
        }
        else
            scratchPixels = new byte[scratchLen];
        try
        {
            if (smInfo.Subtype == "Luminosity")
            {
                // /BC is routinely written as an INDIRECT reference; reading it without
                // resolving silently dropped every backdrop colour and left the mask
                // group flooded with black - fully transparent - outside its own content.
                var bc = reader.Resolve(smInfo.Dict.Get("BC")) as PdfArray;
                var (br, bg, bb) = SampleBackdropRgb(bc);
                // The backdrop pixel's four bytes written as one 32-bit value across the buffer.
                var backdrop = System.Runtime.InteropServices.MemoryMarshal.Read<uint>(new byte[] { br, bg, bb, 255 });
                System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(scratchPixels.AsSpan()).Fill(backdrop);
            }

            var scratchCtx = new RenderContext(scratchPixels, pixelW, pixelH, scale, mediaBox, reader);
            var maskState = new GraphicsState { Ctm = (double[])smInfo.Ctm.Clone() };
            DrawFormXObject(scratchCtx, groupStream, maskState);

            var alphaBuf = new byte[pixelW * pixelH];
            if (smInfo.Subtype == "Alpha")
            {
                for (var i = 0; i < alphaBuf.Length; i++)
                    alphaBuf[i] = scratchPixels[i * 4 + 3];
            }
            else
            {
                // Luminosity: Y = 0.299R + 0.587G + 0.114B (Rec.601), multiplied by the
                // rendered alpha so untouched scratch pixels (alpha 0) contribute 0 to
                // the mask. /BC pre-fill keeps "background" alpha at 255 with the
                // backdrop colour, so its luminance becomes the outside-of-content mask.
                for (var i = 0; i < alphaBuf.Length; i++)
                {
                    var p = i * 4;
                    var y = (scratchPixels[p] * 299 + scratchPixels[p + 1] * 587 + scratchPixels[p + 2] * 114 + 500) / 1000;
                    alphaBuf[i] = (byte)((y * scratchPixels[p + 3] + 127) / 255);
                }
            }

            // /TR transfer function (PDF 32000 §11.6.5.4 step e): an optional 1-input
            // function applied to the extracted mask value before it modulates source
            // alpha. Default is the identity if absent. Common in PDFs that want a
            // gamma-style shaping of the mask (e.g. soften a luminosity mask).
            ApplyTransferFunction(alphaBuf, smInfo.Dict.Get("TR"), reader);
            return alphaBuf;
        }
        finally
        {
            if (pooled) _softMaskScratchBusy = false;
        }
    }

    /// <summary>Apply an /SMask /TR 1-input function to a byte-mask in place.
    /// Function input/output are in [0,1]; we map through byte/255 ↔ value.
    /// /Identity (a PdfName) is a no-op. Anything that fails to parse or
    /// evaluate returns gracefully without touching the buffer.</summary>
    internal static void ApplyTransferFunction(byte[] alphaBuf, PdfObject? trObj, IO.PdfReader reader)
    {
        if (trObj is null) return;
        var resolved = reader.Resolve(trObj);
        if (resolved is PdfName n && n.Value == "Identity") return;
        var fn = Functions.PdfFunction.Parse(trObj, reader);
        if (fn is null) return;
        // Precompute the 256-entry LUT — TR is called once per mask byte, so a
        // 256-step table costs 256 function evaluations regardless of buffer
        // size and saves the per-pixel evaluation overhead.
        var lut = new byte[256];
        var input = new double[1];
        for (var i = 0; i < 256; i++)
        {
            input[0] = i / 255.0;
            var output = fn.Evaluate(input);
            if (output is null || output.Length == 0) { lut[i] = (byte)i; continue; }
            var v = output[0];
            if (v < 0) v = 0; else if (v > 1) v = 1;
            lut[i] = (byte)Math.Round(v * 255);
        }
        for (var i = 0; i < alphaBuf.Length; i++)
            alphaBuf[i] = lut[alphaBuf[i]];
    }

    /// <summary>
    /// Apply the group's /CS to the rendered scratch buffer in place. We only handle
    /// the 1-component grayscale family (DeviceGray / G / CalGray / 1-channel ICC) —
    /// each non-zero-alpha pixel's RGB is collapsed to its Rec.601 luminance so the
    /// composite back to the parent represents the gray-equivalent of what was drawn.
    /// /DeviceCMYK and richer ICC profiles need a real CS-aware pipeline; for those
    /// the scratch stays RGB (visible difference is small for Normal-mode content).
    /// </summary>
    private static void ConvertScratchForGroupCS(byte[] scratch, PdfDictionary? groupDict, PdfReader reader, int start, int end)
    {
        if (groupDict is null) return;
        var csObj = reader.Resolve(groupDict.Get("CS"));
        if (csObj is null) return;
        var csName = ResolveColorSpaceName(csObj, reader);
        if (csName != "DeviceGray" && csName != "G" && csName != "CalGray") return;

        for (var i = start; i < end; i += 4)
        {
            if (scratch[i + 3] == 0)
            {
                var next = Compat.IndexOfNonZero(scratch, i + 4, end);
                if (next < 0) break;
                i = (next & ~3) - 4;
                continue;
            }
            // Rec.601 luminance: Y = 0.299R + 0.587G + 0.114B (integer fixed-point).
            var y = (byte)((scratch[i] * 299 + scratch[i + 1] * 587 + scratch[i + 2] * 114 + 500) / 1000);
            scratch[i] = y;
            scratch[i + 1] = y;
            scratch[i + 2] = y;
        }
    }

    private static double[]? ExtractFormMatrix(PdfDictionary formDict)
    {
        if (formDict.Get("Matrix") is not PdfArray arr || arr.Count < 6) return null;
        var m = new double[6];
        for (var i = 0; i < 6; i++) m[i] = NumFrom(arr[i]);
        return m;
    }

    // The pixels about a form's box that its antialiased edge may still reach.
    private const double FormBoxEdgeReach = 2;

    /// <summary>A form's box: its corners in form space, normalised, and the pixel bounds of the
    /// four corners carried through the form's matrix; null for a form without a box.</summary>
    private static ((double XMin, double YMin, double XMax, double YMax) Form, (double Left, double Top, double Right, double Bottom) Pixels)?
        FormBoxOnCanvas(RenderContext ctx, PdfDictionary formDict, double[] effectiveCtm)
    {
        if (formDict.Get("BBox") is not PdfArray bbox || bbox.Count < 4) return null;

        double x1 = NumFrom(bbox[0]), y1 = NumFrom(bbox[1]);
        double x2 = NumFrom(bbox[2]), y2 = NumFrom(bbox[3]);
        // Normalise: some PDFs write BBox corners in arbitrary order.
        var xMin = Math.Min(x1, x2); var xMax = Math.Max(x1, x2);
        var yMin = Math.Min(y1, y2); var yMax = Math.Max(y1, y2);

        // Compute pixel-space AABB of the four transformed BBox corners.
        double pxLo = double.MaxValue, pxHi = double.MinValue;
        double pyLo = double.MaxValue, pyHi = double.MinValue;
        var corners = new (double x, double y)[]
        { (xMin, yMin), (xMax, yMin), (xMax, yMax), (xMin, yMax) };
        foreach (var (cx, cy) in corners)
        {
            var tx = effectiveCtm[0] * cx + effectiveCtm[2] * cy + effectiveCtm[4];
            var ty = effectiveCtm[1] * cx + effectiveCtm[3] * cy + effectiveCtm[5];
            var px = (tx - ctx.MediaBox.LLX) * ctx.Scale;
            var py = ctx.PixelH - (ty - ctx.MediaBox.LLY) * ctx.Scale;
            if (px < pxLo) pxLo = px;
            if (px > pxHi) pxHi = px;
            if (py < pyLo) pyLo = py;
            if (py > pyHi) pyHi = py;
        }
        return ((xMin, yMin, xMax, yMax), (pxLo, pyLo, pxHi, pyHi));
    }

    /// <summary>Whether a box of pixel bounds lies wholly off the context's canvas, its
    /// antialiased edge included.</summary>
    private static bool MissesCanvas(RenderContext ctx, (double Left, double Top, double Right, double Bottom) box) =>
        box.Right < -FormBoxEdgeReach || box.Left > ctx.PixelW + FormBoxEdgeReach
        || box.Bottom < -FormBoxEdgeReach || box.Top > ctx.PixelH + FormBoxEdgeReach;

    /// <summary>
    /// Build a pixel-space clip mask for the form's /BBox, intersected with any outer
    /// clip. Returns the outer clip unchanged when /BBox is absent or when the BBox
    /// already covers the whole pixel grid (common case — large icons/stamps).
    /// Materialising a per-form full-page byte[] mask costs W·H bytes each call, which
    /// becomes the dominant rendering cost on pages with hundreds of Form XObjects
    /// (e.g. some documents have ~1000 form references). We therefore skip the mask
    /// whenever the axis-aligned projection of the BBox already covers the drawable
    /// viewport: in that case the BBox clip is a no-op. Forms without a BBox are
    /// technically malformed per §8.10 but do appear in the wild.
    /// </summary>
    private static byte[]? BuildFormBBoxClip(RenderContext ctx, PdfDictionary formDict,
        double[] effectiveCtm, byte[]? outer)
    {
        if (FormBoxOnCanvas(ctx, formDict, effectiveCtm) is not { } box) return outer;
        var (xMin, yMin, xMax, yMax) = box.Form;
        var (pxLo, pyLo, pxHi, pyHi) = box.Pixels;
        // If the BBox AABB covers the whole drawable viewport, the form's BBox clip is
        // a no-op and we can skip the expensive per-form mask allocation+fill.
        var o = DeviceOriginOffset;
        if (pxLo <= o && pxHi >= ctx.PixelW + o && pyLo <= o && pyHi >= ctx.PixelH + o)
            return outer;

        var segments = new List<PathCommand>
        {
            new(PathOp.MoveTo, xMin, yMin),
            new(PathOp.LineTo, xMax, yMin),
            new(PathOp.LineTo, xMax, yMax),
            new(PathOp.LineTo, xMin, yMax),
            new(PathOp.Close),
        };
        var edgeTable = BuildPathEdgeTable(segments, effectiveCtm, ctx);
        var mask = RentClipMask(ctx);
        var rows = ScanlineFiller.BuildMask(edgeTable, mask, ctx.PixelW, ctx.PixelH, evenOdd: false);
        if (outer is not null)
        {
            IntersectMask(mask, outer, ctx.PixelW, rows);
        }
        RememberPaintedRows(mask, rows);
        return mask;
    }
}
