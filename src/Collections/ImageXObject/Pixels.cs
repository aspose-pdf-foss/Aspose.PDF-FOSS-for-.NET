using System.Collections;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf;

public partial class ImageXObject
{
    /// <summary>
    /// Build a streaming pixel source (RGB getter) for the decoded image.
    /// Returns null for color spaces the simple converter doesn't handle.
    /// Decodes pixels on demand — never materialises the full RGB buffer,
    /// so it works for arbitrarily large images (1-bit scanned pages etc.).
    /// </summary>
    internal IO.PixelGetter? GetPixelSource()
    {
        var ps = new PixelSourceState();
        ps.bpc = BitsPerComponent;
        ps.w = Width;
        ps.decoded = _reader.DecodeStream(_stream);

        // JPEG 2000 (JPXDecode): decode the codestream to raw samples.
        if (IsJpeg2000 && IO.Filters.JpxDecoder.TryDecode(ps.decoded) is (var jp, var jw, var _, var jc))
        {
            // (palette indices under an /Indexed colour space read through the palette)
            if (jc == 1 && IndexedToRgb(jp) is { } looked) (jp, jc) = (looked, 3);
            return (int x, int y) =>
            {
                int o = (y * jw + x) * jc;
                if (o < 0 || o >= jp.Length) return (0, 0, 0);
                return jc >= 3 ? (jp[o], jp[o + 1], jp[o + 2]) : (jp[o], jp[o], jp[o]);
            };
        }

        // JPEG (DCTDecode): DecodeStream leaves the codestream encoded, so decode it
        // here. JpegDecoder converts CMYK/YCCK to RGB and reports 3 components, so the
        // getter handles grayscale (1) and colour (3) uniformly. On a decode failure,
        // fall through rather than feeding codestream bytes to the getter.
        if (IsJpeg)
        {
            try
            {
                var (pj, pjw, _, pjc) = IO.Filters.JpegDecoder.Decode(ps.decoded);
                return (int x, int y) =>
                {
                    int o = (y * pjw + x) * pjc;
                    if (o < 0 || o + pjc > pj.Length) return (0, 0, 0);
                    return pjc >= 3 ? (pj[o], pj[o + 1], pj[o + 2]) : (pj[o], pj[o], pj[o]);
                };
            }
            catch { return null; }
        }

        (ps.indexedPalette, var paletteSize) = ResolveIndexedPalette();
        if (IndexedSource(ps, paletteSize) is { } indexed) return indexed;

        // Samples the plain getters cannot read (see ExportSamples) are read to 8-bit first.
        if (!IsOneBitGray && ExportSamples(ps.decoded, ps.w, Height, ps.bpc) is var (samples, channels))
        {
            return (int x, int y) =>
            {
                var o = ((long)y * ps.w + x) * channels;
                if (o < 0 || o + channels > samples.Length) return (0, 0, 0);
                return channels == 3 ? (samples[o], samples[o + 1], samples[o + 2]) : (samples[o], samples[o], samples[o]);
            };
        }

        if (OneBitSource(ps) is { } oneBit) return oneBit;

        return ComponentSource(ps);
    }

    /// <summary>Convert this image's samples to grayscale (DeviceGray, 8 bpc) in place,
    /// using the on-demand RGB pixel decoder. A no-op for image masks, already-gray
    /// images, JPEG (DCT) samples, or colour spaces the decoder can't read.</summary>
    internal void ConvertToGrayscale()
    {
        if (_stream.Dict.Get("ImageMask") is PdfBoolean { Value: true }) return;
        var cs = ResolveColorSpace();
        if (cs is "DeviceGray" or "CalGray") return;
        int w = Width, h = Height;
        if (w <= 0 || h <= 0) return;

        byte[] gray;
        if (IsJpeg)
        {
            // DCT samples aren't readable through the pixel source — decode the JPEG.
            try
            {
                var (px, jw, jh, comps) = IO.Filters.JpegDecoder.Decode(GetRawData());
                gray = new byte[(long)jw * jh];
                for (long i = 0; i < (long)jw * jh; i++)
                {
                    long src = i * comps;
                    if (src + comps > px.Length) { gray[i] = 0; continue; }
                    gray[i] = comps >= 3
                        ? (byte)(0.299 * px[src] + 0.587 * px[src + 1] + 0.114 * px[src + 2] + 0.5)
                        : px[src];
                }
                w = jw; h = jh;
            }
            catch { return; }
        }
        else
        {
            var getter = GetPixelSource();
            if (getter is null) return;
            gray = new byte[(long)w * h];
            long o = 0;
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var (r, g, b) = getter(x, y);
                    gray[o++] = (byte)(0.299 * r + 0.587 * g + 0.114 * b + 0.5);
                }
        }

