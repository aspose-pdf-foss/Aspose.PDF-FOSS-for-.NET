using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.Devices.Rasterizer;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Devices;

public sealed partial class SoftwarePageRenderer
{
    /// <summary>
    /// Whether the surface draws an image itself: one laid over or blended with what is there,
    /// under the surface's own clips. An image under a clip this renderer keeps as pixels (text
    /// used as a clip), under a soft mask or in a knockout group is this renderer's to draw.
    /// </summary>
    private static bool CanvasDrawsImages(RenderContext ctx) =>
        ctx.Target is not null && ctx.ClipMask is null && ctx.SoftMaskAlpha is null && !ctx.IsKnockoutGroup;

    /// <summary>
    /// Draws an upright image on the surface at its own size - its samples (one grey, three
    /// red green blue, or four CMYK a pixel, CMYK taken through the fills' conversion) with the
    /// opacity its mask and the state give - placed on the device rectangle this renderer would
    /// fill and mirrored as it would sample it. The surface scales it, smoothing it where it is
    /// drawn smaller and not where larger, as this renderer averages a reduced image and repeats
    /// the samples of an enlarged one. A mask of another size than the image is sampled at the
    /// device's resolution by this renderer, so such an image, and one the surface cannot take,
    /// is left to it: false says so.
    /// </summary>
    private static bool TryDrawImageOnCanvas(RenderContext ctx, byte[] src, int components, int srcW, int srcH,
        int dstX, int dstY, int dstW, int dstH, byte[]? alpha, int alphaW, int alphaH, double fillAlpha,
        bool flipY, bool flipX, bool overprint)
    {
        if (!CanvasDrawsImages(ctx) || srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0) return false;
        var masked = alpha is not null && alphaW > 0 && alphaH > 0;
        if (masked && (alphaW != srcW || alphaH != srcH || alpha!.Length < srcW * srcH)) return false;
        var count = (long)srcW * srcH;
        if (count * 4 > int.MaxValue || src.Length < count * components) return false;

        var opacity = (int)Math.Round(Compat.Clamp(fillAlpha, 0, 1) * 255);
        var rgba = new byte[count * 4];
        var colours = components == 4 ? new CmykToRgbLut.Memo() : null;
        for (int i = 0, s = 0, o = 0; i < count; i++, s += components, o += 4)
        {
            switch (components)
            {
                case 1:
                    rgba[o] = rgba[o + 1] = rgba[o + 2] = src[s];
                    break;
                case 3:
                    rgba[o] = src[s]; rgba[o + 1] = src[s + 1]; rgba[o + 2] = src[s + 2];
                    break;
                default:
                    (rgba[o], rgba[o + 1], rgba[o + 2]) = colours!.Convert(src[s], src[s + 1], src[s + 2], src[s + 3]);
                    break;
            }
            rgba[o + 3] = (byte)(masked ? opacity * alpha![i] / 255 : opacity);
        }

        double scaleX = (double)dstW / srcW, scaleY = (double)dstH / srcH;
        DrawPictureOnCanvas(ctx, rgba, srcW, srcH,
            flipX ? -scaleX : scaleX, 0, 0, flipY ? -scaleY : scaleY,
            flipX ? dstX + dstW : dstX, flipY ? dstY + dstH : dstY,
            smooth: srcW > dstW || srcH > dstH, overprint ? OverprintBlend : ctx.CurrentBlendMode);
        return true;
    }

    /// <summary>The blend an overprinted image is drawn in: its ink multiplies what is under it,
    /// as <see cref="SetPixelOverprint"/> lays it.</summary>
    private const string OverprintBlend = "Multiply";

