using System.Linq;
using System.Text;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.Forms;
using Aspose.Pdf.IO;
using Aspose.Pdf.IO.Filters;
using Aspose.Pdf.Optimization;
using Aspose.Pdf.Security;
using Aspose.Pdf.Tagged;
using DocumentPrivilege = Aspose.Pdf.Facades.DocumentPrivilege;

namespace Aspose.Pdf;

public sealed partial class Document
{
    /// <summary>Whether the bytes of an attached file start as a PDF document does.</summary>
    internal static bool IsPdfPayload(byte[] data) =>
        data.Length >= 5 && data[0] == (byte)'%' && data[1] == (byte)'P' && data[2] == (byte)'D' && data[3] == (byte)'F';

    /// <summary>The attached file streams this conversion has already made PDF/A: a file the document
    /// and a page's annotation both name is converted once.</summary>
    private HashSet<PdfStream>? _convertedAttachmentStreams;

    /// <summary>Whether a file attachment annotation holds a PDF document, which part 2 admits as an
    /// embedded file (ISO 19005-2 6.8); with <paramref name="convert"/> the file is made PDF/A-2B where it is.</summary>
    private bool KeepsAttachedPdf(PdfDictionary annotDict, bool convert)
    {
        var ef = _reader.ResolveDict(_reader.ResolveDict(annotDict.Get("FS"))?.Get("EF"));
        var stream = ef is null ? null : _reader.ResolveStream(ef.Get("F"));
        if (stream is null) return false;
        byte[] data;
        try { data = _reader.DecodeStream(stream, stream.ObjectNumber, stream.Generation); }
        catch { return false; }
        if (!IsPdfPayload(data)) return false;
        if (convert) ConvertPdfPayloadToPdfA2B(stream, data);
        return true;
    }

    /// <summary>Replace an attached PDF document by its PDF/A-2B conversion; a document that does not
    /// convert is left as it is.</summary>
    private void ConvertPdfPayloadToPdfA2B(PdfStream stream, byte[] data)
    {
        if (!(_convertedAttachmentStreams ??= new HashSet<PdfStream>()).Add(stream)) return;
        try
        {
            using var src = new MemoryStream(data);
            using var child = new Document(src);
            var childOpts = new PdfFormatConversionOptions(
                Stream.Null, PdfFormat.PDF_A_2B, ConvertErrorAction.Delete);
            if (!child.Convert(childOpts)) return;
            using var outMs = new MemoryStream();
            child.Save(outMs);
            var newBytes = outMs.ToArray();

            stream.ReplaceData(newBytes);
            stream.Dict.Remove("Filter");
            stream.Dict.Remove("DecodeParms");
            stream.Dict.Set("Length", new PdfInteger(newBytes.Length));
            stream.DoNotCompress = true;
            var prms = _reader.ResolveDict(stream.Dict.Get("Params"));
            prms?.Set("Size", new PdfInteger(newBytes.Length));
            prms?.Remove("CheckSum");
        }
        catch { /* best-effort: leave the attachment as-is */ }
    }

    private void ConvertEmbeddedPdfAttachmentsToPdfA2B(PdfFormatConversionOptions options, bool strip)
    {
        var names = _reader.ResolveDict(_reader.Catalog.Get("Names"));
        var efTree = names is not null ? _reader.ResolveDict(names.Get("EmbeddedFiles")) : null;
        var arr = efTree is not null ? _reader.Resolve(efTree.Get("Names")) as PdfArray : null;
        if (arr is null) return;

        for (var i = arr.Count - 2; i >= 0; i -= 2)
        {
            var fsDict = ResolveFileSpecification(arr[i + 1]);
            var ef = fsDict is null ? null : _reader.ResolveDict(fsDict.Get("EF"));
            var stream = ef is null ? null : _reader.ResolveStream(ef.Get("F"));
            if (stream is null) continue;

            byte[] data;
            try { data = _reader.DecodeStream(stream, stream.ObjectNumber, stream.Generation); }
            catch { continue; }
            if (!IsPdfPayload(data))
            {
                // ISO 19005-2 §6.8/§6.9 allows only PDF/A attachments; a non-PDF
                // payload (image, data file, …) can't be made compliant. The log
                // carries the clause-6.8 error either way; ConvertErrorAction.Delete
                // removes the entry (2 array slots: name string + filespec) and the
                // conversion proceeds, while None keeps the file and the conversion
                // reports failure (the violation is unconvertable then).
                var entryName = (arr[i] as PdfString)?.ToText()
                    ?? (_reader.Resolve(arr[i]) as PdfString)?.ToText() ?? string.Empty;
                options.ConversionLog.Add(new Optimization.PdfAViolation
                {
                    Rule = "EmbeddedFileNotPdfA",
                    Clause = "6.8",
                    Description = $"Embedded file '{entryName}' can not be converted to PDF/A",
                    Convertable = strip,
                });
                if (strip)
                {
                    arr.RemoveAt(i + 1);
                    arr.RemoveAt(i);
                    _embeddedFiles = null; // collection re-materialises from the tree
                }
                continue;
            }

            ConvertPdfPayloadToPdfA2B(stream, data);
        }
    }
}
