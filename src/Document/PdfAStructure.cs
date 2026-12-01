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
    // The standard structure types of PDF 1.4 (ISO 32000 / 19005-1 §6.8.3.4) —
    // a structure element whose /S is outside this set must role-map to one.
    private static readonly HashSet<string> StandardStructureTypes = new(StringComparer.Ordinal)
    {
        "Document", "Part", "Art", "Sect", "Div", "BlockQuote", "Caption", "TOC",
        "TOCI", "Index", "NonStruct", "Private", "P", "H", "H1", "H2", "H3", "H4",
        "H5", "H6", "L", "LI", "Lbl", "LBody", "Table", "TR", "TH", "TD", "Span",
        "Quote", "Note", "Reference", "BibEntry", "Code", "Link", "Figure",
        "Formula", "Form",
    };

    /// <summary>Declare the document tagged and clear any suspect marking: /MarkInfo
    /// /Marked true, and /Suspects false when the file states one. A conversion that is
    /// about to make a document accessible says so in the catalog, and a region the producer
    /// once flagged as suspect is no longer one after the structure is repaired.</summary>
    private void MarkAsTagged()
    {
        var markInfo = _reader.ResolveDict(_reader.Catalog.Get("MarkInfo"));
        if (markInfo is null)
        {
            markInfo = new PdfDictionary();
            _reader.Catalog.Set("MarkInfo", markInfo);
        }
        markInfo.Set("Marked", PdfBoolean.True);
        if (markInfo.Get("Suspects") is not null) markInfo.Set("Suspects", PdfBoolean.False);
    }

    // PDF 1.4, which PDF/A-1 is written against, defines /Marked alone; the later parts sit on
    // a PDF that also defines the other two.
    private static readonly string[] PartOneMarkInfoEntries = ["Marked"];
    private static readonly string[] MarkInfoEntries = ["Marked", "UserProperties", "Suspects"];

    /// <summary>The mark information dictionary keeps only the entries the target's PDF
    /// defines: a producer's private flag beside /Marked is one a validator rejects.</summary>
    private void DropNonStandardMarkInfoEntries(string? part)
    {
        if (_reader.ResolveDict(_reader.Catalog.Get("MarkInfo")) is not { } markInfo) return;
        var standard = part == "1" ? PartOneMarkInfoEntries : MarkInfoEntries;
        foreach (var key in markInfo.Keys.Where(k => !standard.Contains(k)).ToList())
            markInfo.Remove(key);
    }

    /// <summary>The language a structure tree built by the auto-tagger is given when the
    /// document states none.</summary>
    private const string DefaultTaggingLanguage = "en-US";

    /// <summary>PDF/UA-1 wants the natural language of all text determinable. A tree the
    /// auto-tagger has just built states none on its elements, so a document whose catalog
    /// states no language either is given the default one; a language the document already
    /// states is kept.</summary>
    private void StateTaggingLanguage()
    {
        if (_reader.Resolve(Catalog.Get("Lang")) is PdfString stated && stated.ToText().Trim().Length > 0)
            return;
        Catalog.Set("Lang", new PdfString(Compat.Latin1.GetBytes(DefaultTaggingLanguage)));
    }

    /// <summary>Report each distinct structure type used in the tree that is
    /// neither standard nor role-mapped (following /RoleMap chains) to a
    /// standard type — the clause-6.8.3.4 vocabulary, which parts 2 and 3 number
    /// 6.7.3.4.</summary>
    private void ReportUnmappedStructureTypes(PdfDictionary structRoot,
        PdfFormatConversionOptions options, string part)
    {
        var roleMap = _reader.ResolveDict(structRoot.Get("RoleMap"));
        bool MapsToStandard(string type)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var cur = type;
            while (seen.Add(cur))
            {
                if (StandardStructureTypes.Contains(cur)) return true;
                if (roleMap is null || roleMap.GetName(cur) is not { } mapped) return false;
                cur = mapped;
            }
            return false; // circular map never reaches a standard type
        }

        var reported = new HashSet<string>(StringComparer.Ordinal);
        void Walk(PdfObject? node, int depth)
        {
            if (depth > 64 || _reader.ResolveDict(node) is not { } dict) return;
            if (dict.GetName("S") is { } s && !reported.Contains(s) && !MapsToStandard(s))
            {
                reported.Add(s);
                options.ConversionLog.Add(new PdfAViolation
                {
                    Rule = "StructureRoleMap",
                    Clause = part == "1" ? "6.8.3.4" : "6.7.3.4",
                    Description = $"Non-standard structure type '{s}' not mapped to functionally equivalent standard type",
                });
            }
            var kids = _reader.Resolve(dict.Get("K"));
            if (kids is PdfArray arr)
                foreach (var k in arr) Walk(k, depth + 1);
            else if (kids is PdfDictionary or PdfIndirectRef)
                Walk(kids, depth + 1);
        }
        Walk(structRoot, 0);
    }

    /// <summary>The content problems a conversion reports - the implementation limits of parts 1 and 2, a shown
    /// .notdef glyph in parts 2 and 3 - found the same way for a validation, which changes nothing. The .notdef
    /// shows are the conversion's to settle: once it has run on this document, what it left of them (a show that
    /// mixes CID 0 with visible text) stands as its repaired state, as the cross-reference rule does.</summary>
    internal List<PdfAViolation> ReportContentProblems(string part)
    {
        var log = new List<PdfAViolation>();
        if (part is "1" or "2") CheckImplementationLimits(log, part, repairReals: false);
        if (part is "2" or "3" && !PdfAConversionApplied) ReportNotdefGlyphReferences(log, rememberFonts: false);
        return log;
    }

    /// <summary>The implementation limits of PDF/A-1 and PDF/A-2, logged into <paramref name="log"/>; a conversion
    /// also repairs the out-of-range reals of PDF/A-1 (<paramref name="repairReals"/>), a validation only reports.</summary>
    private void CheckImplementationLimits(List<PdfAViolation> log, string part, bool repairReals)
    {
        // Probed thresholds: effective q/Q nesting caps at 28 (the page's depth at
        // the Do, plus one implicit save entering the form, plus the form's own
        // depth); show strings cap at 32767 characters for PDF/A-1 and 16383 for
        // PDF/A-2; object-level reals cap at ±32767 when they carry a fraction.
        const int maxNesting = 28;
        var maxString = part == "1" ? 32767 : 16383;
        var clause = part == "1" ? "6.1.12" : "6.1.13";

        void AddNesting() => log.Add(new PdfAViolation
        {
            Rule = "ImplementationLimits",
            Clause = clause,
            Convertable = false,
            Description = "Maximum number of q/Q operators nesting levels exceeded",
        });
        void AddString() => log.Add(new PdfAViolation
        {
            Rule = "ImplementationLimits",
            Clause = clause,
            Convertable = false,
            Description = "The PDF string object length is larger that allowed by implementation limits",
        });
        // PDF/A-1 also caps an array at 8191 elements; a flat page tree of ten thousand pages is
        // where a document meets it. What counts is the tree the save writes (one flat node unless
        // PageNodesToBalancedTree asked for nodes), not the one the file was read with.
        if (part == "1" && PlannedRootKidCount() > MaxPdfA1ArrayLength)
            log.Add(new PdfAViolation
            {
                Rule = "ImplementationLimits",
                Clause = clause,
                Convertable = false,
                Description = "The PDF array exceeds implementation limits",
            });
        foreach (var page in Pages)
        {
            int maxDepth, depthAtFirstDo;
            try { (maxDepth, depthAtFirstDo) = ScanOperatorLimits(page.Contents, maxString, AddString); }
            catch { continue; /* unparsable content: no limits verdict for this page */ }
            if (maxDepth > maxNesting) AddNesting();

            var forms = page.Resources.Forms;
            for (var i = 1; i <= forms.Count; i++)
            {
                var form = forms[i];
                int fMax;
                try { (fMax, _) = ScanOperatorLimits(form.Contents, maxString, AddString); }
                catch { continue; }
                // Call-chain contribution: the page depth where the form is invoked
                // plus the implicit graphics-state save on entering the XObject.
                if (depthAtFirstDo + 1 + fMax > maxNesting) AddNesting();

                if (part == "1" && repairReals)
                    FlagAndFixFormOutOfRangeReals(form, clause, log);
            }
        }
    }

    private const int MaxPdfA1ArrayLength = 8191;
    private const int IccColourSpaceOffset = 16;
    private const int IccColourSpaceLength = 4;

    /// <summary>The channel count of the colour space an ICC profile's header names (GRAY 1, RGB/Lab/XYZ 3,
    /// CMYK 4); null for a profile too short to tell or a space not listed.</summary>
    internal static int? IccChannels(byte[] profile)
    {
        if (profile.Length < IccColourSpaceOffset + IccColourSpaceLength) return null;
        return System.Text.Encoding.ASCII.GetString(profile, IccColourSpaceOffset, IccColourSpaceLength) switch
        {
            "GRAY" => 1,
            "RGB " or "Lab " or "XYZ " => 3,
            "CMYK" => 4,
            _ => null,
        };
    }

    /// <summary>Each output intent profile whose /N differs from its header's channel count, with that count.</summary>
    internal IEnumerable<(PdfStream profile, int channels)> MislabelledOutputProfiles()
    {
        if (_reader.Resolve(Catalog.Get("OutputIntents")) is not PdfArray intents) yield break;
        foreach (var item in intents)
        {
            var profile = _reader.ResolveStream(_reader.ResolveDict(item)?.Get("DestOutputProfile"));
            if (profile?.Dict.Get("N") is null) continue;
            byte[] bytes;
            try { bytes = _reader.DecodeStream(profile); }
            catch { continue; }
            if (IccChannels(bytes) is { } channels && channels != profile.Dict.GetInt("N"))
                yield return (profile, channels);
        }
    }

    private void RepairOutputIntentProfileChannels(PdfFormatConversionOptions options)
    {
        foreach (var (profile, channels) in MislabelledOutputProfiles().ToList())
        {
            options.ConversionLog.Add(new PdfAViolation
            {
                Rule = "OutputIntent",
                Clause = "6.2.2",
                Convertable = true,
                Description = "The number of channels in DestOutputProfile mismatches its colour space.",
            });
            profile.Dict.Set("N", new PdfInteger(channels));
            if (profile.ObjectNumber > 0) MarkDirty(profile.ObjectNumber, profile);
        }
    }

    /// <summary>The deepest q/Q nesting over the operators and the depth at the first Do, with
    /// <paramref name="overlongString"/> called for every Tj whose text exceeds
    /// <paramref name="maxString"/>. The operators are scanned by name, their lines not kept,
    /// and a show string is parsed in full only when its literal is long enough to exceed the
    /// limit, since escapes and hex pairs only shorten the text it decodes to.</summary>
    private static (int maxDepth, int depthAtFirstDo) ScanOperatorLimits(OperatorCollection contents, int maxString, Action overlongString)
    {
        int depth = 0, maxDepth = 0, depthAtFirstDo = 0;
        var sawDo = false;
        contents.ScanOperators(op =>
        {
            switch (op.Name)
            {
                case "q":
                    depth++;
                    if (depth > maxDepth) maxDepth = depth;
                    break;
                case "Q":
                    depth--;
                    break;
                case "Do" when !sawDo:
                    sawDo = true;
                    depthAtFirstDo = depth;
                    break;
                case "Tj" when op.NameAt - 2 > maxString:
                    if (TypedOperatorParser.Parse(op.Line) is Aspose.Pdf.Operators.ShowText st && st.Text is { } t && t.Length > maxString)
                        overlongString();
                    break;
            }
        });
        return (maxDepth, depthAtFirstDo);
    }

    /// <summary>PDF/A-1 object-level real check: a numeric in the form XObject's
    /// dictionary arrays (BBox / Matrix) whose magnitude exceeds 32767 while carrying
    /// a non-zero fraction is logged (convertable) and repaired by truncating the
    /// fraction toward zero.</summary>
    private void FlagAndFixFormOutOfRangeReals(XForm form, string clause, List<PdfAViolation> log)
    {
        const double maxReal = 32767;
        var flagged = false;
        foreach (var key in new[] { "BBox", "Matrix" })
        {
            if (_reader.Resolve(form.StreamDict.Get(key)) is not PdfArray arr) continue;
            for (var i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not PdfReal r) continue;
#pragma warning disable S1244 // integrality test - exact by definition
                if (Math.Abs(r.Value) <= maxReal || r.Value == Math.Truncate(r.Value)) continue;
#pragma warning restore S1244
                arr.ReplaceAt(i, new PdfReal(Math.Truncate(r.Value)));
                flagged = true;
            }
        }
        if (flagged)
            log.Add(new PdfAViolation
            {
                Rule = "ImplementationLimits",
                Clause = clause,
                Description = "Real value is outside the implementation limits",
            });
    }

    /// <summary>ISO 19005-1 clause 6.1.11: a PDF/A-1 file embeds no file. The embedded-files
    /// name tree goes, and with it the catalog entries that exist only to present or relate
    /// embedded files: the associated-files array and the portfolio. A tree that lists no
    /// file is an empty key and goes whatever the action; under ConvertErrorAction.None
    /// files stay and the conversion reports failure.</summary>
    private void RemoveEmbeddedFilesForPartOne(PdfAConvertState pa)
    {
        var names = _reader.ResolveDict(_reader.Catalog.Get("Names"));
        var hasTree = names?.ContainsKey("EmbeddedFiles") ?? false;
        if (!hasTree && !_reader.Catalog.ContainsKey("AF")) return;

        var tree = _reader.ResolveDict(names?.Get("EmbeddedFiles"));
        var holdsFiles = _reader.Resolve(_reader.Catalog.Get("AF")) is PdfArray { Count: > 0 }
            || (tree is not null && (tree.ContainsKey("Kids")
                || _reader.Resolve(tree.Get("Names")) is PdfArray { Count: > 0 }));
        if (holdsFiles)
        {
            pa.options.ConversionLog.Add(new PdfAViolation
            {
                Rule = "EmbeddedFiles",
                Clause = "6.1.11",
                Description = "The key 'EmbeddedFiles' is prohibited for PDF object Names",
                Convertable = pa.strip,
            });
            if (!pa.strip) return;
        }

        names?.Remove("EmbeddedFiles");
        if (names is not null && !names.Keys.Any()) _reader.Catalog.Remove("Names");
        _reader.Catalog.Remove("AF");
        _reader.Catalog.Remove("Collection");
        _embeddedFiles = null; // collection re-materialises from the tree
    }

    /// <summary>Move a FileAttachment annotation's embedded payload into the
    /// document's EmbeddedFiles name tree (used when PDF/A-4 conversion strips the
    /// annotation itself). With <paramref name="pdfOnly"/> (PDF/A-4) non-PDF payloads
    /// are ignored; PDF/A-4e permits any file type, so everything migrates.</summary>
    private void MigrateFileAttachmentToEmbeddedFiles(PdfDictionary annotDict, bool pdfOnly)
    {
        var fs = _reader.ResolveDict(annotDict.Get("FS"));
        var ef = fs is null ? null : _reader.ResolveDict(fs.Get("EF"));
        var stream = ef is null ? null : _reader.ResolveStream(ef.Get("F"));
        if (fs is null || stream is null) return;
        byte[] data;
        try { data = _reader.DecodeStream(stream, stream.ObjectNumber, stream.Generation); }
        catch { return; }
        if (pdfOnly && (data.Length < 5 || data[0] != (byte)'%' || data[1] != (byte)'P'
            || data[2] != (byte)'D' || data[3] != (byte)'F')) return;
        var name = (_reader.Resolve(fs.Get("UF")) as PdfString)?.ToText()
            ?? (_reader.Resolve(fs.Get("F")) as PdfString)?.ToText() ?? "attachment.pdf";
        var desc = (_reader.Resolve(annotDict.Get("Contents")) as PdfString)?.ToText();
        try
        {
            AddEmbeddedFile(name, data, desc);
            _embeddedFiles = null; // collection re-materialises from the tree
        }
        catch { /* best-effort */ }
    }

    /// <summary>Convert every embedded PDF attachment to PDF/A-2B in place (ISO 19005-2
    /// §6.9 allows only PDF/A attachments). Non-PDF attachments and attachments whose
    /// conversion fails are left untouched. The embedded-file stream keeps its object;
    /// only its bytes (and /Params /Size) are replaced.</summary>
    /// <summary>Report (and under Delete remove) the /AS key of every
    /// optional-content configuration dictionary — prohibited by ISO 19005-2
    /// §6.9. One clause-6.9 problem per offending configuration.</summary>
    private void ReportProhibitedOptionalContentAS(PdfFormatConversionOptions options, bool strip)
    {
        var ocProps = _reader.ResolveDict(_reader.Catalog.Get("OCProperties"));
        if (ocProps is null) return;

        void CheckConfig(PdfObject? cfgObj)
        {
            if (_reader.ResolveDict(cfgObj) is not { } cfg || !cfg.ContainsKey("AS")) return;
            options.ConversionLog.Add(new Optimization.PdfAViolation
            {
                Rule = "OptionalContentAS",
                Clause = "6.9",
                Description = "The key 'AS' is prohibited for the optional content configuration dictionary",
                Convertable = strip,
            });
            if (strip) cfg.Remove("AS");
        }

        CheckConfig(ocProps.Get("D"));
        if (_reader.Resolve(ocProps.Get("Configs")) is PdfArray configs)
            foreach (var c in configs)
                CheckConfig(c);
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
            if (data.Length < 5 || data[0] != (byte)'%' || data[1] != (byte)'P'
                || data[2] != (byte)'D' || data[3] != (byte)'F')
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

            try
            {
                using var src = new MemoryStream(data);
                using var child = new Document(src);
                var childOpts = new PdfFormatConversionOptions(
                    Stream.Null, PdfFormat.PDF_A_2B, ConvertErrorAction.Delete);
                if (!child.Convert(childOpts)) continue;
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
    }

    /// <summary>Write the ZUGFeRD 1.0 XMP extension schema — the invoice-identification
    /// properties (DocumentType/DocumentFileName/Version/ConformanceLevel) in the
    /// <c>zf</c> namespace plus its pdfaExtension schema description. Validation of the
    /// ZUGFeRD profile requires this block; a PDF/A-3 file without it is not an invoice.</summary>
    private void ApplyZugferdXmp(XmpMetadata meta)
    {
        const string zfUri = "urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#";
        meta.SetExtensionSchema("zf", zfUri, "ZUGFeRD PDFA Extension Schema");

        // The associated invoice XML gives the DocumentFileName; the first embedded
        // .xml attachment is the invoice per the associated-files tagging above.
        string? invoiceName = null;
        var embedded = EmbeddedFiles;
        for (var i = 1; i <= embedded.Count && invoiceName is null; i++)
            if (embedded[i].Name is { } n && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                invoiceName = System.IO.Path.GetFileName(n);

        if (string.IsNullOrEmpty(meta["zf:DocumentType"]))
            meta["zf:DocumentType"] = "INVOICE";
        if (string.IsNullOrEmpty(meta["zf:Version"]))
            meta["zf:Version"] = "1.0";
        if (string.IsNullOrEmpty(meta["zf:ConformanceLevel"]))
            meta["zf:ConformanceLevel"] = "BASIC";
        if (string.IsNullOrEmpty(meta["zf:DocumentFileName"]) && invoiceName is not null)
            meta["zf:DocumentFileName"] = invoiceName;
    }

    /// <summary>Tag the document's embedded files as ZUGFeRD/factur-x associated files: the
    /// invoice XML gets <c>/AFRelationship /Alternative</c> and the <c>text/xml</c> MIME
    /// subtype, and every embedded-file spec is referenced from the catalog <c>/AF</c> array
    /// (PDF 2.0 §7.11.3 associated files).</summary>
    private void ApplyZugferdAssociatedFiles()
    {
        // The public EmbeddedFiles collection holds FileSpecification objects that are
        // decoupled from the on-disk spec dictionaries (Add() copies the bytes in), so tag
        // those instances too — callers read MIMEType/AFRelationship back through them.
        var embedded = EmbeddedFiles;
        for (var i = 1; i <= embedded.Count; i++)
        {
            var spec = embedded[i];
            if (spec.Name is { } n && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(spec.MIMEType)) spec.MIMEType = "text/xml";
                if (spec.AFRelationship == AFRelationship.None)
                    spec.AFRelationship = AFRelationship.Alternative;
            }
        }

        var names = _reader.ResolveDict(_reader.Catalog.Get("Names"));
        var efTree = names is not null ? _reader.ResolveDict(names.Get("EmbeddedFiles")) : null;
        var arr = efTree is not null ? _reader.Resolve(efTree.Get("Names")) as PdfArray : null;
        if (arr is null) return;

        var afArray = _reader.Resolve(_reader.Catalog.Get("AF")) as PdfArray ?? new PdfArray();
        var present = new HashSet<int>();
        foreach (var item in afArray)
            if (item is PdfIndirectRef r) present.Add(r.ObjectNumber);

        for (var i = 0; i + 1 < arr.Count; i += 2)
        {
            var key = (_reader.Resolve(arr[i]) as PdfString)?.ToText() ?? string.Empty;
            var fsRef = arr[i + 1];
            var fsDict = ResolveFileSpecification(fsRef);
            if (fsDict is null) continue;

            // The invoice XML is the alternative representation of the document's content.
            if (key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                fsDict.Set("AFRelationship", new PdfName("Alternative"));
                var ef = _reader.ResolveDict(fsDict.Get("EF"));
                var stream = ef is not null ? _reader.ResolveStream(ef.Get("F")) : null;
                stream?.Dict.Set("Subtype", new PdfName("text/xml"));
            }

            if (fsRef is PdfIndirectRef fr && present.Add(fr.ObjectNumber))
                afArray.Add(fsRef);
        }

        if (afArray.Count > 0)
            _reader.Catalog.Set("AF", afArray);
    }

    /// <summary>Tag every embedded file as a PDF/A-3 associated file (ISO 19005-3 §6.9):
    /// specs get <c>/AFRelationship /Unspecified</c> when none is declared, embedded-file
    /// streams get a MIME <c>/Subtype</c> (<c>application/pdf</c> when nothing better is
    /// known), and the catalog <c>/AF</c> array references every spec.</summary>
    private void ApplyPdfA3AssociatedFiles()
    {
        const string defaultSubtype = "application/pdf";

        // The public EmbeddedFiles collection holds FileSpecification objects that are
        // decoupled from the on-disk spec dictionaries (Add() copies the bytes in), so
        // tag those instances too — callers read MIMEType/AFRelationship back through them.
        var embedded = EmbeddedFiles;
        for (var i = 1; i <= embedded.Count; i++)
        {
            var spec = embedded[i];
            if (string.IsNullOrEmpty(spec.MIMEType)) spec.MIMEType = defaultSubtype;
            if (spec.AFRelationship == AFRelationship.None)
                spec.AFRelationship = AFRelationship.Unspecified;
        }

        var names = _reader.ResolveDict(_reader.Catalog.Get("Names"));
        var efTree = names is not null ? _reader.ResolveDict(names.Get("EmbeddedFiles")) : null;
        var arr = efTree is not null ? _reader.Resolve(efTree.Get("Names")) as PdfArray : null;
        // The files of the file attachments the conversion kept are associated files as well.
        var attachments = _attachmentFileSpecs;
        _attachmentFileSpecs = null;
        if (arr is null && attachments is null) return;

        var afArray = _reader.Resolve(_reader.Catalog.Get("AF")) as PdfArray ?? new PdfArray();
        var present = new HashSet<int>();
        foreach (var item in afArray)
            if (item is PdfIndirectRef r) present.Add(r.ObjectNumber);

        var specs = new List<PdfObject>();
        for (var i = 0; arr is not null && i + 1 < arr.Count; i += 2) specs.Add(arr[i + 1]);
        if (attachments is not null) specs.AddRange(attachments);
        foreach (var fsRef in specs)
        {
            var fsDict = ResolveFileSpecification(fsRef);
            if (fsDict is null) continue;

            if (fsDict.Get("AFRelationship") is null)
                fsDict.Set("AFRelationship", new PdfName("Unspecified"));
            var ef = _reader.ResolveDict(fsDict.Get("EF"));
            var stream = ef is not null ? _reader.ResolveStream(ef.Get("F")) : null;
            if (stream is not null && stream.Dict.GetName("Subtype") is null)
                stream.Dict.Set("Subtype", new PdfName(defaultSubtype));

            if (fsRef is PdfIndirectRef fr && present.Add(fr.ObjectNumber))
                afArray.Add(fsRef);
        }

        if (afArray.Count > 0)
            _reader.Catalog.Set("AF", afArray);
    }

    /// <summary>PDF/UA-1: the logical structure hangs off a single Document
    /// root element. When a tagged document's structure tree has exactly one
    /// top-level element with a different role, retag it to Document. Trees
    /// with several top-level elements are left alone.</summary>
    /// <summary>PDF 2.0 deprecates the SHA-1 signature handlers (ISO 32000-2
    /// §12.8.3.2: adbe.pkcs7.sha1) and the raw PKCS#1 handler (adbe.x509.rsa_sha1):
    /// a v_2_0 conversion unlinks such a signature from its field — the field's /V
    /// is removed so the field reads as unsigned, while the orphaned signature
    /// dictionary itself is left behind (measured: the
    /// output still carries the /Type/Sig dict but the field's /V is
    /// gone and Signature reads null after reload). Removal is unconditional —
    /// these are stripped under the default ErrorAction too.</summary>
    private void RemoveDeprecatedSignatureHandlers()
    {
        var form = Form;
        if (form is null) return;
        foreach (var field in form.Fields)
        {
            if (field.Type != FieldType.Signature) continue;
            var sigDict = _reader.ResolveDict(field.Dict.Get("V"));
            if (sigDict is null) continue;
            var subFilter = sigDict.GetName("SubFilter");
            if (subFilter is "adbe.pkcs7.sha1" or "adbe.x509.rsa_sha1")
                field.Dict.Remove("V");
        }
    }

    private void RetagStructRootAsDocument()
    {
        var structRoot = _reader.ResolveDict(_reader.Catalog.Get("StructTreeRoot"));
        if (structRoot is null) return;
        var k = _reader.Resolve(structRoot.Get("K"));
        var rootElem = k switch
        {
            PdfDictionary d => d,
            PdfArray { Count: 1 } arr => _reader.Resolve(arr[0]) as PdfDictionary,
            _ => null,
        };
        if (rootElem is null) return;
        if (rootElem.GetName("Type") is not (null or "StructElem")) return;
        if (rootElem.GetName("S") != "Document")
            rootElem.Set("S", new PdfName("Document"));
    }

    /// <summary>
    /// Removes non-signature widget annotations from all pages and the AcroForm /Fields array.
    /// Signature fields (/FT=Sig) are preserved because they are valid in PDF/A.
    /// Walks each page's /Annots, then prunes /AcroForm/Fields to match.
    /// </summary>
    /// <summary>Make an AcroForm PDF/A-conformant without destroying it: the
    /// fields all stay interactive; only /NeedAppearances goes (appearance
    /// streams must carry the rendering). Prohibited widget actions are already
    /// stripped by the per-page annotation pass.</summary>
    private void MakeFormFieldsPdfACompliant()
    {
        var acroForm = _reader.ResolveDict(_reader.Catalog.Get("AcroForm"));
        acroForm?.Remove("NeedAppearances");
    }

    /// <summary>
    /// Remove PDF/A compliance identification from XMP metadata.
    /// </summary>
    public void RemovePdfaCompliance()
    {
        // Clear the in-memory tracker so IsPdfaCompliant / PdfFormat reflect the removal.
        _lastConvertedFormat = null;
        if (Metadata is null) return;
        Metadata.Remove("pdfaid:part");
        Metadata.Remove("pdfaid:conformance");
    }

    /// <summary>The form's fields carry actions of their own, apart from their widgets on the pages: a
    /// calculation or format script sits in the /AA of the field, which no page lists. Each prohibited one
    /// is logged, and removed when the conversion strips.</summary>
    private void RemoveProhibitedFieldActions(PdfFormatConversionOptions options, bool strip)
    {
        var form = _reader.ResolveDict(_reader.Catalog.Get("AcroForm"));
        if (form is null || _reader.Resolve(form.Get("Fields")) is not PdfArray roots) return;
        var visited = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<PdfObject>(roots);
        while (stack.Count > 0)
        {
            var field = _reader.ResolveDict(stack.Pop());
            if (field is null || !visited.Add(field)) continue;
            if (IsProhibitedAction(field.Get("A"), options) && strip) field.Remove("A");
            if (_reader.ResolveDict(field.Get("AA")) is { } additional)
            {
                var prohibited = additional.Keys.Where(key => IsProhibitedAction(additional.Get(key), options)).ToList();
                if (strip) foreach (var key in prohibited) additional.Remove(key);
                if (strip && !additional.Keys.Any()) field.Remove("AA");
            }
            if (_reader.Resolve(field.Get("Kids")) is PdfArray kids)
                foreach (var kid in kids) stack.Push(kid);
        }
    }

    private bool IsProhibitedAction(PdfObject? value, PdfFormatConversionOptions options)
    {
        var type = _reader.ResolveDict(value)?.GetName("S");
        if (type is null || !ConvertProhibitedActionTypes.Contains(type)) return false;
        options.ConversionLog.Add(new PdfAViolation
        {
            Rule = "ActionType",
            Description = $"Action type '{type}' is not allowed in PDF/A",
        });
        return true;
    }

    private static readonly HashSet<string> ConvertProhibitedActionTypes = new(StringComparer.Ordinal)
    {
        "Launch", "Sound", "Movie", "ResetForm", "ImportData", "JavaScript",
    };

    private static readonly HashSet<string> ConvertProhibitedAnnotationSubtypes = new(StringComparer.Ordinal)
    {
        "FileAttachment", "Sound", "Movie", "3D",
    };

    // PDF/A-1 (ISO 19005-1) is based on PDF 1.4 and allows only the annotation
    // subtypes listed in §6.5.3. The PDF 1.5+ types below are therefore prohibited
    // when converting to PDF/A-1 specifically (they ARE permitted in PDF/A-2/3, so
    // this set is applied only for the 1A/1B targets).
    private static readonly HashSet<string> PdfA1ProhibitedAnnotationSubtypes = new(StringComparer.Ordinal)
    {
        "Polygon", "PolyLine", "Caret", "Screen", "Watermark", "Redact", "RichMedia", "Projection",
    };

    /// <summary>Strip the document-level JavaScript name tree (<c>/Names /JavaScript</c>),
    /// logging it as removed prohibited content. The emptied /Names dictionary is dropped.</summary>
    private void RemoveDocumentJavaScript(PdfFormatConversionOptions options)
    {
        var names = _reader.ResolveDict(_reader.Catalog.Get("Names"));
        if (names?.Get("JavaScript") is null) return;
        options.ConversionLog.Add(new PdfAViolation
        {
            Rule = "JavaScript",
            Description = "Document-level JavaScript is not allowed in the target format",
        });
        names.Remove("JavaScript");
        if (!names.Keys.Any())
            _reader.Catalog.Remove("Names");
    }

    private void RemoveProhibitedCatalogActions(PdfFormatConversionOptions options, bool strip)
    {
        // Check OpenAction
        var openActionObj = _reader.Catalog.Get("OpenAction");
        if (openActionObj is not null)
        {
            var openAction = _reader.ResolveDict(openActionObj);
            if (openAction is not null)
            {
                var actionType = openAction.GetName("S");
                if (actionType is not null && ConvertProhibitedActionTypes.Contains(actionType))
                {
                    options.ConversionLog.Add(new PdfAViolation
                    {
                        Rule = "ActionType",
                        Description = $"Action type '{actionType}' is not allowed in PDF/A",
                    });
                    if (strip)
                    {
                        _reader.Catalog.Remove("OpenAction");
                    }
                }
            }
        }

        // Check AA (Additional Actions) on catalog
        var aa = _reader.ResolveDict(_reader.Catalog.Get("AA"));
        if (aa is not null)
        {
            var keysToRemove = new List<string>();
            foreach (var key in aa.Keys)
            {
                var actionDict = _reader.ResolveDict(aa.Get(key));
                if (actionDict is null) continue;
                var actionType = actionDict.GetName("S");
                if (actionType is not null && ConvertProhibitedActionTypes.Contains(actionType))
                {
                    options.ConversionLog.Add(new PdfAViolation
                    {
                        Rule = "ActionType",
                        Description = $"Action type '{actionType}' is not allowed in PDF/A",
                    });
                    keysToRemove.Add(key);
                }
            }
            if (strip)
            {
                foreach (var key in keysToRemove)
                    aa.Remove(key);
                if (!aa.Keys.Any())
                    _reader.Catalog.Remove("AA");
            }
        }
    }

    private void FixAnnotationsForPdfA(Page page, PdfFormatConversionOptions options, bool fix, bool strip)
    {
        var fa = new PdfAAnnotationFixState();
        fa.page = page;
        fa.options = options;
        fa.fix = fix;
        fa.strip = strip;
        fa.annotsObj = _reader.Resolve(fa.page.Dict.Get("Annots"));
        if (fa.annotsObj is not PdfArray annotsArr) return;

        fa.isPdfA1 = fa.options.Format is PdfFormat.PDF_A_1A or PdfFormat.PDF_A_1B;

        fa.indicesToRemove = new List<int>();

        for (var i = 0; i < annotsArr.Count; i++)
        {
            if (!FixAnnotationForPdfA(fa, annotsArr, i)) break;
        }

        // Remove prohibited annotations (reverse order to preserve indices)
        if (fa.strip && fa.indicesToRemove.Count > 0)
        {
            for (var i = fa.indicesToRemove.Count - 1; i >= 0; i--)
            {
                annotsArr.RemoveAt(fa.indicesToRemove[i]);
            }
            if (annotsArr.Count == 0)
                fa.page.Dict.Remove("Annots");
        }
    }

    /// <summary>True when /OutputIntents already carries a /GTS_PDFA1 intent.
    /// The PDF/A conversion must add one otherwise — a source with only a PDF/X
    /// (GTS_PDFX) intent still fails the validator's PDF/A output-intent gate.</summary>
    private bool HasPdfAOutputIntentInCatalog()
    {
        if (_reader.Resolve(_reader.Catalog.Get("OutputIntents")) is not PdfArray arr)
            return false;
        foreach (var item in arr)
            if (_reader.ResolveDict(item)?.GetName("S") == "GTS_PDFA1")
                return true;
        return false;
    }

    private static bool PageHasDeviceDependentParagraphs(Page page)
    {
        // DOM paragraphs flushed by Save() that emit a DeviceRGB/CMYK/Gray image XObject.
        // Walks user-added paragraphs (page.Paragraphs) — Image, ImageStamp.
        foreach (var p in page.Paragraphs)
        {
            switch (p)
            {
                case Image:
                case ImageStamp:
                    return true;
            }
        }
        return false;
    }

    private bool PageHasDeviceDependentColors(Page page)
    {
        var resources = _reader.ResolveDict(page.Dict.Get("Resources"));
        if (resources is null) return false;

        var xObjectDict = _reader.ResolveDict(resources.Get("XObject"));
        if (xObjectDict is null) return false;

        foreach (var xobjKey in xObjectDict.Keys)
        {
            var xobj = _reader.Resolve(xObjectDict.Get(xobjKey));

            PdfDictionary? xobjDict = null;
            if (xobj is PdfStream stream)
                xobjDict = stream.Dict;
            else if (xobj is PdfDictionary dict)
                xobjDict = dict;

            if (xobjDict is null) continue;

            var subtype = xobjDict.GetName("Subtype");
            if (subtype != "Image") continue;

            var csObj = xobjDict.Get("ColorSpace");
            if (csObj is PdfName csName && csName.Value is "DeviceRGB" or "DeviceCMYK" or "DeviceGray")
            {
                return true;
            }
        }

        return false;
    }

    private void AddPdfXOutputIntent(PdfFormatConversionOptions options)
    {
        var outputIntentDict = new PdfDictionary();
        outputIntentDict.Set("Type", new PdfName("OutputIntent"));
        outputIntentDict.Set("S", new PdfName("GTS_PDFX"));

        // X-4's default condition is CGATS TR001 (probed 2026-08-28: converting
        // with no explicit OutputIntent writes OCI "CGATS TR001"); the older X
        // profiles keep the generic placeholder.
        // Without a profile of the caller's the inks are the library's own table's, which
        // follows a registered press condition: the intent names it and needs no profile.
        var ownProfile = options.IccProfileFileName is not null && File.Exists(options.IccProfileFileName);
        var oci = options.OutputIntent?.OutputConditionIdentifier
            ?? (options.TargetFormat == PdfFormat.PDF_X_4 ? "CGATS TR001" : ownProfile ? "Custom" : RegisteredPressCondition);
        outputIntentDict.Set("OutputConditionIdentifier",
            new PdfString(Compat.Latin1.GetBytes(oci)));
        outputIntentDict.Set("RegistryName",
#pragma warning disable S5332 // a namespace name or registry identifier, never fetched
            new PdfString(Compat.Latin1.GetBytes("http://www.color.org")));
#pragma warning restore S5332

        // Embed ICC profile if provided
        if (options.IccProfileFileName is not null && File.Exists(options.IccProfileFileName))
        {
            var iccData = File.ReadAllBytes(options.IccProfileFileName);
            var iccDict = new PdfDictionary();
            iccDict.Set("N", new PdfInteger(4)); // CMYK = 4 components
            iccDict.Set("Length", new PdfInteger(iccData.Length));
            var iccStream = new PdfStream(iccDict, iccData);
            var iccObjNum = AllocateObjectNumber();
            AddNewObject(iccObjNum, iccStream);
            outputIntentDict.Set("DestOutputProfile", new PdfIndirectRef(iccObjNum, 0));
            // A condition no registry names is described in words beside its profile.
            outputIntentDict.Set("Info", new PdfString(Compat.Latin1.GetBytes(Path.GetFileNameWithoutExtension(options.IccProfileFileName))));
        }

        var outputIntents = _reader.Resolve(_reader.Catalog.Get("OutputIntents")) as PdfArray;
        if (outputIntents is null)
        {
            outputIntents = new PdfArray();
            _reader.Catalog.Set("OutputIntents", outputIntents);
        }
        // Held DIRECT in the array (spec-valid), like the PDF/A intent: a
        // validation right after Convert must see the /S /GTS_PDFX entry, and a
        // pending indirect object isn't reachable through the reader.
        outputIntents.Add(outputIntentDict);
    }

    private void AddSrgbOutputIntent()
    {
        var outputIntentDict = new PdfDictionary();
        outputIntentDict.Set("Type", new PdfName("OutputIntent"));
        outputIntentDict.Set("S", new PdfName("GTS_PDFA1"));
        outputIntentDict.Set("OutputConditionIdentifier",
            new PdfString(Compat.Latin1.GetBytes(SrgbIccProfile.ConditionIdentifier)));
        outputIntentDict.Set("RegistryName",
#pragma warning disable S5332 // a namespace name or registry identifier, never fetched
            new PdfString(Compat.Latin1.GetBytes("http://www.color.org")));
#pragma warning restore S5332

        // The intent carries the profile it names (ISO 19005-1 6.2.2): device colours in the
        // file are only defined through it. The stream sits in the dictionary and the writer
        // gives it an object of its own.
        var profile = new PdfDictionary();
        profile.Set("N", new PdfInteger(SrgbIccProfile.Components));
        outputIntentDict.Set("DestOutputProfile", new PdfStream(profile, (byte[])SrgbIccProfile.Bytes.Clone()));

        var outputIntents = _reader.Resolve(_reader.Catalog.Get("OutputIntents")) as PdfArray;
        if (outputIntents is null)
        {
            outputIntents = new PdfArray();
            _reader.Catalog.Set("OutputIntents", outputIntents);
        }
        // Held DIRECT in the array (spec-valid) so an in-memory validation right
        // after Convert can see the /S /GTS_PDFA1 intent — a pending indirect
        // object isn't reachable through the reader until the document is saved.
        outputIntents.Add(outputIntentDict);
    }

    /// <summary>The page's /Resources dict, walking /Parent inheritance when the
    /// leaf carries none (PDF 32000 §7.7.3.4).</summary>
    private PdfDictionary? ResolveInheritedResources(PdfDictionary pageDict)
    {
        var node = pageDict;
        for (var depth = 0; node is not null && depth < 32; depth++)
        {
            if (_reader.ResolveDict(node.Get("Resources")) is { } res) return res;
            node = _reader.ResolveDict(node.Get("Parent"));
        }
        return null;
    }

    // The Info↔XMP descriptive mirror pairs whose text the conversion sanitizes.
    private static readonly string[] MirroredXmpTextKeys =
        ["dc:title", "dc:creator", "dc:description", "pdf:Keywords"];

    /// <summary>Replace characters the XML 1.0 grammar forbids (C0 controls other
    /// than tab/LF/CR, and the two non-characters U+FFFE/U+FFFF) with a space.
    /// Null stays null; a clean string is returned unchanged.</summary>
    private static string? SanitizeXmlText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        System.Text.StringBuilder? sb = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var invalid = (c < 0x20 && c is not ('\t' or '\n' or '\r')) || c >= 0xFFFE;
            if (invalid && sb is null) sb = new System.Text.StringBuilder(text, 0, i, text.Length);
            if (sb is not null) sb.Append(invalid ? ' ' : c);
        }
        return sb?.ToString() ?? text;
    }
}
