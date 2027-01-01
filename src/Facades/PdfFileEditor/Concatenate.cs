using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Facades;

public sealed partial class PdfFileEditor
{
    /// <summary>How the facade reacts to corrupted input during Concatenate.</summary>
    public enum ConcatenateCorruptedFileAction
    {
        /// <summary>Stop on the first corrupted file (.NET default).</summary>
        StopWithError,
        /// <summary>Skip the corrupted file and continue concatenating.</summary>
        ConcatenateIgnoringCorruptedObjects,
        /// <summary>Alias for <see cref="ConcatenateIgnoringCorruptedObjects"/>.</summary>
        ConcatenateIgnoringCorrupted = ConcatenateIgnoringCorruptedObjects,
    }

    /// <summary>
    /// What Concatenate does with an input it cannot open: stop with an error (the default), or leave
    /// the input out and report it in <see cref="CorruptedItems"/>.
    /// </summary>
    public ConcatenateCorruptedFileAction CorruptedFileAction { get; set; }

    /// <summary>
    /// When true, the stream-based Concatenate / Append / Insert overloads
    /// dispose the input streams (and the output stream after writing) once
    /// the operation completes. Default is false — callers retain ownership
    /// of their streams. Mirrors the .NET API.
    /// </summary>
    public bool CloseConcatenatedStreams { get; set; }

