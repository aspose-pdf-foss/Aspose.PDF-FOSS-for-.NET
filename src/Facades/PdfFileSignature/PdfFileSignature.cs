using Aspose.Pdf.Forms;
using Aspose.Pdf.Security;

namespace Aspose.Pdf.Facades;

/// <summary>
/// Facade for signing and reading digital signatures in PDF documents.
/// Supports PKCS#7/CMS detached signatures with X.509 certificates.
/// </summary>
public sealed partial class PdfFileSignature : IDisposable
{
    private byte[]? _boundPdf;

    // A bound document that is read where it lies: its file, standing in for _boundPdf until
    // something needs the bytes as one array. Borrowed from the document, which keeps it open.
    private IO.PdfSource? _boundFile;

    // The revision a signature appended to _boundFile; the signed document is the two in a row.
    private byte[]? _appended;

    private string? _outputFile;
    private Document? _document;
    // Password the bound document was opened with, when it is encrypted — the
    // bound bytes are still encrypted, so re-opening them to read fields or to
    // sign/verify must authenticate again with this password.
    private string? _password;

    /// <summary>The bound document, lazily opened from the bound PDF bytes,
    /// for reading its fields / signatures.</summary>
    public Document Document => _document ??= _boundFile is not null && _appended is null
        ? Document.OpenSharing(_boundFile, _password)
        : OpenDoc(RequireBound());

    /// <summary>True when the bound document reports version 2.0 (header or
    /// catalog /Version override). Unopenable bytes are treated as non-2.0 so
    /// the signing pipeline surfaces its own error for them.</summary>
    /// <summary>True when the bound document carries a DocMDP certification that permits no
    /// signature: access level 1 (levels 2 and 3 permit signing), or a certification the file no
    /// longer matches (its byte range frames nothing here), which states no level that could be
    /// honoured. Unopenable bytes are treated as uncertified so the signing pipeline surfaces its
    /// own error for them.</summary>
    private bool BoundDocumentIsCertified()
    {
        try
        {
            return Document.NamesCertification()
                && Document.CertificationAccessLevel() is 0 or Document.NoChangesAccessLevel;
        }
        catch { return false; }
    }

    private bool BoundDocumentIsPdf20()
    {
        try { return Document.Version == "2.0"; }
        catch { return false; }
    }

    /// <summary>Open bound PDF bytes, re-authenticating with the captured
    /// password when the document is encrypted.</summary>
    /// <summary>The bound document, opened from its bytes - for the compromise detector.</summary>
    internal Document OpenBound() => OpenDoc(RequireBound());

    /// <summary>A document over <paramref name="data"/> - the bound bytes or a prefix of
    /// them - opened with the captured password when there is one.</summary>
    internal Document OpenBound(byte[] data) => OpenDoc(data);

    private Document OpenDoc(byte[] data)
        => _password is not null ? Document.Open(data, _password) : Document.Open(data);

    /// <summary>The bytes the facade is bound to.</summary>
    internal byte[] BoundBytes => RequireBound();

    public void Dispose() { _document?.Dispose(); _document = null; _boundPdf = null; _boundFile = null; _appended = null; }
    /// <summary>Releases the bound document and its data; same as <c>Dispose</c>.</summary>
    public void Close() => Dispose();

    /// <summary>Creates a signature facade with no document bound; call <c>BindPdf</c> before use.</summary>
    public PdfFileSignature() { }

    /// <summary>Creates a signature facade bound to the given document. Signatures removed through the facade are also removed from that document.</summary>
    public PdfFileSignature(Document document)
    {
        // A DOM-level Sign may already have produced signed revisions for this
        // document; signing continues from those bytes, not the original source.
        if (!BindFileOf(document))
            _boundPdf = document.PendingSignedBytes ?? document.Reader.RawData;
        _password = document.Reader.Password;
        _sourceDocument = document;
    }

    /// <summary>Binds the file of a document that reads it where it lies, in place of the file's
    /// bytes. False when the document holds its bytes, or already carries signed revisions.</summary>
    private bool BindFileOf(Document document)
    {
        _boundFile = null;
        _appended = null;
        if (document.PendingSignedBytes is not null || document.Reader?.UntouchedSource is not { } file) return false;
        _boundPdf = null;
        _boundFile = file;
        return true;
    }

    /// <summary>Creates a signature facade bound to the given document that <c>Save()</c> writes to <c>outputFile</c>.</summary>
    public PdfFileSignature(Document document, string outputFile)
        : this(document)
    {
        _outputFile = outputFile;
    }

