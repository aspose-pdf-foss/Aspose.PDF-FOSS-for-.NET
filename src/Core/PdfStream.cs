using System.Collections;
using System.Globalization;
using System.Text;
using Aspose.Pdf.IO;
namespace Aspose.Pdf.Core;

internal sealed class PdfStream : PdfObject
{
    public PdfDictionary Dict { get; }

    private byte[]? _rawData;
    private PdfSource? _source;
    private readonly long _sourceOffset;
    private readonly int _sourceLength;

    /// <summary>The stream's data as the file holds it. Data left in the file is read on first use and kept.</summary>
    public byte[] RawData
    {
        get => _rawData ??= _source!.ReadBytes(_sourceOffset, _sourceLength);
        private set { _rawData = value; _source = null; }
    }

    /// <summary>The data for one use: data still in the file is read but not kept, so a pass over
    /// every stream of a large file holds one stream at a time.</summary>
    internal byte[] RawDataForOneUse => _rawData ?? _source!.ReadBytes(_sourceOffset, _sourceLength);

    /// <summary>A stream under <paramref name="dict"/> with this stream's data: a copy of data
    /// already read, the same place in the file for data still there.</summary>
    internal PdfStream CopyUnder(PdfDictionary dict)
    {
        if (_rawData is null) return new PdfStream(dict, _source!, _sourceOffset, _sourceLength);
        var copy = new byte[_rawData.Length];
        Array.Copy(_rawData, copy, copy.Length);
        return new PdfStream(dict, copy);
    }

    /// <summary>True while the data is still in the file, unread.</summary>
    internal bool IsDeferred => _rawData is null;

    /// <summary>The length of the data, known without reading it.</summary>
    internal int RawLength => _rawData?.Length ?? _sourceLength;

    /// <summary>Writes the data to <paramref name="output"/>; data still in the file is copied from there in pieces and not kept.</summary>
    internal void WriteRawTo(Stream output)
    {
        if (_rawData is { } data) output.Write(data, 0, data.Length);
        else _source!.CopyTo(output, _sourceOffset, _sourceLength);
    }

    /// <summary>Object number for decryption context.</summary>
    internal int ObjectNumber { get; set; }

    /// <summary>Generation number for decryption context.</summary>
    internal int Generation { get; set; }

    /// <summary>When true, the writer must emit the raw bytes verbatim with
    /// no /Filter — used for embedded files added with FileEncoding.None.</summary>
    internal bool DoNotCompress { get; set; }

    public PdfStream(PdfDictionary dict, byte[] rawData)
    {
        Dict = dict;
        RawData = rawData;
    }

    /// <summary>A stream whose <paramref name="length"/> bytes of data lie at <paramref name="offset"/> of <paramref name="source"/> and stay there until used.</summary>
    internal PdfStream(PdfDictionary dict, PdfSource source, long offset, int length)
    {
        Dict = dict;
        _source = source;
        _sourceOffset = offset;
        _sourceLength = length;
    }

    /// <summary>Cached verdict that this form XObject's content shows no text - nothing for a
    /// text replace to find, so the replacer skips it without decoding it again. Null until
    /// examined; cleared whenever the data changes.</summary>
    internal bool? ShowsNoText { get; set; }

    /// <summary>True once the data of a loaded stream was replaced: what it holds is no longer the
    /// file's bytes (under an encrypted trailer, no longer ciphertext), so a save that keeps the
    /// trailer must encrypt it as it would a new stream.</summary>
    internal bool DataReplaced { get; private set; }

    /// <summary>Replace the raw stream data (used by optimization).</summary>
    internal void ReplaceData(byte[] newData) { RawData = newData; ShowsNoText = null; DataReplaced = true; }
}
