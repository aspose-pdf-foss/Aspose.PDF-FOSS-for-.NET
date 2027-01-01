using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO.Filters;
using Aspose.Pdf.Security;

namespace Aspose.Pdf.IO;

internal sealed partial class PdfReader
{
    private byte[] _data;

    // The file, while it is read where it lies instead of from _data (see PdfSource). Null for a
    // file loaded whole, and from the moment a file read this way had to be loaded whole after all.
    private PdfSource? _source;

    // The same source, kept to be closed with the reader: streams left in the file read from it
    // even after the reader itself went over to the whole file.
    private PdfSource? _sourceToClose;

    /// <summary>
    /// The whole file. A reader over a source has no such array until something needs one - the
    /// repair of a damaged file, a search through the raw bytes - and then loads it and reads
    /// from memory from there on.
    /// </summary>
    private byte[] Data
    {
        get
        {
            if (_source is { } source)
            {
                _data = source.ReadWhole();
                _parser = new PdfParser(_data) { Lenient = _options.LenientMode, LengthResolver = ResolveLengthIndirectRef };
                _source = null;
            }
            return _data;
        }
    }

    /// <summary>The file this reader keeps open, whether or not it still reads through it.</summary>
    internal PdfSource? OpenSource => _sourceToClose;

    /// <summary>The file as it was opened, for one who appends to it: null once anything was read
    /// from memory instead, or when the file is not this reader's own.</summary>
    internal PdfSource? UntouchedSource => _source is not null && ReferenceEquals(_source, _sourceToClose) ? _source : null;

    /// <summary>The source the file is read through, null when the file is held whole.</summary>
    internal PdfSource? Source => _source;

    /// <summary>The length of the file in bytes.</summary>
    internal long FileLength => _source?.Length ?? _data.Length;

    /// <summary>The indirect object at <paramref name="offset"/> of the file.</summary>
    private IndirectObject ParseAt(long offset)
    {
        if (_source is { } source)
            return PdfParser.ParseIndirectAt(source, offset, ResolveLengthIndirectRef, _options.LenientMode);
        _parser.Lexer.Position = offset;
        return _parser.ParseIndirectObject();
    }
    private readonly XRefTable _xref;
    private PdfParser _parser;
    private readonly PdfReaderOptions _options;
    private Dictionary<(int objNum, int gen), PdfObject> _cache = new();

    /// <summary>Held while a page of this document is rendered: the reader serves one render at a time.</summary>
    internal object RenderGate { get; } = new();
    private Dictionary<int, PdfObject[]> _objStmCache = new();
    // In-memory objects added after parsing (e.g. imported form fields).
    // These are checked before the xref table during resolution.
    private Dictionary<int, PdfObject> _overlayObjects = new();
    private PdfDecryptor? _decryptor;
    private bool _decryptorInitialized;

    private PdfReader(byte[] data, XRefTable xref, PdfReaderOptions options)
    {
        _data = data;
        _xref = xref;
        _parser = new PdfParser(data) { Lenient = options.LenientMode };
        _options = options;
    }

    /// <summary>A no-op reader for newly created annotations that are not yet backed by a document.</summary>
    internal static PdfReader Empty { get; } = new(Array.Empty<byte>(), new XRefTable(), new PdfReaderOptions());

    /// <summary>
    /// Releases the raw file buffer, the parsed-object caches and the cross-reference table
    /// with the objects its trailer leads to, so a disposed document stops pinning its source
    /// bytes and the object graph read from them. Lazy resolution is unusable afterwards.
    /// </summary>
    internal void ReleaseBuffers()
    {
        _data = Array.Empty<byte>();
        _source = null;
        _sourceToClose?.Dispose();
        _sourceToClose = null;
        _headerIndex = null;
        ForgetDecoded();
        _parser.ReleaseBuffers();
        // Fresh tables, not cleared ones: a cleared table keeps the slots it grew to.
        _decoded = new(ReferenceEqualityComparer.Instance);
        _cache = new();
        _objStmCache = new();
        _overlayObjects = new();
        _declaredXref = null;
        _xref.Release();
    }

    public static PdfReader FromBytes(byte[] data)
    {
        return FromBytes(data, new PdfReaderOptions());
    }

    private const int SignatureReach = 4096;
    private const int SignatureLength = 5;