    /// <summary>
    /// Concatenate multiple PDF documents into one.
    /// </summary>
    public byte[] Concatenate(params byte[][] inputFiles)
    {
        if (inputFiles.Length == 0)
            throw new ArgumentException("At least one input file required", nameof(inputFiles));

        if (inputFiles.Length == 1)
            return inputFiles[0];

        var allPageObjNums = new List<int>();

        // Use a temp file to avoid MemoryStream 2GB limit for large concatenations (100+ copies)
        // Not Path.GetTempFileName(): it needs mkstemps, which WebAssembly (WASI) does not have, and there it
        // fails with "IOException: Success". A GUID name in the temp folder, created exclusively, works everywhere.
        var tempPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write))
            {
                WriteConcatenation(output,
                    inputFiles.Select<byte[], Func<PdfReader>>(data => () => PdfReader.FromBytes(data)).ToArray(), allPageObjNums);
            }

            // Read the result — use FileStream for chunk reading to avoid File.ReadAllBytes
            // 2 GB limit on older runtimes.
            var bytes = ReadAllBytesFromFile(tempPath);
            AppendConversionLog($"Concatenated {inputFiles.Length} inputs into {allPageObjNums.Count} pages.");
            return ApplyPostConcatenateOptions(bytes);
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    /// <summary>
    /// Concatenate multiple PDF files into one output file.
    /// </summary>
    /// <remarks>
    /// When the inputs together reach 64 MB they are not loaded into memory: each is read where it
    /// lies and its content is copied from the file to the output, which is written directly and
    /// may grow past 2 GB. The options that work on the finished result (size optimisation,
    /// signature removal, an owner password, a format conversion) still take the result whole.
    /// </remarks>
    public bool Concatenate(string[] inputFiles, string outputFile)
    {
        _corrupted.Clear();
        if (ReadsInputsWhereTheyLie(inputFiles, outputFile))
            return ConcatenateFilesInPlace(inputFiles, outputFile);
        List<(byte[], string?)> named;
        try
        {
            named = inputFiles.Select<string, (byte[], string?)>(f => (File.ReadAllBytes(f), f)).ToList();
        }
        catch (IOException ex)
        {
            // Missing/unreadable inputs surface as a PdfException
            // WRAPPING the IO error — callers (and TryConcatenate's LastException)
            // pattern-match on InnerException being e.g. FileNotFoundException.
            throw new PdfException(ex.Message, ex);
        }
        var inputs = FilterCorruptedInputs(named).ToArray();
        var result = Concatenate(inputs);
        File.WriteAllBytes(outputFile, result);
        return true;
    }

    /// <summary>True when a file concatenation reads its inputs in place: several existing files,
    /// large together, an output that is none of them, and no option that needs the result whole.</summary>
    private bool ReadsInputsWhereTheyLie(string[] inputFiles, string outputFile)
    {
        if (inputFiles.Length < 2 || OptimizeSize || RemoveSignatures
            || !string.IsNullOrEmpty(OwnerPassword) || _convertToFormat is not null)
            return false;
        long total = 0;
        var output = Path.GetFullPath(outputFile);
        foreach (var file in inputFiles)
        {
            var info = new FileInfo(file);
            if (!info.Exists || string.Equals(info.FullName, output, StringComparison.OrdinalIgnoreCase)) return false;
            total += info.Length;
        }
        return PdfSource.IsLarge(total);
    }

    /// <summary>Concatenates files read where they lie into <paramref name="outputFile"/>, written directly.</summary>
    private bool ConcatenateFilesInPlace(string[] inputFiles, string outputFile)
    {
        var opened = new List<PdfReader>();
        try
        {
            var valid = new List<(PdfReader Reader, string File)>();
            for (var i = 0; i < inputFiles.Length; i++)
            {
                try
                {
                    var reader = PdfReader.FromSource(OpenInput(inputFiles[i]), new PdfReaderOptions());
                    opened.Add(reader);
                    // The trailer, catalog and page tree are read here, so a broken file shows now, not mid-merge.
                    if (reader.ResolveDict(reader.Catalog.Get("Pages")) is null) throw new PdfException("No page tree.");
                    valid.Add((reader, inputFiles[i]));
                }
                catch (Exception ex) when (ex is not PdfException { InnerException: IOException })
                {
                    if (CorruptedFileAction == ConcatenateCorruptedFileAction.StopWithError)
                        throw new ArgumentException($"Input at index {i} could not be parsed.", ex);
                    _corrupted.Add(new CorruptedItem(inputFiles[i], i, ex));
                }
            }
            if (valid.Count == 0)
                throw new ArgumentException("At least one input file required", nameof(inputFiles));
            if (valid.Count == 1)
            {
                // A lone input is handed back as it is, its bytes copied through streams.
                using (var input = new FileStream(valid[0].File, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var output = new FileStream(outputFile, FileMode.Create, FileAccess.Write))
                    input.CopyTo(output);
                return true;
            }

            var pageNumbers = new List<int>();
            using (var output = new FileStream(outputFile, FileMode.Create, FileAccess.Write))
                WriteConcatenation(output, valid.Select<(PdfReader Reader, string File), Func<PdfReader>>(v => () => v.Reader).ToArray(), pageNumbers);
            AppendConversionLog($"Concatenated {valid.Count} inputs into {pageNumbers.Count} pages.");
            return true;
        }
        finally
        {
            foreach (var reader in opened) reader.ReleaseBuffers();
        }
    }

    private static PdfSource OpenInput(string file)
    {
        try
        {
            return PdfSource.OpenFile(file);
        }
        catch (IOException ex)
        {
            // An unreadable input surfaces as a PdfException wrapping the IO error, as when it is loaded whole.
            throw new PdfException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Concatenate two PDF files into one output file.
    /// </summary>
    public bool Concatenate(string firstInputFile, string secInputFile, string outputFile)
    {
        return Concatenate(new[] { firstInputFile, secInputFile }, outputFile);
    }

    /// <summary>
    /// Concatenate two PDF files with a blank-page separator inserted between them.
    /// </summary>
    public bool Concatenate(string firstInputFile, string secInputFile, string blankPageFile, string outputFile)
    {
        return Concatenate(new[] { firstInputFile, blankPageFile, secInputFile }, outputFile);
    }

    /// <summary>Concatenate multiple PDF streams into one output stream.</summary>
    public bool Concatenate(Stream[] inputStream, Stream outputStream)
    {
        _corrupted.Clear();
        var inputs = inputStream.Select(ReadStream).ToArray();
        // A lone input is handed back as it is, unread: when damaged inputs are to be reported it is
        // opened once here, or nothing would tell that it is no document.
        var loneInputIsDamaged = inputs.Length == 1
            && CorruptedFileAction == ConcatenateCorruptedFileAction.ConcatenateIgnoringCorruptedObjects
            && FilterCorruptedInputs([(inputs[0], null)]).Count == 0;
        var result = loneInputIsDamaged ? [] : Concatenate(inputs);
        outputStream.Write(result, 0, result.Length);
        // A seekable output is left rewound so callers can read
        // the concatenated bytes back without seeking.
        if (outputStream.CanSeek) outputStream.Position = 0;
        if (CloseConcatenatedStreams)
        {
            foreach (var s in inputStream) s.Dispose();
            outputStream.Dispose();
        }
        return !loneInputIsDamaged;
    }

    /// <summary>Concatenate two PDF streams into one output stream.</summary>
    public bool Concatenate(Stream firstInputStream, Stream secInputStream, Stream outputStream)
    {
        _corrupted.Clear();
        var result = Concatenate(new[] { ReadStream(firstInputStream), ReadStream(secInputStream) });
        outputStream.Write(result, 0, result.Length);
        // A seekable output is left rewound so callers can read
        // the concatenated bytes back without seeking.
        if (outputStream.CanSeek) outputStream.Position = 0;
        if (CloseConcatenatedStreams)
        {
            firstInputStream.Dispose();
            secInputStream.Dispose();
            outputStream.Dispose();
        }
        return true;
    }

    /// <summary>Concatenate two PDF streams with a blank-page separator inserted between them.</summary>
    public bool Concatenate(Stream firstInputStream, Stream secInputStream, Stream blankPageStream, Stream outputStream)
    {
        _corrupted.Clear();
        var result = Concatenate(new[]
        {
            ReadStream(firstInputStream),
            ReadStream(blankPageStream),
            ReadStream(secInputStream),
        });
        outputStream.Write(result, 0, result.Length);
        // A seekable output is left rewound so callers can read
        // the concatenated bytes back without seeking.
        if (outputStream.CanSeek) outputStream.Position = 0;
        if (CloseConcatenatedStreams)
        {
            firstInputStream.Dispose();
            secInputStream.Dispose();
            blankPageStream.Dispose();
            outputStream.Dispose();
        }
        return true;
    }

    /// <summary>Concatenate the pages of <paramref name="src"/> into the
    /// existing <paramref name="dest"/> document. Each source is left
    /// untouched; the target receives all pages in source-order. Honours
    /// the same flag set as the file/stream Concatenate overloads.</summary>
    public bool Concatenate(Document[] src, Document dest)
    {
        if (dest is null) throw new ArgumentNullException(nameof(dest));
        if (src is null) return false;
        // The field policy the file overloads apply reaches the page import here: an explicit
        // KeepFieldsUnique = false folds a colliding field into the one of its name, an explicit
        // UniqueSuffix names the collision (PrimarySignature_X1); otherwise the import's plain number.
        dest.Pages.ImportFieldNaming = _keepFieldsUnique == false ? (true, null)
            : _uniqueSuffixSet ? (false, _uniqueSuffix) : null;
        try
        {
            foreach (var s in src)
            {
                if (s is null) continue;
                var pagesBefore = dest.Pages.Count;
                dest.Pages.Add(s.Pages, carryStructure: false);
                if (!ReferenceEquals(s, dest)) AppendOutlines(s, dest, pagesBefore);
                // The pages bring their structure with them, or name none of it.
                if (CopyLogicalStructure) dest.MergeLogicalStructure(s, pagesBefore);
                else if (!ReferenceEquals(s, dest)) dest.DropImportedStructureKeys(pagesBefore);
            }
        }
        finally { dest.Pages.ImportFieldNaming = null; }
        return true;
    }

    /// <summary>Post-Concatenate pass that honours the RemoveSignatures /
    /// OwnerPassword / ConvertTo properties on the facade. Real implementations
    /// — each flag triggers a follow-on Document open/operate/save.</summary>
    private byte[] ApplyPostConcatenateOptions(byte[] bytes)
    {
        // OptimizeSize: the inputs' identical streams (the same fonts and images in two copies
        // of one file) are linked to one object and what nothing reaches is dropped.
        bytes = ApplySizeOptimization(bytes);
        if (RemoveSignatures)
        {
            using var doc = Document.Open(bytes);
            var form = doc.Form;
            if (form is not null)
            {
                foreach (var field in form.Fields)
                {
                    if (field.Type != Forms.FieldType.Signature) continue;
                    field.Dict.Remove("V");
                }
                bytes = doc.ToArray();
                AppendConversionLog("RemoveSignatures: stripped /V from every signature field.");
            }
        }
        if (!string.IsNullOrEmpty(OwnerPassword))
        {
            using var doc = Document.Open(bytes);
            doc.Encrypt(string.Empty, OwnerPassword,
                permissions: null,
                algorithm: Aspose.Pdf.CryptoAlgorithm.AESx128);
            bytes = doc.ToArray();
            AppendConversionLog($"OwnerPassword set; output encrypted with AES-128.");
        }
        if (_convertToFormat is { } fmt)
        {
            using var doc = Document.Open(bytes);
            doc.Convert(Stream.Null, fmt, ConvertErrorAction.Delete);
            bytes = doc.ToArray();
            AppendConversionLog($"ConvertTo: output converted to {fmt}.");
        }
        return bytes;
    }

    // CompactAfterPageRemoval only detaches the deleted pages; objects the source reached by
    // other routes still travel with the extract, so a one-page cut of a large document keeps
    // paying for the whole original. Under OptimizeSize the extract is additionally reduced to
    // what the surviving pages actually use: the resource entries their content never names
    // are dropped first (a page that shared one /Resources dictionary with the whole document
    // otherwise keeps every other page's patterns, fonts and images reachable), then the
    // objects nothing reaches any more. Streams are not re-encoded.
    //
    // The prune runs on the serialized extract rather than on the still-open document: page
    // deletions live in the in-memory page tree, while the reachability walk starts from the
    // trailer as parsed, which still names every original page. Walking that would mark the
    // whole source reachable and prune nothing. Writing first collapses the two views into one.
    private byte[] ApplySizeOptimization(byte[] extracted)
    {
        if (!OptimizeSize) return extracted;
        using var doc = Document.Open(extracted);
        doc.OptimizeResources(new Aspose.Pdf.Optimization.OptimizationOptions
        {
            RemoveUnusedObjects = true,
            RemoveUnusedStreams = true,
        });
        return doc.ToArray();
    }

    /// <summary>Parse-probe each input and honour <see cref="CorruptedFileAction"/>.
    /// Returns the inputs that parsed cleanly; the rest are recorded in
    /// <see cref="CorruptedItems"/>. When the action is
    /// <see cref="ConcatenateCorruptedFileAction.StopWithError"/>, the first
    /// unparseable input raises an <see cref="ArgumentException"/>. The recorded
    /// <see cref="CorruptedItem.Index"/> is the position within
    /// <paramref name="inputs"/>.</summary>
    private List<byte[]> FilterCorruptedInputs(IReadOnlyList<(byte[] data, string? name)> inputs)
    {
        var valid = new List<byte[]>();
        for (int i = 0; i < inputs.Count; i++)
        {
            var (data, name) = inputs[i];
            try
            {
                var reader = PdfReader.FromBytes(data);
                // Force trailer/catalog/page-tree resolution so a structurally
                // broken file is detected here rather than mid-merge.
                var pages = reader.ResolveDict(reader.Catalog.Get("Pages"));
                if (pages is null) throw new PdfException("No page tree.");
                valid.Add(data);
            }
            catch (Exception ex)
            {
                if (CorruptedFileAction == ConcatenateCorruptedFileAction.StopWithError)
                    throw new ArgumentException($"Input at index {i} could not be parsed.", ex);
                _corrupted.Add(new CorruptedItem(name, i, ex));
            }
        }
        return valid;
    }

    /// <summary>Read a stream fully into a byte array.</summary>
    private static byte[] ReadStream(Stream s)
    {
        // ToArray() returns exactly the logical content (Length bytes from offset 0)
        // regardless of the stream's Position or spare capacity. The previous
        // TryGetBuffer fast-path returned the whole backing array — which includes
        // trailing unused-capacity zero bytes when Capacity > Length — corrupting the
        // PDF (trailing garbage after %%EOF → "root object missing" on re-read).
        if (s is MemoryStream ms) return ms.ToArray();
        if (s.CanSeek) s.Position = 0;
        using var copy = new MemoryStream();
        s.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>
    /// Read all bytes from a file, supporting files larger than 2 GB.
    /// </summary>
    private static byte[] ReadAllBytesFromFile(string path)
    {
        var fileInfo = new FileInfo(path);
        var length = fileInfo.Length;
        if (length > Compat.ArrayMaxLength)
            throw new InvalidOperationException(
                $"Concatenated PDF is {length / (1024 * 1024)} MB, exceeding the 2 GB byte[] limit.");

        var bytes = new byte[length];
        using var fs = File.OpenRead(path);
        var bytesRead = 0;
        while (bytesRead < bytes.Length)
        {
            var read = fs.Read(bytes, bytesRead, bytes.Length - bytesRead);
            if (read == 0) break;
            bytesRead += read;
        }
        return bytes;
    }
}
