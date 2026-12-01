using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;

namespace Aspose.Pdf;

public partial class ImageXObject
{
    private const int RgbChannels = 3;

    /// <summary>
    /// Restate this image's samples in process inks, in place: 8-bit DeviceCMYK, each pixel
    /// the inks of the colour it showed. A picture that was packed as a JPEG (or JPEG 2000)
    /// is packed as a JPEG again; any other is deflated. A colour-key mask, which names RGB
    /// sample values, becomes the stencil those values cut. False when the samples cannot be read.
    /// </summary>
    internal bool ConvertToProcessInks(ProcessInks inks)
    {
        int w = Width, h = Height;
        if (w <= 0 || h <= 0) return false;
        byte[]? sourceJpeg = null;
        var picture = IsJpeg || IsJpeg2000;
        byte[]? rgb;
        if (IsJpeg)
        {
            try
            {
                sourceJpeg = JpegCodestream;
                var (px, jw, jh, comps) = IO.Filters.JpegDecoder.Decode(sourceJpeg);
                w = jw; h = jh;
                rgb = comps == RgbChannels ? px : Spread(px, (long)w * h, comps);
            }
            catch { return false; }
            if (HasInvertingDecode()) for (var i = 0; i < rgb.Length; i++) rgb[i] = (byte)(MaxByte - rgb[i]);
        }
        else
        {
            rgb = RgbSamples(w, h);
        }
        if (rgb is null) return false;

        var dict = _stream.Dict;
        if (_reader.Resolve(dict.Get("Mask")) is PdfArray key)
        {
            if (ColourKeyStencil(key, rgb, w, h) is { } stencil) dict.Set("Mask", stencil);
            else dict.Remove("Mask");
        }
        var cmyk = inks.ConvertRaster(rgb, w * h);
        var data = picture ? IO.JpegEncoderImpl.EncodeInks(cmyk, w, h, sourceJpeg) : IO.Filters.ManagedDeflater.DeflateSamples(cmyk);
        dict.Set("Filter", new PdfName(picture ? "DCTDecode" : "FlateDecode"));
        dict.Remove("DecodeParms");
        dict.Remove("Decode");
        dict.Set("ColorSpace", new PdfName("DeviceCMYK"));
        dict.Set("BitsPerComponent", new PdfInteger(EightBits));
        dict.Set("Width", new PdfInteger(w));
        dict.Set("Height", new PdfInteger(h));
        dict.Set("Length", new PdfInteger(data.Length));
        _stream.ReplaceData(data);
        return true;
    }

    /// <summary>Every pixel as three bytes through the pixel source; null when it reads none.</summary>
    internal byte[]? RgbSamples(int w, int h)
    {
        IO.PixelGetter? getter;
        try { getter = GetPixelSource(); }
        catch { return null; }
        if (getter is null) return null;
        var rgb = new byte[(long)w * h * RgbChannels];
        var o = 0;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var (r, g, b) = getter(x, y);
                rgb[o++] = r; rgb[o++] = g; rgb[o++] = b;
            }
        return rgb;
    }

    /// <summary>Samples of fewer than three channels spread over red, green and blue.</summary>
    private static byte[] Spread(byte[] samples, long pixels, int channels)
    {
        var rgb = new byte[pixels * RgbChannels];
        for (long p = 0; p < pixels && p * channels < samples.Length; p++)
            rgb[p * RgbChannels] = rgb[p * RgbChannels + 1] = rgb[p * RgbChannels + 2] = samples[p * channels];
        return rgb;
    }

    /// <summary>True when /Decode turns every channel round (<c>[1 0 1 0 1 0]</c>).</summary>
    private bool HasInvertingDecode() =>
        _reader.Resolve(_stream.Dict.Get("Decode")) is PdfArray { Count: >= 2 } decode
        && Functions.PdfArrayHelper.GetDouble(decode, 0) > Functions.PdfArrayHelper.GetDouble(decode, 1);

    /// <summary>The one-bit stencil a colour-key mask (<c>[min1 max1 min2 max2 min3 max3]</c>
    /// over 8-bit RGB samples) cuts: a set bit where every channel falls in its range. Null
    /// when the key is of another shape or masks nothing.</summary>
    private static PdfStream? ColourKeyStencil(PdfArray key, byte[] rgb, int w, int h)
    {
        if (key.Count != 2 * RgbChannels) return null;
        var range = Functions.PdfArrayHelper.ToDoubleArray(key);
        var rowBytes = (w + 7) / 8;
        var bits = new byte[rowBytes * h];
        var any = false;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var at = (y * w + x) * RgbChannels;
                var masked = true;
                for (var c = 0; c < RgbChannels && masked; c++)
                    masked = rgb[at + c] >= range[2 * c] && rgb[at + c] <= range[2 * c + 1];
                if (!masked) continue;
                any = true;
                bits[y * rowBytes + x / 8] |= (byte)(0x80 >> (x % 8));
            }
        if (!any) return null;
        var stencil = new PdfDictionary();
        stencil.Set("Type", new PdfName("XObject"));
        stencil.Set("Subtype", new PdfName("Image"));
        stencil.Set("Width", new PdfInteger(w));
        stencil.Set("Height", new PdfInteger(h));
        stencil.Set("ImageMask", PdfBoolean.True);
        stencil.Set("BitsPerComponent", new PdfInteger(1));
        return new PdfStream(stencil, bits);
    }
}
