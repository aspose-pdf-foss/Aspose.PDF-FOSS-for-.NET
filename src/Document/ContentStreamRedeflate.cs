using Aspose.Pdf.Core;
using Aspose.Pdf.IO.Filters;

namespace Aspose.Pdf;

public sealed partial class Document
{
    /// <summary>The length of the checksum a zlib stream closes with.</summary>
    private const int ZlibChecksumLength = 4;

    /// <summary>The share of its stored length a stream has to get under at the deflater's fastest setting for
    /// the slow, best one to be spent on it: a stream that fast greedy matching already makes a twentieth smaller
    /// was deflated weakly, while one this library or an equal wrote comes out larger and is passed by at the
    /// cost of that quick look.</summary>
    private const double WeakDeflateShare = 0.95;

    /// <summary>
    /// Deflates again the content streams - of pages, of form XObjects and of tiling patterns - that the program
    /// which wrote them deflated more weakly than this library does, and keeps each result that is smaller. A
    /// document that is one long content stream, deflated by a writer without lazy matching, lost nothing in an
    /// optimization before: a stream that already said FlateDecode was never looked at again.
    /// </summary>
    /// <remarks>
    /// Only a stream under FlateDecode alone and without decode parameters is touched, and only when what it
    /// inflates to carries the checksum the stream closes with: data a damaged stream gave up part of is left as it
    /// is stored, for a reader that may do better with it.
    /// </remarks>
    private void RedeflateContentStreams()
    {
        var pageContents = PageContentObjectNumbers();
        foreach (var entry in _reader.XRefTable.Entries.Values)
        {
            if (!entry.InUse || entry.ObjectNumber == 0) continue;
            if (_reader.Resolve(new PdfIndirectRef(entry.ObjectNumber, entry.Generation)) is not PdfStream stream) continue;
            if (!IsContentStream(stream, entry.ObjectNumber, pageContents) || !IsDeflatedAlone(stream.Dict)) continue;
            if (InflatedWhole(stream) is not { Length: > 0 } content || !IsWeaklyDeflated(content, stream.RawLength)) continue;
            var deflated = ManagedDeflater.DeflateZlib(content, DeflateLevel.Best);
            if (deflated.Length >= stream.RawLength) continue;
            stream.ReplaceData(deflated);
            stream.Dict.Set("Length", new PdfInteger(deflated.Length));
        }
    }

    /// <summary>Whether the stream was deflated weakly: the fastest setting already beats what is stored.</summary>
    private static bool IsWeaklyDeflated(byte[] content, int storedLength) =>
        ManagedDeflater.DeflateZlib(content, DeflateLevel.Fast).Length < WeakDeflateShare * storedLength;

    /// <summary>The object numbers the pages name as their content.</summary>
    private HashSet<int> PageContentObjectNumbers()
    {
        var numbers = new HashSet<int>();
        foreach (var page in Pages)
        {
            var contents = page.Dict.Get("Contents");
            if (contents is PdfIndirectRef one) numbers.Add(one.ObjectNumber);
            if (_reader.Resolve(contents) is not PdfArray parts) continue;
            foreach (var part in parts)
                if (part is PdfIndirectRef reference) numbers.Add(reference.ObjectNumber);
        }
        return numbers;
    }

    private static bool IsContentStream(PdfStream stream, int objectNumber, HashSet<int> pageContents) =>
        pageContents.Contains(objectNumber)
        || stream.Dict.GetName("Subtype") == "Form"
        || (stream.Dict.GetName("Type") == "Pattern" && stream.Dict.Get("PaintType") is not null);

    private static bool IsDeflatedAlone(PdfDictionary dict)
    {
        if (dict.Get("DecodeParms") is not null || dict.Get("DP") is not null) return false;
        return dict.Get("Filter") switch
        {
            PdfName name => name.Value == "FlateDecode",
            PdfArray { Count: 1 } filters => filters[0] is PdfName { Value: "FlateDecode" },
            _ => false,
        };
    }

    /// <summary>What the stream inflates to, when that is all of it: the checksum the deflated data closes with is
    /// the one of the inflated bytes. Null otherwise.</summary>
    private byte[]? InflatedWhole(PdfStream stream)
    {
        byte[] stored;
        byte[] content;
        try
        {
            // The streams of an encrypted file are held encrypted: the reader hands them over plain.
            stored = _reader.PlaintextRawData(stream);
            content = StreamFilter.Decode(stored, stream.Dict);
        }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        if (stored.Length < ZlibChecksumLength) return null;
        var closing = stored.Length - ZlibChecksumLength;
        var stated = ((uint)stored[closing] << 24) | ((uint)stored[closing + 1] << 16) | ((uint)stored[closing + 2] << 8) | stored[closing + 3];
        return stated == ManagedDeflater.Adler32(content, 0, content.Length) ? content : null;
    }
}