    /// <summary>
    /// Draws an image of red, green, blue and opacity samples on the surface under an image
    /// transform of the page: the image's unit square, its first row at the top, taken through
    /// the transform to pixels. Its opacity is the samples' own and the state's. The surface
    /// smooths it where it is drawn smaller than its pixels. False where the surface cannot
    /// draw it.
    /// </summary>
    private static bool TryDrawTransformedImageOnCanvas(RenderContext ctx, byte[] rgba, int srcW, int srcH, double[] ctm,
        double fillAlpha)
    {
        if (!CanvasDrawsImages(ctx) || srcW <= 0 || srcH <= 0 || rgba.Length < srcW * srcH * 4) return false;
        var opacity = (int)Math.Round(Compat.Clamp(fillAlpha, 0, 1) * 255);
        var picture = rgba;
        if (opacity < 255)
        {
            picture = (byte[])rgba.Clone();
            for (var o = 3; o < picture.Length; o += 4) picture[o] = (byte)(picture[o] * opacity / 255);
        }
        var (ta, tb, tc, td, te, tf) = ImageToDevice(ctx, ctm, srcW, srcH);
        DrawPictureOnCanvas(ctx, picture, srcW, srcH, ta, tb, tc, td, te, tf,
            smooth: Math.Abs(ta * td - tb * tc) < 1, ctx.CurrentBlendMode);
        return true;
    }

    /// <summary>
    /// The JPEG images a page draws that a drawing surface may decode itself, before the page is
    /// played onto it with <see cref="RenderPage(Page, ICanvasContext, int)"/>, and draw through
    /// <see cref="ICanvasContext.TryDrawEncodedImage"/>: each image of the page, and of the forms
    /// it draws at any depth, whose data is a JPEG of 8-bit grey or RGB samples with no mask, soft
    /// mask or decode array. Each comes once, as the bytes the surface is later handed.
    /// </summary>
    public IReadOnlyList<byte[]> PlainJpegImages(Page page)
    {
        if (page is null) throw new ArgumentNullException(nameof(page));
        var reader = page.Reader;
        var found = new List<byte[]>();
        var seen = new HashSet<PdfStream>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<PdfDictionary?>();
        pending.Push(ResolveInheritedPageResources(page.Dict, reader));
        while (pending.Count > 0)
        {
            foreach (var stream in ResolveAllXObjects(pending.Pop(), reader).Values)
            {
                if (!seen.Add(stream)) continue;
                if (stream.Dict.GetName("Subtype") == "Form") pending.Push(reader.ResolveDict(stream.Dict.Get("Resources")));
                else if (IsPlainJpeg(stream.Dict, reader) && EncodedJpeg(stream, reader) is { } jpeg) found.Add(jpeg);
            }
        }
        return found;
    }

    /// <summary>An image's data as the bytes of a JPEG, where they are one; null where they are not
    /// or cannot be read.</summary>
    private static byte[]? EncodedJpeg(PdfStream stream, PdfReader reader)
    {
        try
        {
            var data = reader.DecodeStream(stream);
            return data.Length > 2 && data[0] == 0xFF && data[1] == 0xD8 ? data : null;
        }
        catch
        {
            // Data that does not decode is drawn by the renderer, which leaves it out as it does.
            return null;
        }
    }

    /// <summary>Whether an image is a JPEG a surface may decode as it is: its last filter
    /// DCTDecode, 8-bit grey or RGB samples, no mask, soft mask or decode array.</summary>
    private static bool IsPlainJpeg(PdfDictionary dict, PdfReader reader)
    {
        if (dict.GetName("Subtype") != "Image" || dict.Get("ImageMask") is PdfBoolean { Value: true }
            || dict.Get("SMask") is not null || dict.Get("Mask") is not null || dict.Get("Decode") is not null)
            return false;
        if (dict.GetInt("BitsPerComponent") != 8) return false;
        var lastFilter = reader.Resolve(dict.Get("Filter")) switch
        {
            PdfName name => name.Value,
            PdfArray { Count: > 0 } filters => (reader.Resolve(filters[filters.Count - 1]) as PdfName)?.Value,
            _ => null,
        };
        if (lastFilter is not ("DCTDecode" or "DCT")) return false;
        var space = ResolveImageColorSpace(dict.Get("ColorSpace"), reader);
        return space.Palette is null && space.TintTransform is null && space.BaseName is "DeviceRGB" or "DeviceGray";
    }