    /// <summary>
    /// Opens a file read through <paramref name="source"/>: the cross-reference table is read from
    /// the file's end, and each object from a window at its offset when it is first asked for.
    /// A file whose table does not read that way is loaded whole and repaired as ever.
    /// The reader closes the source when it releases its buffers, unless the source is another's
    /// (<paramref name="closesSource"/> false).
    /// </summary>
    internal static PdfReader FromSource(PdfSource source, PdfReaderOptions options, string? password = null,
        bool closesSource = true)
    {
        if (!HasPdfSignature(source.ReadBytes(0, SignatureReach + SignatureLength)))
        {
            if (closesSource) source.Dispose();
            throw new Aspose.Pdf.InvalidPdfFileFormatException("Incorrect file header");
        }

        PdfReader reader;
        XRefTable? xref = null;
        try { xref = XRefTable.Read(source); }
        catch (Exception) when (source.Length <= PdfSource.LargestWholeFile) { /* not readable in place: loaded whole below */ }
        if (xref is null)
        {
            var whole = source.ReadWhole();
            if (closesSource) source.Dispose();
            reader = FromBytes(whole, options);
        }
        else
        {
            reader = new PdfReader(Array.Empty<byte>(), xref, options) { _source = source, _sourceToClose = closesSource ? source : null };
            reader._parser.LengthResolver = reader.ResolveLengthIndirectRef;
            reader.HandleHybridXref();
            reader.DetectLinearization();
        }
        if (password is not null)
        {
            reader.InitDecryptor(password);
            reader.Password = password;
        }
        return reader;
    }

    private static bool HasPdfSignature(byte[] data)
    {
        var searchLimit = Math.Min(data.Length - SignatureLength, data.Length > SignatureReach ? SignatureReach : data.Length);
        for (var i = 0; i <= searchLimit; i++)
        {
            if (data[i] == '%' && data[i + 1] == 'P' && data[i + 2] == 'D' &&
                data[i + 3] == 'F' && data[i + 4] == '-')
                return true;
        }
        return false;
    }

    public static PdfReader FromBytes(byte[] data, PdfReaderOptions options)
    {
        // Validate PDF signature — search for "%PDF-" in the file (some PDFs have junk before header)
        var hasPdfSignature = HasPdfSignature(data);
        if (!hasPdfSignature)
        {
            // No '%PDF-' magic in the first 4 KiB. Even in lenient mode this
            // is non-recoverable per PDF 32000-2 § 7.5.2 — the recovery
            // scanner needs SOMETHING (xref offset, '%PDF-' anywhere) to
            // anchor against, and a file without the magic is by definition
            // not a PDF. Surface the canonical typed exception so callers
            // can pattern-match on it.
            throw new Aspose.Pdf.InvalidPdfFileFormatException("Incorrect file header");
        }

        XRefTable xref;
        try
        {
            xref = XRefTable.Read(data);
        }
        catch (Exception ex) when (options.RepairXref)
        {
            xref = RecoverXref(data, ex);
        }

        // Handle hybrid xref: traditional trailer with /XRefStm pointing to a supplementary stream
        var reader = new PdfReader(data, xref, options);
        // Allow PdfParser to resolve stream /Length indirect refs using the xref table.
        reader._parser.LengthResolver = reader.ResolveLengthIndirectRef;
        reader.HandleHybridXref();
        reader.DetectLinearization();
        return reader;
    }

    /// <summary>
    /// Open an encrypted PDF with a password. Throws if the password is incorrect.
    /// </summary>
    public static PdfReader FromBytes(byte[] data, string password)
    {
        return FromBytes(data, password, new PdfReaderOptions());
    }

    public static PdfReader FromBytes(byte[] data, string password, PdfReaderOptions options)
    {
        var reader = FromBytes(data, options);
        reader.InitDecryptor(password);
        reader.Password = password;
        return reader;
    }

    /// <summary>
    /// Opens a file without believing its cross-reference table: every object is
    /// found by sweeping the whole file for its own header instead.
    ///
    /// A table is a shortcut to what the file already contains, so a file whose
    /// table is wrong is still a file whose objects are all there. FromBytes
    /// falls back to this sweep when the table will not parse; this asks for it
    /// outright, for a caller that has reason to distrust a table that parses
    /// perfectly well and says the wrong thing.
    /// </summary>
    public static PdfReader FromBytesByScan(byte[] data, PdfReaderOptions? options = null)
    {
        options ??= new PdfReaderOptions();
        var reader = new PdfReader(data, RecoverXref(data), options);
        reader._parser.LengthResolver = reader.ResolveLengthIndirectRef;
        return reader;
    }

    /// <summary>The password this reader was opened with (user or owner), or
    /// null when opened without one. Lets facades that must re-open the raw
    /// bytes (e.g. the signer's incremental update) authenticate again.</summary>
    internal string? Password { get; private set; }

    /// <summary>Raw PDF file bytes.</summary>
    public byte[] RawData => Data;

    public PdfDictionary Trailer => _xref.Trailer;
    public XRefTable XRefTable => _xref;

