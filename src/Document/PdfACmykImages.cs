using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Optimization;

namespace Aspose.Pdf;

public sealed partial class Document
{
    private const int CmykComponentCount = 4, RgbComponentCount = 3, ByteDepth = 8;

    /// <summary>An image stored in DeviceCMYK, in a file the conversion gives an RGB output intent, is stored in
    /// DeviceRGB instead: a device colour space must be the one the output intent's profile describes (ISO
    /// 19005-1 clause 6.2.3, parts 2 and 3: 6.2.4.3), and an RGB profile describes no CMYK. The samples go
    /// through the conversion a CMYK fill takes when the page is drawn, so the picture looks as it did. A JPEG
    /// is decoded as the renderer decodes it; any other image is taken at eight bits a component. An image
    /// that cannot be read stays as the file has it.</summary>
    private void StoreCmykImageAsRgb(PdfStream image, int objectNumber, PdfAConvertState pa)
    {
        var dict = image.Dict;
        if (_reader.Resolve(dict.Get("ColorSpace")) is not PdfName { Value: "DeviceCMYK" } || dict.GetBool("ImageMask")) return;
        int width = (int)dict.GetInt("Width", 0), height = (int)dict.GetInt("Height", 0);
        if (width <= 0 || height <= 0) return;
        byte[]? rgb;
        try
        {
            rgb = dict.GetName("Filter") == "DCTDecode"
                ? JpegAsRgb(image, width, height)
                : CmykSamplesAsRgb(image, width, height);
        }
        catch { return; /* undecodable: left as the file has it */ }
        if (rgb is null) return;

        var data = IO.Filters.ManagedDeflater.DeflateSamples(rgb);
        dict.Set("ColorSpace", new PdfName("DeviceRGB"));
        dict.Set("BitsPerComponent", new PdfInteger(ByteDepth));
        dict.Set("Filter", new PdfName("FlateDecode"));
        dict.Remove("DecodeParms");
        dict.Remove("Decode");
        dict.Set("Length", new PdfInteger(data.Length));
        image.ReplaceData(data);
        pa.options.ConversionLog.Add(new PdfAViolation
        {
            Rule = "DeviceCmykImage",
            Clause = pa.part == "1" ? "6.2.3" : "6.2.4.3",
            ObjectId = objectNumber > 0 ? objectNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            Description = "DeviceCMYK image under an RGB output intent - stored in DeviceRGB.",
        });
    }

    /// <summary>True when the file's PDF/A output intent is described by a profile of three components.</summary>
    private bool PdfAOutputIntentIsRgb()
    {
        if (_reader.Resolve(_reader.Catalog.Get("OutputIntents")) is not PdfArray intents) return false;
        foreach (var item in intents)
            if (_reader.ResolveDict(item) is { } intent && intent.GetName("S") == "GTS_PDFA1")
                return _reader.ResolveStream(intent.Get("DestOutputProfile"))?.Dict.GetInt("N", 0) == RgbComponentCount;
        return false;
    }

    private static byte[]? JpegAsRgb(PdfStream image, int width, int height)
    {
        var (pixels, jpegWidth, jpegHeight, components) =
            IO.Filters.JpegDecoder.Decode(image.RawData, SoftwarePageRenderer.CmykDecodeInverts(image.Dict));
        return jpegWidth == width && jpegHeight == height && components == RgbComponentCount ? pixels : null;
    }

    private byte[]? CmykSamplesAsRgb(PdfStream image, int width, int height)
    {
        if (image.Dict.GetInt("BitsPerComponent", ByteDepth) != ByteDepth) return null;
        var samples = _reader.DecodeStream(image);
        if (samples.Length < width * height * CmykComponentCount) return null;
        var inverted = SoftwarePageRenderer.CmykDecodeInverts(image.Dict);
        var rgb = new byte[width * height * RgbComponentCount];
        var colours = new CmykToRgbLut.Memo();
        for (int pixel = 0, from = 0, to = 0; pixel < width * height; pixel++, from += CmykComponentCount, to += RgbComponentCount)
        {
            byte Ink(int at) => inverted ? (byte)(byte.MaxValue - samples[from + at]) : samples[from + at];
            (rgb[to], rgb[to + 1], rgb[to + 2]) = colours.Convert(Ink(0), Ink(1), Ink(2), Ink(3));
        }
        return rgb;
    }
}