        _stream.Dict.Remove("Filter");
        _stream.Dict.Remove("DecodeParms");
        _stream.Dict.Remove("Decode");
        _stream.Dict.Set("ColorSpace", new PdfName("DeviceGray"));
        _stream.Dict.Set("BitsPerComponent", new PdfInteger(8));
        _stream.Dict.Set("Width", new PdfInteger(w));
        _stream.Dict.Set("Height", new PdfInteger(h));
        _stream.Dict.Set("Length", new PdfInteger(gray.Length));
        _stream.ReplaceData(gray);
    }

    /// <summary>
    /// Export the image as PNG bytes.
    /// Works for all image types (JPEG, Flate, CCITT, etc.).
    /// </summary>
    public byte[] ToPng() => ToPng(IO.Filters.DeflateLevel.Fast);

    /// <summary><see cref="ToPng()"/> with the deflate level chosen by the caller: a PNG that
    /// only carries pixels to a decoder in the same process is stored, not deflated.</summary>
    internal byte[] ToPng(IO.Filters.DeflateLevel level)
    {
        var decoded = _reader.DecodeStream(_stream);
        var w = Width;
        var h = Height;
        var bpc = BitsPerComponent;

        // JPEG 2000 (JPXDecode): decode the codestream to raw samples.
        // Its mask - a soft mask, or a stencil such as the JBIG2 text layer a scan's colour plane is drawn
        // through - is its transparency, as for every other codec: without it the plane fills its whole box.
        if (IsJpeg2000 && IO.Filters.JpxDecoder.TryDecode(decoded) is (var jp, var jw, var jh, var jc))
        {
            // (one component under an /Indexed colour space holds palette indices, not grey levels: each is looked up in
            // the palette, as the renderers do - a map's zones, drawn in a handful of colours, came out black)
            if (jc == 1 && IndexedToRgb(jp) is { } looked) (jp, jc) = (looked, 3);
            var jpxComponents = jc >= 3 ? 3 : 1;
            if (MaskAlpha(jw, jh) is { } jpxMask)
            {
                var (withAlpha, alphaColorType) = InterleaveAlpha(jp, jpxMask, jw, jh, jpxComponents);
                return IO.PngEncoder.Encode(withAlpha, jw, jh, alphaColorType, 8, level);
            }
            return IO.PngEncoder.Encode(jp, jw, jh, jpxComponents == 3 ? 2 : 0, 8, level);
        }

        // JPEG (DCTDecode): DecodeStream leaves the codestream encoded; decode it to
        // RGB/gray samples (JpegDecoder converts CMYK/YCCK to RGB and reports 3
        // components) rather than feeding the codestream bytes to the PNG encoder.
        if (IsJpeg)
        {
            try
            {
                var (pj, pjw, pjh, pjc) = IO.Filters.JpegDecoder.Decode(decoded);
                var jpegComponents = pjc >= 3 ? 3 : 1;
                // A one-plate JPEG in a spot colour holds its tint plate, not grey: it is read through the space as
                // raw samples are below - written as it was, a spot photo came out as its own negative.
                if (pjc == 1 && ExportSamples(pj, pjw, pjh, EightBits) is var (spotSamples, spotChannels))
                {
                    pj = spotSamples;
                    jpegComponents = spotChannels;
                }
                // A soft mask is the picture's transparency whatever its codec: a masked logo
                // exported without it is the opaque rectangle of its colour.
                if (MaskAlpha(pjw, pjh) is { } jpegMask)
                {
                    var (withAlpha, alphaColorType) = InterleaveAlpha(pj, jpegMask, pjw, pjh, jpegComponents);
                    return IO.PngEncoder.Encode(withAlpha, pjw, pjh, alphaColorType, 8, level);
                }
                return IO.PngEncoder.Encode(pj, pjw, pjh, jpegComponents == 3 ? 2 : 0, 8, level);
            }
            catch { /* fall through to the raw-sample path below */ }
        }

        (var indexedPalette, var paletteSize) = ResolveIndexedPalette();
        if (indexedPalette is not null)
        {
            var rgb = new byte[w * h * 3];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var idx = ReadPackedIndex(decoded, x, y, w, bpc);
                    if (idx >= paletteSize) idx = paletteSize - 1;
                    var src = idx * 3;
                    var dst = (y * w + x) * 3;
                    rgb[dst] = indexedPalette[src];
                    rgb[dst + 1] = indexedPalette[src + 1];
                    rgb[dst + 2] = indexedPalette[src + 2];
                }
            // (its soft mask is its alpha, as an RGB image's is below: what it masks out shows the page under it)
            if (MaskAlpha(w, h) is { } mask)
            {
                var (withAlpha, alphaColorType) = InterleaveAlpha(rgb, mask, w, h, 3);
                return IO.PngEncoder.Encode(withAlpha, w, h, alphaColorType, 8, level);
            }
            return IO.PngEncoder.Encode(rgb, w, h, colorType: 2, bitDepth: 8, level: level);
        }

        // Samples the plain copies below cannot take - sub-byte or 16-bit components, a /Decode
        // remap, an ICC CMYK, spot or Lab space - are read to 8-bit grey or RGB first: passed on
        // as they are, a 4-bit RGB image became a PNG of filter bytes only and a spot image its
        // raw tint plate.
        if (!IsOneBitGray && ExportSamples(decoded, w, h, bpc) is var (samples, channels))
        {
            if (MaskAlpha(w, h) is { } exportAlpha)
            {
                var (withAlpha, alphaColorType) = InterleaveAlpha(samples, exportAlpha, w, h, channels);
                return IO.PngEncoder.Encode(withAlpha, w, h, alphaColorType, 8, level);
            }
            return IO.PngEncoder.Encode(samples, w, h, channels == 3 ? 2 : 0, 8, level);
        }

        if (bpc == 1)
        {
            // 1-bit image (CCITT, JBIG2, etc.)
            return IO.PngEncoder.Encode1Bit(decoded, w, h, BlackIs1(), level);
        }

        var components = ComponentCount;
        var colorType = components switch
        {
            1 => 0, // Grayscale
            3 => 2, // RGB
            4 => 6, // RGBA (treat CMYK as RGBA for now — simple inversion)
            _ => 2,
        };

        // Handle CMYK → RGB conversion
        if (components == 4 && ColorSpace is "DeviceCMYK")
        {
            decoded = CmykToRgb(decoded, w, h);
            colorType = 2; // RGB
        }

        // A soft mask (PDF 32000 §11.6.5.3) carries per-pixel opacity. PNG can
        // represent it as an alpha channel, so composite it into an RGBA/gray+alpha
        // image (JPEG output, which cannot, still drops it). Only the gray (0) and
        // RGB (2) raster paths are promoted; other paths already return above.
        var bd = bpc > 8 ? 8 : bpc;
        byte[]? alpha = null;
        if (bd == 8 && colorType is 0 or 2 &&
            ((alpha = MaskAlpha(w, h)) is not null
             || (alpha = TryBuildColorKeyAlpha(decoded, w, h, colorType == 2 ? 3 : 1)) is not null))
        {
            var (withAlpha, alphaColorType) = InterleaveAlpha(decoded, alpha, w, h, colorType == 2 ? 3 : 1);
            return IO.PngEncoder.Encode(withAlpha, w, h, alphaColorType, 8, level);
        }

        return IO.PngEncoder.Encode(decoded, w, h, colorType, bd, level);
    }

    /// <summary>Build a per-pixel alpha plane from a colour-key /Mask array
    /// (PDF 32000 §8.9.6.4): a pixel whose every component falls inside its
    /// [min,max] range is fully transparent. The common producer shape is
    /// /Mask [255 255 255 255 255 255] — white knocked out — for annotation
    /// overlays drawn on a white ground.</summary>
    private byte[]? TryBuildColorKeyAlpha(byte[] decoded, int w, int h, int components)
    {
        byte[] alpha;
        if (_reader.Resolve(_stream.Dict.Get("Mask")) is not PdfArray maskArr
            || maskArr.Count != components * 2)
            return null;
        var lo = new int[components];
        var hi = new int[components];
        for (var c = 0; c < components; c++)
        {
            lo[c] = _reader.Resolve(maskArr[c * 2]) is PdfInteger l ? (int)l.Value : 0;
            hi[c] = _reader.Resolve(maskArr[c * 2 + 1]) is PdfInteger u ? (int)u.Value : 0;
        }
        if (decoded.Length < w * h * components) return null;
        alpha = new byte[w * h];
        for (var i = 0; i < w * h; i++)
        {
            var masked = true;
            for (var c = 0; c < components; c++)
            {
                int v = decoded[i * components + c];
                if (v < lo[c] || v > hi[c]) { masked = false; break; }
            }
            alpha[i] = masked ? (byte)0 : (byte)255;
        }
        return alpha;
    }

    /// <summary>Decode the image's /SMask soft mask into a per-pixel alpha plane
    /// resampled to this image's dimensions (0=transparent, 255=opaque).</summary>
    private byte[]? TryBuildSoftMaskAlpha(int w, int h)
    {
        byte[] alpha;
        (var raw, var mw, var mh) = Devices.SoftwarePageRenderer.ResolveSMaskAlpha(_stream.Dict.Get("SMask"), _reader);
        if (raw is null || mw <= 0 || mh <= 0) return null;

        if (mw == w && mh == h)
        {
            alpha = raw;
            return alpha;
        }
        // Nearest-neighbour resample the mask onto the base-image grid.
        var scaled = new byte[w * h];
        for (var y = 0; y < h; y++)
        {
            var sy = mh == h ? y : (int)((long)y * mh / h);
            if (sy >= mh) sy = mh - 1;
            for (var x = 0; x < w; x++)
            {
                var sx = mw == w ? x : (int)((long)x * mw / w);
                if (sx >= mw) sx = mw - 1;
                scaled[y * w + x] = raw[sy * mw + sx];
            }
        }
        alpha = scaled;
        return alpha;
    }

    // A 1-bit grey image: the bilevel paths read it, honouring /Decode.
    private bool IsOneBitGray => BitsPerComponent == 1 && ComponentCount == 1;

    private static byte[] CmykToRgb(byte[] cmyk, int width, int height)
    {
        // The renderers' CMYK conversion, so a saved image keeps the colours its page shows
        // rather than the plain (1-C)(1-K), which cast greys and skin tones.
        var rgb = new byte[width * height * 3];
        var pixelCount = width * height;
        var colours = new Devices.CmykToRgbLut.Memo();
        for (var i = 0; i < pixelCount; i++)
        {
            var srcIdx = i * 4;
            if (srcIdx + 3 >= cmyk.Length) break;

            var (r, g, b) = colours.Convert(cmyk[srcIdx], cmyk[srcIdx + 1], cmyk[srcIdx + 2], cmyk[srcIdx + 3]);
            var dstIdx = i * 3;
            rgb[dstIdx] = r;
            rgb[dstIdx + 1] = g;
            rgb[dstIdx + 2] = b;
        }
        return rgb;
    }

    private string? ResolveColorSpace()
    {
        var csObj = _reader.Resolve(_stream.Dict.Get("ColorSpace"));
        return csObj switch
        {
            PdfName n => n.Value,
            PdfArray a when a.Count > 0 && a[0] is PdfName n2 => n2.Value,
            _ => null
        };
    }

    /// <summary>
    /// Resolve an Indexed colorspace to a flat 256*3 RGB palette, or null when
    /// the colorspace isn't Indexed (or the palette can't be parsed).
    /// PDF 32000 §8.6.6.3 — `[/Indexed base hival lookup]` where lookup is
    /// either a string or a stream containing (hival+1)*N base-component bytes.
    /// Indexed-of-DeviceRGB / DeviceGray are mapped here; CMYK / ICC bases
    /// produce a best-effort RGB palette by replicating gray or treating CMYK
    /// as RGBA-like inversion.
    /// </summary>
    /// <summary>One-byte samples of an image under an /Indexed colour space, each looked up in its palette (an index past
    /// the palette's end reads its last entry); null for an image under any other colour space.</summary>
    private byte[]? IndexedToRgb(byte[] indices)
    {
        var (palette, size) = ResolveIndexedPalette();
        if (palette is null || size <= 0) return null;
        var rgb = new byte[indices.Length * 3];
        for (var i = 0; i < indices.Length; i++)
        {
            var src = Math.Min(indices[i], size - 1) * 3;
            (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]) = (palette[src], palette[src + 1], palette[src + 2]);
        }
        return rgb;
    }

    private (byte[]? result, int paletteSize) ResolveIndexedPalette()
    {
        int paletteSize = default;
        paletteSize = 0;
        var csObj = _reader.Resolve(_stream.Dict.Get("ColorSpace"));
        if (csObj is not PdfArray arr || arr.Count < 4) return (null, paletteSize);
        if (arr[0] is not PdfName name || name.Value != "Indexed") return (null, paletteSize);

        var hival = arr[2] is PdfInteger hi ? (int)hi.Value : 255;
        paletteSize = hival + 1;

        // Shared resolver: bakes a /Separation or single-colorant /DeviceN base's
        // tint palette to RGB and reports the per-entry component count for the
        // device bases (an indexed-of-DeviceN palette is 1 byte per entry, not 3).
        var info = Devices.SoftwarePageRenderer.ResolveImageColorSpace(arr, _reader);
        var lookup = info.Palette;
        if (lookup is null) return (null, paletteSize);
        var baseComps = info.PaletteComponents;

        var rgb = new byte[paletteSize * 3];
        for (var i = 0; i < paletteSize; i++)
        {
            var src = i * baseComps;
            if (src >= lookup.Length) break;
            byte r, g, b;
            if (baseComps == 1)
            {
                r = g = b = lookup[src];
            }
            else if (baseComps == 4)
            {
                // CMYK → RGB, as the renderers convert it
                (r, g, b) = Devices.CmykToRgbLut.ConvertBytes(lookup[src], lookup[src + 1], lookup[src + 2],
                    src + 3 < lookup.Length ? lookup[src + 3] : (byte)0);
            }
            else // 3
            {
                r = lookup[src];
                g = src + 1 < lookup.Length ? lookup[src + 1] : (byte)0;
                b = src + 2 < lookup.Length ? lookup[src + 2] : (byte)0;
            }
            var dst = i * 3;
            rgb[dst] = r;
            rgb[dst + 1] = g;
            rgb[dst + 2] = b;
        }
        return (rgb, paletteSize);
    }

    /// <summary>
    /// Read a pixel-index value from a packed 1/2/4/8-bpc buffer; returns 0
    /// when the index is past the end. Big-endian MSB-first bit packing as
    /// PDF 32000 specifies for image XObjects.
    /// </summary>
    private static int ReadPackedIndex(byte[] data, int x, int y, int width, int bpc)
    {
        var bitsPerRow = ((width * bpc + 7) / 8) * 8;
        var bitPos = (long)y * bitsPerRow + x * bpc;
        var byteIdx = (int)(bitPos / 8);
        if (byteIdx >= data.Length) return 0;
        var bitInByte = (int)(bitPos % 8);
        // For bpc ≤ 8, the index fits in a single byte read.
        var b = data[byteIdx];
        var shift = 8 - bitInByte - bpc;
        var mask = (1 << bpc) - 1;
        return (b >> shift) & mask;
    }

    private int DetermineComponentsFromICC()
    {
        var csObj = _reader.Resolve(_stream.Dict.Get("ColorSpace"));
        if (csObj is PdfArray a && a.Count >= 2 && a[0] is PdfName n && n.Value == "ICCBased")
        {
            var iccStream = _reader.ResolveStream(a[1]);
            if (iccStream is not null)
            {
                return (int)iccStream.Dict.GetInt("N", 3);
            }
        }
        return 3; // default to RGB
    }
}