    /// <summary>
    /// Draws a JPEG the surface decoded itself, where it holds it: a plain JPEG (see
    /// <see cref="IsPlainJpeg"/>) laid at full opacity, under the transform from its pixels to the
    /// page's. False where the surface holds no picture of it, or the image is not one it may
    /// draw; the renderer then decodes it.
    /// </summary>
    private static bool TryDrawDecodedJpegOnCanvas(RenderContext ctx, PdfDictionary dict, byte[] encoded, int width, int height,
        GraphicsState state, double a, double b, double c, double d, double e, double f, bool smooth)
    {
        if (!CanvasDrawsImages(ctx) || state.FillAlpha < 1 || encoded.Length < 3 || encoded[0] != 0xFF || encoded[1] != 0xD8
            || !IsPlainJpeg(dict, ctx.Reader))
            return false;
        FlushPending(ctx);
        var canvas = ctx.Target!.Canvas;
        canvas.SetTransform(a, b, c, d, e, f);
        if (!smooth) canvas.SetImageSmoothing(false);
        var blended = SetCanvasBlend(canvas, ctx.CurrentBlendMode);
        var drawn = canvas.TryDrawEncodedImage(encoded, width, height);
        if (blended) canvas.SetBlendMode(SourceOver);
        if (!smooth) canvas.SetImageSmoothing(true);
        canvas.SetTransform(1, 0, 0, 1, 0, 0);
        return drawn;
    }

    /// <summary>Draws an upright JPEG the surface decoded itself on the device rectangle this
    /// renderer would fill, mirrored as it would sample it; false where it is left to the renderer.</summary>
    private static bool TryDrawDecodedJpegOnCanvas(DrawImageState di)
    {
        double scaleX = (double)di.pw / di.imgW, scaleY = (double)di.ph / di.imgH;
        return TryDrawDecodedJpegOnCanvas(di.ctx, di.dict, di.decoded, di.imgW, di.imgH, di.state,
            di.flipX ? -scaleX : scaleX, 0, 0, di.flipY ? -scaleY : scaleY,
            di.flipX ? di.px + di.pw : di.px, di.flipY ? di.py + di.ph : di.py,
            smooth: di.imgW > di.pw || di.imgH > di.ph);
    }

    /// <summary>Draws a turned or skewed JPEG the surface decoded itself under the image's own
    /// transform; false where it is left to the renderer.</summary>
    private static bool TryDrawTransformedDecodedJpegOnCanvas(DrawImageState di)
    {
        var (ta, tb, tc, td, te, tf) = ImageToDevice(di.ctx, di.ctm, di.imgW, di.imgH);
        return TryDrawDecodedJpegOnCanvas(di.ctx, di.dict, di.decoded, di.imgW, di.imgH, di.state,
            ta, tb, tc, td, te, tf, smooth: Math.Abs(ta * td - tb * tc) < 1);
    }

    /// <summary>The transform from an image's pixels to the page's: pixel (i, j) of a w by h image
    /// is the point (i / w, 1 - j / h) of its unit square, taken through the image's transform.</summary>
    private static (double A, double B, double C, double D, double E, double F) ImageToDevice(RenderContext ctx, double[] ctm,
        int width, int height)
    {
        var s = ctx.Scale;
        double a = ctm[0], b = ctm[1], c = ctm[2], d = ctm[3], e = ctm[4], f = ctm[5];
        return (s * a / width, -s * b / width, -s * c / height, s * d / height,
            s * (c + e - ctx.MediaBox.LLX), ctx.PixelH - s * (d + f - ctx.MediaBox.LLY));
    }

    /// <summary>Draws a picture on the surface under a transform from its pixels to the page's,
    /// smoothed or not and in a blend mode, after what the pixel layer holds.</summary>
    private static void DrawPictureOnCanvas(RenderContext ctx, byte[] rgba, int width, int height,
        double a, double b, double c, double d, double e, double f, bool smooth, string? blendMode)
    {
        FlushPending(ctx);
        var canvas = ctx.Target!.Canvas;
        canvas.SetTransform(a, b, c, d, e, f);
        if (!smooth) canvas.SetImageSmoothing(false);
        var blended = SetCanvasBlend(canvas, blendMode);
        canvas.DrawPixels(rgba, width, height);
        if (blended) canvas.SetBlendMode(SourceOver);
        if (!smooth) canvas.SetImageSmoothing(true);
        canvas.SetTransform(1, 0, 0, 1, 0, 0);
    }
}
