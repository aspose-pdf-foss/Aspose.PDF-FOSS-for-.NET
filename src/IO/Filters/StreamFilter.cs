using Aspose.Pdf.Core;

namespace Aspose.Pdf.IO.Filters;

/// <summary>
/// Dispatches PDF stream decoding to the appropriate filter implementation
/// based on the /Filter entry in the stream dictionary (PDF 32000 §7.4.1).
/// Supports filter pipelines (arrays of filters applied in sequence).
/// </summary>
internal static class StreamFilter
{
    public static byte[] Decode(byte[] data, PdfDictionary streamDict)
    {
        var filterObj = streamDict.Get("Filter");
        if (filterObj is null)
            return data;

        var decodeParms = streamDict.Get("DecodeParms");

        if (filterObj is PdfName singleFilter)
        {
            var parms = decodeParms as PdfDictionary;
            return ApplyFilter(data, singleFilter.Value, parms);
        }

        if (filterObj is PdfArray filterArray)
        {
            var parmsArray = decodeParms as PdfArray;
            var result = data;
            for (var i = 0; i < filterArray.Count; i++)
            {
                var name = ((PdfName)filterArray[i]).Value;
                var parms = parmsArray is not null && i < parmsArray.Count
                    ? parmsArray[i] as PdfDictionary
                    : null;
                result = ApplyFilter(result, name, parms);
            }
            return result;
        }

        return data;
    }

    /// <summary>Decode at most <paramref name="maxBytes"/> of the stream's leading content, taking from
    /// each filter of the pipeline no more than the next one needs, so a huge payload - one deflated
    /// twice, say - isn't materialised when a caller only needs to sniff its header.</summary>
    public static byte[] DecodePrefix(byte[] data, PdfDictionary streamDict, int maxBytes)
    {
        if (maxBytes <= 0) return System.Array.Empty<byte>();

        var filterObj = streamDict.Get("Filter");
        if (filterObj is null)
            return data.Length <= maxBytes ? data : data[..maxBytes];

        var parms = streamDict.Get("DecodeParms");
        var filters = filterObj switch
        {
            PdfName name => [(name.Value, parms as PdfDictionary)],
            PdfArray names => names.Select((name, i) => (((PdfName)name).Value,
                parms is PdfArray list && i < list.Count ? list[i] as PdfDictionary : null)).ToList(),
            _ => new List<(string, PdfDictionary?)>(),
        };
        return PrefixThrough(data, filters, filters.Count, maxBytes);
    }

    private const int FirstPrefixInput = 4096;
    private const int PrefixInputGrowth = 4;

    /// <summary>The first <paramref name="maxBytes"/> bytes the leading <paramref name="count"/> filters make of
    /// <paramref name="data"/>. The last of them is given the start of what comes before it, and more of it only
    /// while that yields too little.</summary>
    private static byte[] PrefixThrough(byte[] data, List<(string Name, PdfDictionary? Parms)> filters, int count, int maxBytes)
    {
        if (count == 0) return Head(data, maxBytes);
        var (name, parms) = filters[count - 1];
        for (var size = FirstPrefixInput; ; size = size > int.MaxValue / PrefixInputGrowth ? int.MaxValue : size * PrefixInputGrowth)
        {
            var input = DecodesFromItsStart(name) ? PrefixThrough(data, filters, count - 1, size) : PrefixThrough(data, filters, count - 1, int.MaxValue);
            var whole = input.Length < size || size == int.MaxValue || !DecodesFromItsStart(name);
            var output = name is "FlateDecode" or "Fl"
                ? FlateDecodeFilter.DecodePrefix(input, parms, maxBytes)
                : Head(ApplyFilter(input, name, parms), maxBytes);
            if (whole || output.Length >= maxBytes) return output;
        }
    }

    /// <summary>Whether the filter makes the start of its output out of the start of its input: true of the
    /// general-purpose ones, not of an image codec, which reads its data as one whole.</summary>
    private static bool DecodesFromItsStart(string filterName) => filterName is "FlateDecode" or "Fl"
        or "LZWDecode" or "LZW" or "RunLengthDecode" or "RL" or "ASCII85Decode" or "A85" or "ASCIIHexDecode" or "AHx"
        or "Crypt";

    private static byte[] Head(byte[] data, int maxBytes) => data.Length <= maxBytes ? data : data[..maxBytes];

    private static byte[] ApplyFilter(byte[] data, string filterName, PdfDictionary? parms)
    {
        return filterName switch
        {
            "FlateDecode" or "Fl" => FlateDecodeFilter.Decode(data, parms),
            "ASCII85Decode" or "A85" => Ascii85DecodeFilter.Decode(data),
            "ASCIIHexDecode" or "AHx" => AsciiHexDecodeFilter.Decode(data),
            "LZWDecode" or "LZW" => LzwDecodeFilter.Decode(data, parms),
            "RunLengthDecode" or "RL" => RunLengthDecodeFilter.Decode(data),
            "CCITTFaxDecode" or "CCF" => CcittFaxDecodeFilter.Decode(data, parms),
            // Pass-through filters: data is already in the target format
            // JPEG images are stored as complete JFIF byte streams
            "DCTDecode" or "DCT" => data,
            // JPEG2000 images are stored as complete JP2 codestreams
            "JPXDecode" or "JPX" => data,
            "JBIG2Decode" => DecodeJbig2(data, parms),
            "BrotliDecode" => DecodeBrotli(data, parms),
            // Crypt filter: Identity means no encryption; actual decryption is
            // handled by PdfReader before filter pipeline runs
            "Crypt" => data,
            _ => data, // Unknown filters: pass through rather than throw
        };
    }

    /// <summary>
    /// BrotliDecode (an ISO 32000-2 extension): the managed decoder, with the stream named by /D
    /// in the parameters as a dictionary the data may reach back into. Data that does not decode
    /// passes through, as for the other codecs.
    /// </summary>
    private static byte[] DecodeBrotli(byte[] data, PdfDictionary? parms)
    {
        try
        {
            var options = new Brotli.BrotliDecoder.Options();
            if (parms?.Get("D") is PdfStream dictionary) options.Dictionary.Add(Decode(dictionary.RawData, dictionary.Dict));
            return Brotli.BrotliDecoder.Decode(data, options);
        }
        catch (Brotli.BrotliDecodeException)
        {
            return data;
        }
    }

    private static byte[] DecodeJbig2(byte[] data, PdfDictionary? parms)
    {
        try
        {
            byte[]? globals = null;
            if (parms is not null)
            {
                var globalsStream = parms.Get("JBIG2Globals");
                if (globalsStream is PdfStream gs)
                {
                    // Globals may themselves be compressed
                    globals = Decode(gs.RawData, gs.Dict);
                }
            }
            var bits = Jbig2Decoder.Decode(data, globals);
            // JBIG2 uses 1 = black, the opposite of the 1-bit DeviceGray convention the
            // image model assumes (0 = black). Invert so the decoded samples render with
            // the right polarity (PDF 32000 §7.4.7); otherwise a scan comes out inverted.
            for (var i = 0; i < bits.Length; i++) bits[i] = (byte)~bits[i];
            return bits;
        }
        catch
        {
            return data; // fallback to pass-through on decode failure
        }
    }
}