    /// <summary>The <see cref="Aspose.Pdf.Document"/> that owns this reader, set
    /// during document construction. Lets in-assembly components that hold only a
    /// reader/page reach the document (e.g. to allocate new indirect objects).</summary>
    internal Aspose.Pdf.Document? OwnerDocument { get; set; }
    public bool IsEncrypted => Trailer.ContainsKey("Encrypt");
    public bool IsDecrypted => _decryptor is not null;
    /// <summary>The active standard-security decryptor (also used to encrypt
    /// newly appended objects), or null when the document is not encrypted.</summary>
    internal Security.PdfDecryptor? Decryptor => _decryptor;

    /// <summary>Attach an externally-built decryptor (e.g. the public-key handler,
    /// whose file key comes from CMS recipients + a private key rather than a
    /// password). Marks decryptor init done so lazy password init is skipped.</summary>
    internal void AttachDecryptor(Security.PdfDecryptor decryptor)
    {
        _decryptor = decryptor;
        _decryptorInitialized = true;
    }
    /// <summary>True when the supplied password matched the owner /O entry
    /// (full permissions). False when it matched the user /U entry or no
    /// password was needed.</summary>
    public bool IsOwnerAuthentication => _decryptor?.IsOwnerAuthentication ?? false;

    /// <summary>True when the supplied password matched BOTH /U and /O —
    /// the file was encrypted with the same password for user and owner,
    /// so there is no effective owner password.</summary>
    public bool OwnerPasswordEqualsUserPassword => _decryptor?.OwnerPasswordEqualsUserPassword ?? false;
    internal PdfReaderOptions Options => _options;

    /// <summary>Suppresses <see cref="ClearCache"/> while set. In-memory edits to
    /// resolved objects (conversion steps, pending metadata) live in the cache until
    /// save; a mid-operation render (e.g. the PDF/A transparency simulation) must not
    /// flush them away.</summary>
    internal bool SuppressCacheClear;

    /// <summary>Clear the resolved-object cache to free memory after batch operations.</summary>
    internal void ClearCache()
    {
        if (!SuppressCacheClear) _cache.Clear();
    }

    /// <summary>The objects resolved so far - taken when a page render begins, for
    /// <see cref="ClearCacheExcept"/> when it ends.</summary>
    internal HashSet<(int objNum, int gen)> CachedObjects() => new(_cache.Keys);

    /// <summary>Clear what was resolved after <paramref name="kept"/> was taken. A render frees
    /// the objects it read for itself; those resolved before it began stay, since the document
    /// model may hold them - the /Info dictionary, an outline item, a field - and an edit made
    /// through it afterwards must reach the saved file, not a copy re-read from the source.</summary>
    internal void ClearCacheExcept(HashSet<(int objNum, int gen)> kept)
    {
        if (SuppressCacheClear) return;
        foreach (var key in _cache.Keys.Where(k => !kept.Contains(k)).ToList())
        {
            // A stream let go takes its decoded content with it: the next render reads the
            // object afresh, so content kept under the old instance could never be found
            // again and every render of a page of pictures left another copy behind.
            if (_cache[key] is PdfStream stream) ForgetDecoded(stream);
            _cache.Remove(key);
        }
    }

    private XRefTable? _declaredXref;
    private bool _declaredXrefProbed;

    /// <summary>Whether <paramref name="objNum"/> was reachable through the file's
    /// DECLARED cross-reference table — i.e. a strictly xref-driven loader (no scan
    /// recovery) would find the object's header at the declared offset. Always true
    /// when this reader's xref parsed normally, and when no declared classic table
    /// can be re-read at all; only a scan-recovered reader with a readable declared
    /// table reports false for its broken entries. The cross-document merge uses
    /// this to apply its strict-xref merge semantics.</summary>
    internal bool IsObjectDeclaredReachable(int objNum)
    {
        if (!_xref.RecoveredByScan || objNum <= 0) return true;
        if (!_declaredXrefProbed)
        {
            _declaredXrefProbed = true;
            try { _declaredXref = XRefTable.ReadLastDeclaredClassic(Data); } catch { /* a declared xref table that does not read means no declared table to check against */ }
        }
        if (_declaredXref is null) return true;
        if (_declaredXref.GetEntry(objNum) is not { InUse: true, IsCompressed: false } entry)
            return false;
        var target = Encoding.ASCII.GetBytes($"{objNum} {entry.Generation} obj");
        var off = entry.Offset;
        if (off < 0 || off + target.Length > Data.Length) return false;
        for (var i = 0; i < target.Length; i++)
            if (Data[off + i] != target[i]) return false;
        var after = off + target.Length;
        return after >= Data.Length || Data[after] <= 32 || Data[after] == '<'
            || Data[after] == '[' || Data[after] == '/';
    }

    /// <summary>Set when an in-place edit (e.g. replacing an image's data) may have left the
    /// original object orphaned. Signals the full-rewrite save to run a reachability pass so
    /// the superseded object is not written out (otherwise a load-replace-save keeps both the
    /// old and new image and the file never shrinks).</summary>
    internal bool MayHaveOrphansOnSave { get; set; }