    /// <summary>Creates a signature facade bound to the PDF file at the given path.</summary>
    public PdfFileSignature(string inputFile)
    {
        _boundPdf = File.ReadAllBytes(inputFile);
    }

    /// <summary>Creates a signature facade bound to the PDF file at <c>inputFile</c> that <c>Save()</c> writes to <c>outputFile</c>.</summary>
    public PdfFileSignature(string inputFile, string outputFile)
        : this(inputFile)
    {
        _outputFile = outputFile;
    }

    // The live document a Document-bound facade wraps (never owned, never
    // disposed here). Signature REMOVAL mirrors onto it so the caller's
    // document reflects the change — the facade semantics: remove through
    // the facade, then Save/Convert the same document as unsigned.
    private Document? _sourceDocument;

    /// <summary>Binds the PDF file at the given path.</summary>
    public void BindPdf(string inputFile)
    {
        _boundPdf = File.ReadAllBytes(inputFile);
    }

    /// <summary>Binds the PDF held in the given byte array.</summary>
    public void BindPdf(byte[] input)
    {
        _boundPdf = input;
    }

    /// <summary>Reads the whole stream (from the start when it is seekable) and binds that PDF. Throws when the stream is null.</summary>
    public void BindPdf(Stream inputStream)
    {
        if (inputStream is null) throw new ArgumentNullException(nameof(inputStream));
        if (inputStream.CanSeek) inputStream.Seek(0, SeekOrigin.Begin);
        using var ms = new MemoryStream();
        inputStream.CopyTo(ms);
        _boundPdf = ms.ToArray();
    }

    /// <summary>Binds the given document, using its original file bytes so existing signatures stay valid. Signatures removed through the facade are also removed from that document.</summary>
    public void BindPdf(Document document)
    {
        if (document is null) throw new ArgumentNullException(nameof(document));
        // Prefer the original on-disk bytes: re-serializing (ToArray) shifts
        // object offsets, so any existing signature's /ByteRange no longer
        // matches the data and verification breaks. Fall back to ToArray only
        // for in-memory documents that were never read from a source. A DOM-level
        // Sign's accumulated revisions take precedence over both.
        if (!BindFileOf(document))
            _boundPdf = document.PendingSignedBytes ?? document.Reader?.RawData ?? document.ToArray();
        _password ??= document.Reader?.Password;
        _sourceDocument = document;
    }

    /// <summary>Returns the field names of all signatures in the bound document.</summary>
    public IList<string> GetSignNames()
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        return Signature.EnumerateSignatures(doc)
            .Select(s => s.FieldName ?? "")
            .ToList();
    }

    /// <summary>Active signatures only when <paramref name="onlyActive"/> is true;
    /// otherwise returns every signature field that carries a /V value (matches
    /// the parameterless overload).</summary>
    public IList<string> GetSignNames(bool onlyActive)
    {
        // Active = signature is intact (last covered byte matches input length).
        // When false, return every signed field regardless of whether subsequent
        // incremental updates have invalidated the signature.
        var input = RequireBound();
        using var doc = OpenDoc(input);
        var names = new List<string>();
        foreach (var sig in Signature.EnumerateSignatures(doc))
        {
            if (sig.FieldName is null) continue;
            if (onlyActive)
            {
                if (sig.ByteRangeRaw is null || sig.ByteRangeRaw.Length < 4) continue;
                var coveredEnd = sig.ByteRangeRaw[2] + sig.ByteRangeRaw[3];
                if (coveredEnd != input.Length) continue;
            }
            names.Add(sig.FieldName);
        }
        return names;
    }

    /// <summary>All signed signature fields wrapped as <see cref="SignatureName"/>
    /// entries (the partial+full+HasSignature shape callers expect).</summary>
    public IList<SignatureName> GetSignatureNames()
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        return Signature.EnumerateSignatures(doc)
            .Select(s => BuildSignatureName(s.FieldName, hasSignature: true))
            .ToList();
    }

    /// <summary>Filter on signature activity — same predicate as
    /// <see cref="GetSignNames(bool)"/>.</summary>
    public IList<SignatureName> GetSignatureNames(bool onlyActive)
        => GetSignNames(onlyActive).Select(n => BuildSignatureName(n, hasSignature: true)).ToList();

    /// <summary>Names of signature fields that exist on the form but carry no
    /// signature value (/V entry absent). These are the placeholders ready
    /// to be signed via <see cref="Sign(int, string, string, string, bool, System.Drawing.Rectangle, Forms.Signature)"/>.</summary>
    public IList<string> GetBlankSignNames()
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        return EnumerateBlankSignatureFields(doc)
            .Select(f => f.FullName)
            .ToList();
    }

    public IList<SignatureName> GetBlankSignatureNames()
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        return EnumerateBlankSignatureFields(doc)
            .Select(f => BuildSignatureName(f.FullName, hasSignature: false))
            .ToList();
    }

    /// <summary>Revision index of the named signature (1-based) — counts
    /// signatures in the order they appear in the field tree.</summary>
    public int GetRevision(string signName)
    {
        if (string.IsNullOrEmpty(signName)) return 0;
        var input = RequireBound();
        using var doc = OpenDoc(input);
        var index = 0;
        foreach (var sig in Signature.EnumerateSignatures(doc))
        {
            index++;
            if (sig.FieldName == signName) return index;
        }
        return 0;
    }

    public int GetRevision(SignatureName signName)
        => signName is null ? 0 : GetRevision(signName.FullName);

    /// <summary>Total number of signatures present in the document (1-based
    /// max revision returned by <see cref="GetRevision(string)"/>).</summary>
    public int GetTotalRevision()
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        return Signature.EnumerateSignatures(doc).Count();
    }

    /// <summary>Whether the named signature covers the entire bound document
    /// (i.e. no incremental updates were appended after signing).</summary>
    public bool CoversWholeDocument(string signName) => IsCoversWholeDocument(signName);

    public bool CoversWholeDocument(SignatureName signName)
        => signName is not null && IsCoversWholeDocument(signName.FullName);

    /// <summary>Removes the value of the named signature, leaving an empty signature field. Does nothing when the name is null.</summary>
    public void RemoveSignature(SignatureName signName)
    {
        if (signName is not null) RemoveSignature(signName.FullName);
    }

    /// <summary>Removes the named signature: the whole signature field when <c>removeField</c> is true, otherwise only its value. Does nothing when the name is null.</summary>
    public void RemoveSignature(SignatureName signName, bool removeField)
    {
        if (signName is not null) RemoveSignature(signName.FullName, removeField);
    }

    /// <summary>Removes the value of the named signature, leaving an empty signature field. Throws when the signature certifies the document.</summary>
    public void RemoveSignature(string signName)
    {
        GuardCertificationRemoval(signName);
        var input = RequireBound();
        using var doc = OpenDoc(input);
        StripSignatureValue(doc, signName);
        _boundPdf = doc.ToArray();
        // A Document-bound facade removes the signature from the LIVE document
        // too: the caller then saves or converts that document as unsigned.
        if (_sourceDocument is not null) StripSignatureValue(_sourceDocument, signName);
    }

    /// <summary>Remove the signature value (<paramref name="removeField"/> false)
    /// or the entire signature field (true) by name.</summary>
    public void RemoveSignature(string signName, bool removeField)
    {
        GuardCertificationRemoval(signName);
        if (removeField)
        {
            var input = RequireBound();
            using var doc = OpenDoc(input);
            RemoveSignatureField(doc, signName);
            _boundPdf = doc.ToArray();
            if (_sourceDocument is not null) RemoveSignatureField(_sourceDocument, signName);
        }
        else
        {
            RemoveSignature(signName);
        }
    }

    public string? GetSignerName(SignatureName signName)
        => signName is null ? null : GetSignerName(signName.FullName);

    /// <summary>The name of who signed: the one the signature dictionary states, and - most signers state none -
    /// otherwise the common name of the certificate it was signed with, which is the name a reader shows.</summary>
    public string? GetSignerName(string signName)
    {
        var signature = FindSignature(signName);
        if (signature is null || !string.IsNullOrEmpty(signature.Authority)) return signature?.Authority;
        return CertificateCommonName(signName) ?? signature.Authority;
    }

    private string? CertificateCommonName(string signName)
    {
        try
        {
            using var stream = ExtractCertificate(signName);
            if (stream is null) return null;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            using var certificate = Compat.LoadCertificate(bytes);
            var name = certificate.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false);
            return string.IsNullOrEmpty(name) ? null : name;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    public string? GetReason(SignatureName signName)
        => signName is null ? null : GetReason(signName.FullName);

    public string? GetReason(string signName)
    {
        return FindSignature(signName)?.Reason;
    }

    public string? GetLocation(SignatureName signName)
        => signName is null ? null : GetLocation(signName.FullName);

    public string? GetLocation(string signName)
    {
        return FindSignature(signName)?.Location;
    }

    public string? GetContactInfo(SignatureName signName)
        => signName is null ? null : GetContactInfo(signName.FullName);

    public string? GetContactInfo(string signName)
    {
        return FindSignature(signName)?.ContactInfo;
    }

    public DateTime GetDateTime(SignatureName signName)
        => signName is null ? DateTime.MinValue : GetDateTime(signName.FullName);

    public DateTime GetDateTime(string signName)
    {
        return FindSignature(signName)?.Date ?? DateTime.MinValue;
    }

    public bool IsCoversWholeDocument(string signName)
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        var sig = Signature.EnumerateSignatures(doc)
            .FirstOrDefault(s => s.FieldName == signName);
        if (sig?.ByteRangeRaw is null || sig.ByteRangeRaw.Length < 4)
            return false;

        // A signature covers the whole document only when its /ByteRange starts at the
        // very beginning of the file (offset 0) AND its second segment reaches the end,
        // excluding just the /Contents hex gap. Content appended after signing leaves
        // start2+len2 short of the file length; a tampered range crafted with a non-zero
        // start so that start2+len2 happens to equal the length (e.g. [106 … len 0]) is
        // likewise rejected here.
        var br = sig.ByteRangeRaw;
        var coveredEnd = br[2] + br[3];
        return br[0] == 0 && coveredEnd == input.Length;
    }

    public void RemoveSignatures()
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        StripSignatureValue(doc, null);
        _boundPdf = doc.ToArray();
        if (_sourceDocument is not null) StripSignatureValue(_sourceDocument, null);
    }

    public bool IsContainSignature()
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        return Signature.HasAny(doc);
    }

    /// <summary>
    /// True when the bound document is certified — i.e. carries a signature
    /// whose /V dict has a /Reference array containing a /TransformMethod
    /// /DocMDP entry (PDF spec §12.8.2.2).
    /// </summary>
    public bool IsCertified
    {
        get
        {
            var input = RequireBound();
            using var doc = OpenDoc(input);
            var form = doc.Form;
            if (form is null) return false;
            foreach (var formField in form.Fields)
            {
                if (formField.Type != Forms.FieldType.Signature) continue;
                var sigDict = doc.Reader.ResolveDict(formField.Dict.Get("V"));
                if (sigDict is null) continue;
                var refs = doc.Reader.Resolve(sigDict.Get("Reference")) as Aspose.Pdf.Core.PdfArray;
                if (refs is null) continue;
                foreach (var refObj in refs)
                {
                    var refDict = doc.Reader.ResolveDict(refObj);
                    if (refDict is null) continue;
                    var transformMethod = refDict.GetName("TransformMethod");
                    if (transformMethod == "DocMDP") return true;
                }
            }
            return false;
        }
    }

    /// <summary>Refuse to remove a certification (DocMDP) signature — doing so
    /// would break the document's certification. This throws a
    /// <see cref="PdfException"/>; approval signatures remain removable.</summary>
    private void GuardCertificationRemoval(string signName)
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        var form = doc.Form;
        if (form is null) return;
        foreach (var field in form.Fields)
        {
            if (field.Type != Forms.FieldType.Signature) continue;
            if (field.FullName != signName && field.PartialName != signName) continue;
            var sigDict = doc.Reader.ResolveDict(field.Dict.Get("V"));
            var refs = doc.Reader.Resolve(sigDict?.Get("Reference")) as Aspose.Pdf.Core.PdfArray;
            if (refs is null) continue;
            foreach (var refObj in refs)
            {
                var refDict = doc.Reader.ResolveDict(refObj);
                if (refDict?.GetName("TransformMethod") == "DocMDP")
                    throw new PdfException(
                        $"Signature '{signName}' certifies the document (DocMDP) and cannot be removed; removal would break the certification.");
            }
        }
    }

    /// <summary>Returns true when the bound document contains at least one signature.</summary>
    public bool ContainsSignature() => IsContainSignature();

    /// <summary>A signing error that <see cref="Sign(int, string, string, string, bool, System.Drawing.Rectangle, Forms.Signature)"/>
    /// records but defers to <see cref="Save(string)"/> — the
    /// incompatible-algorithm check surfaces when the document is written.</summary>
    private Exception? _deferredSignException;

    /// <summary>Writes the bound document, including any signatures added or removed, to the given file.</summary>
    public void Save(string outputFile)
    {
        if (_deferredSignException is not null) throw _deferredSignException;
        if (_appended is not null)
        {
            // Onto the very file the document reads, room is made for the new file and the old bytes read on.
            if (_sourceDocument is not null)
            {
                _sourceDocument.WriteFile(outputFile, WriteAppendedTo);
                return;
            }
            using var file = new FileStream(outputFile, FileMode.Create, FileAccess.Write);
            WriteAppendedTo(file);
            return;
        }
        var input = RequireBound();
        File.WriteAllBytes(outputFile, input);
    }

    /// <summary>Writes the bound document, including any signatures added or removed, to the stream and rewinds the stream when it is seekable.</summary>
    public void Save(Stream outputStream)
    {
        if (_deferredSignException is not null) throw _deferredSignException;
        if (_appended is not null)
        {
            WriteAppendedTo(outputStream);
            if (outputStream.CanSeek) outputStream.Position = 0;
            return;
        }
        var input = RequireBound();
        outputStream.Write(input, 0, input.Length);
        // A seekable output is left rewound so callers can read
        // the signed bytes back without seeking.
        if (outputStream.CanSeek) outputStream.Position = 0;
    }

    /// <summary>Save the bound (possibly signed) document to the
    /// <c>outputFile</c> argument from the ctor. Throws
    /// <see cref="InvalidOperationException"/> when constructed without one.</summary>
    public void Save()
    {
        if (string.IsNullOrEmpty(_outputFile))
            throw new InvalidOperationException("No output file is set. Use Save(string) or Save(Stream), or construct the facade with an output file path.");
        Save(_outputFile);
    }

    // ── Sign / Certify / SetCertificate ──────────────────────────────

    private Security.PdfCertificate? _certificate;

    /// <summary>Path to an image used as the visible signature appearance
    /// graphic. When set, subsequent Sign calls embed the image into the
    /// /AP /N form XObject.</summary>
    public string SignatureAppearance
    {
        get => _signatureAppearanceFile ?? string.Empty;
        set => _signatureAppearanceFile = value;
    }
    private string? _signatureAppearanceFile;

    /// <summary>Stream of bytes for the visible signature appearance
    /// graphic. Takes precedence over <see cref="SignatureAppearance"/>
    /// when both are set.</summary>
    public Stream? SignatureAppearanceStream { get; set; }

    /// <summary>Whether the document's signatures can be validated long after their certificates expire: the
    /// catalog carries a /DSS (Document Security Store), and for every signature it holds what clears the signer's
    /// chain - each certificate under an authority has that authority's OCSP answer or revocation list there, up
    /// to a self-issued certificate, which needs none; nor does a certificate that names no responder and no list,
    /// for which no such word can exist.</summary>
    /// <remarks>
    /// A store alone is not enough: a signature whose certificate names where its standing is published, stored
    /// with no word from there, is one a reader reports as "not LTV enabled" - and this property said the opposite.
    /// </remarks>
    public bool IsLtvEnabled
    {
        get
        {
            var input = RequireBound();
            using var doc = OpenDoc(input);
            var reader = doc.Reader;
            if (reader.ResolveDict(reader.Catalog.Get("DSS")) is not { } store) return false;
            var certificates = StoredStreams(reader, store, "Certs");
            var ocspAnswers = StoredStreams(reader, store, "OCSPs");
            var crls = StoredStreams(reader, store, "CRLs");
            foreach (var sig in Signature.EnumerateSignatures(doc))
            {
                var held = sig.ContentsRaw is not null ? Security.CmsParser.GetCertificatesDer(sig.ContentsRaw) : new List<byte[]>();
                if (held.Count == 0 && sig.CertRaw is { Count: > 0 } pkcs1Certs) held = pkcs1Certs;
                var signer = (sig.ContentsRaw is not null ? Security.CmsParser.GetSignerCertificateDer(sig.ContentsRaw) : null)
                             ?? held.FirstOrDefault();
                if (signer is null) return false;
                if (!Security.LtvEvidence.Clears(signer, held.Concat(certificates).ToList(), ocspAnswers, crls)) return false;
            }
            return true;
        }
    }

    /// <summary>The data of the streams a security store lists under <paramref name="key"/>.</summary>
    private static List<byte[]> StoredStreams(IO.PdfReader reader, Core.PdfDictionary store, string key)
    {
        var data = new List<byte[]>();
        if (reader.Resolve(store.Get(key)) is not Core.PdfArray listed) return data;
        foreach (var entry in listed)
            if (reader.ResolveStream(entry) is { } stream) data.Add(reader.DecodeStream(stream));
        return data;
    }

    private byte[] RequireBound()
    {
        if (_boundPdf is null && _boundFile is not null) LoadBoundFile();
        return _boundPdf ?? throw new InvalidOperationException(
            "No PDF is bound. Call BindPdf() first.");
    }

    /// <summary>The bound file - and the revision appended to it - loaded as one array, for the
    /// work that reads the bound document's bytes.</summary>
    private void LoadBoundFile()
    {
        var file = _boundFile!;
        var appended = _appended ?? [];
        if (file.Length + appended.Length > IO.PdfSource.LargestWholeFile)
            throw new NotSupportedException(
                "The file is larger than 2 GB; this operation needs the whole file in memory.");
        var whole = new byte[file.Length + appended.Length];
        if (file.Read(0, whole, 0, (int)file.Length) != file.Length)
            throw new IOException("The bound file could not be read to its end.");
        appended.CopyTo(whole, file.Length);
        _boundPdf = whole;
        _boundFile = null;
        _appended = null;
    }

    /// <summary>Writes the bound file and the revision appended to it to <paramref name="output"/>, copying the file in pieces.</summary>
    private void WriteAppendedTo(Stream output)
    {
        _boundFile!.CopyTo(output, 0, _boundFile.Length);
        output.Write(_appended!, 0, _appended!.Length);
    }

    private Signature? FindSignature(string fieldName)
    {
        var input = RequireBound();
        using var doc = OpenDoc(input);
        return Signature.EnumerateSignatures(doc)
            .FirstOrDefault(s => s.FieldName == fieldName);
    }

    private static SignatureName BuildSignatureName(string? fullName, bool hasSignature)
    {
        fullName ??= string.Empty;
        var dot = fullName.LastIndexOf('.');
        var name = dot >= 0 ? fullName.Substring(dot + 1) : fullName;
        return new SignatureName(fullName, name, hasSignature);
    }

    private static IEnumerable<(string FullName, Forms.Field Field)> EnumerateBlankSignatureFields(Document doc)
    {
        var form = doc.Form;
        if (form is null) yield break;
        foreach (var field in form.Fields)
        {
            if (field.Type != Forms.FieldType.Signature) continue;
            if (field.Dict.ContainsKey("V")) continue;
            yield return (field.FullName ?? string.Empty, field);
        }
    }

    private static void RemoveSignatureField(Document doc, string fullName)
    {
        var form = doc.Form;
        if (form is null) return;
        for (var i = 0; i < form.Count; i++)
        {
            var field = form.Fields[i];
            if (field.Type != Forms.FieldType.Signature) continue;
            if (field.FullName != fullName) continue;
            // Strip the value first; field removal from the catalog /Fields
            // array is not currently wired through Form, so settle for clearing
            // the field's dict (any subsequent reader sees an empty signature
            // field rather than a stale signed one).
            field.Dict.Remove("V");
            field.Dict.Remove("Kids");
            field.Dict.Remove("T");
            return;
        }
    }

    /// <summary>Dirty-mark a stripped dict so an incremental save persists the
    /// /V removal (a facade-internal full re-serialize doesn't need it, but the
    /// live source document the caller saves afterwards does).</summary>
    private static void MarkStripDirty(Document doc, Core.PdfDictionary dict)
    {
        var num = doc.FindObjectNumber(dict);
        if (num > 0) doc.MarkDirty(num, dict);
    }

    private static void StripSignatureValue(Document doc, string? fieldName)
    {
        var form = doc.Form;
        if (form is null) return;

        foreach (var field in form.Fields)
        {
            if (field.Type != Forms.FieldType.Signature) continue;
            if (fieldName is not null && field.FullName != fieldName) continue;

            field.Dict.Remove("V");
            MarkStripDirty(doc, field.Dict);
            var kids = doc.Reader.Resolve(field.Dict.Get("Kids")) as Core.PdfArray;
            if (kids is not null)
            {
                foreach (var kid in kids)
                {
                    var kidDict = doc.Reader.ResolveDict(kid);
                    if (kidDict is null) continue;
                    kidDict.Remove("V");
                    MarkStripDirty(doc, kidDict);
                }
            }
        }
    }
}