    /// <summary>The linearization parameter dictionary and primary hint stream this file was
    /// loaded with. A save writes a fresh pair, so these are dropped rather than copied.</summary>
    internal HashSet<int> LinearizationInfraObjects { get; } = new();

    /// <summary>
    /// Returns true if the PDF is linearized (optimized for fast web viewing).
    /// A linearized PDF has a linearization dictionary as the first object in the file.
    /// </summary>
    public bool IsLinearized { get; private set; }

    public PdfDictionary Catalog
    {
        get
        {
            if (_catalog is not null) return _catalog;
            var rootRef = Trailer.Get("Root");
            _catalog = ResolveDict(rootRef);
            if (_catalog is null && _options.RepairXref)
            {
                // Root resolution failed — try xref recovery (handles concatenated PDFs
                // where the xref entries point to wrong offsets)
                try
                {
                    var recovered = RecoverXref(Data);
                    // Replace entries from recovery
                    foreach (var kvp in recovered.Entries)
                        _xref.SetEntry(kvp.Key, kvp.Value);
                    _xref.RecoveredByScan = true;
                    // Clear cache so objects are re-resolved from new offsets
                    _cache.Clear();
                    _objStmCache.Clear();
                    // Retry: use recovered trailer if original Root still fails
                    _catalog = ResolveDict(rootRef);
                    if (_catalog is null)
                    {
                        var recoveredRoot = recovered.Trailer.Get("Root");
                        _catalog = ResolveDict(recoveredRoot);
                    }
                }
                catch { /* recovery failed — fall through to throw */ }
            }
            // Catalog resolved but may be a garbage dict — validate it has /Type or /Pages
            else if (_catalog is not null && !_catalog.ContainsKey("Pages") && _catalog.GetName("Type") != "Catalog")
            {
                // Invalid catalog — clear and retry with recovery
                _catalog = null;
                if (_options.RepairXref)
                {
                    try
                    {
                        var recovered = RecoverXref(Data);
                        foreach (var kvp in recovered.Entries)
                            _xref.SetEntry(kvp.Key, kvp.Value);
                        _xref.RecoveredByScan = true;
                        _cache.Clear();
                        _objStmCache.Clear();
                        _catalog = ResolveDict(rootRef);
                        if (_catalog is null)
                        {
                            var recoveredRoot = recovered.Trailer.Get("Root");
                            _catalog = ResolveDict(recoveredRoot);
                        }
                    }
                    catch { /* recovery failed */ }
                }
            }
            // A document whose trailer names no usable /Root is not a readable PDF:
            // report it as a format failure, the way every other unreadable-stream
            // path here does, rather than as a bare Exception a caller cannot catch
            // by type.
            return _catalog
                ?? throw new InvalidPdfFileFormatException("The root object missing or invalid");
        }
    }
    private PdfDictionary? _catalog;

    /// <summary>
    /// Resolve an object — if it's an indirect reference, fetch and cache the actual object.
    /// </summary>
    public PdfObject? Resolve(PdfObject? obj)
    {
        if (obj is null or PdfNull) return null;
        if (obj is not PdfIndirectRef indirectRef) return obj;
        return ResolveRef(indirectRef.ObjectNumber, indirectRef.Generation);
    }

    public PdfDictionary? ResolveDict(PdfObject? obj)
    {
        var resolved = Resolve(obj);
        return resolved as PdfDictionary;
    }

    public PdfStream? ResolveStream(PdfObject? obj)
    {
        var resolved = Resolve(obj);
        return resolved as PdfStream;
    }

    /// <summary>A dictionary entry as a name, following an indirect reference.
    /// Some producers write even scalar entries like /Subtype indirect
    /// (<c>/Subtype 71 0 R</c>), where <see cref="PdfDictionary.GetName"/> —
    /// which has no reader — returns null and "is it a Form?" gates misfire.</summary>
    public string? ResolveName(PdfDictionary dict, string key)
        => (Resolve(dict.Get(key)) as PdfName)?.Value;

    /// <summary>A dictionary entry as an array, following an indirect reference.</summary>
    public PdfArray? ResolveArray(PdfObject? obj)
        => Resolve(obj) as PdfArray;

    private static bool IsWhitespace(byte b) =>
        b == ' ' || b == '\t' || b == '\r' || b == '\n' || b == '\0' || b == '\f';

    private static bool IsDigit(byte b) =>
        b >= '0' && b <= '9';

    private static bool IsDelimiter(byte b) =>
        b == '(' || b == ')' || b == '<' || b == '>' ||
        b == '[' || b == ']' || b == '{' || b == '}' ||
        b == '/' || b == '%';
}
