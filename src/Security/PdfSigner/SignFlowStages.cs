using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Security;

public sealed partial class PdfSigner
{
    /// <summary>Patches the ByteRange, hashes the covered bytes with the resolved digest, signs the hash (a custom signer or the PKCS#7 builder), checks the reserved size and writes the hex signature into the placeholder.</summary>
    private static void EmbedSignature(SignFlowState sg)
    {
        // The bytes of the signed file that precede what the flow holds: the original, when it was left in its file.
        var before = sg.original?.Length ?? 0;
        sg.byteRange = new long[]
        {
            0,
            sg.contentsOffset,
            sg.contentsOffset + sg.contentsLength,
            before + sg.fileBytes.Length - (sg.contentsOffset + sg.contentsLength)
        };

        // Step 4: Patch the ByteRange in the signature value dict
        // Find and replace the placeholder ByteRange
        PatchByteRange(sg.fileBytes, sg.byteRange);

        sg.digest = CmsBuilder.ResolveDigest(
            sg.certificate.KeyKind, sg.options.Digest, DigestForSubFilter(sg.options.SubFilter));
        var signed = new SignedRanges(sg.original, sg.fileBytes, sg.byteRange);
        sg.hash = signed.Hash(sg.digest);

        sg.signatureBytes = CreateSignatureContentsFitting(signed, sg.hash, sg.certificate, sg.digest, sg.options, sg.contentsSize);

        if (sg.signatureBytes.Length > sg.contentsSize)
            throw sg.options.AvoidEstimating
                ? new SignatureLengthMismatchException(sg.signatureBytes.Length)
                : new InvalidOperationException(
                    $"Signature ({sg.signatureBytes.Length} bytes) exceeds reserved space ({sg.contentsSize} bytes). " +
                    "Increase SignatureOptions.ContentsSize.");

        sg.hexSignature = Compat.ToHexString(sg.signatureBytes);
        // Pad with zeros to fill the reserved space
        sg.hexSignature = sg.hexSignature.PadRight(sg.contentsSize * 2, '0');

        sg.hexBytes = Encoding.ASCII.GetBytes(sg.hexSignature);
        Array.Copy(sg.hexBytes, 0, sg.fileBytes, (int)(sg.contentsOffset - before) + 1, sg.hexBytes.Length);
    }

    /// <summary>Writes the updated catalog (AcroForm, a DocMDP Perms entry, a DSS with the certificate stream under LTV), then the cross-reference section and trailer of the incremental update.</summary>
    private static void WriteCatalogAndXref(SignFlowState sg)
    {
        sg.catalogRef = sg.trailer.Get("Root") as PdfIndirectRef;
        sg.catalogObjNum = sg.catalogRef?.ObjectNumber ?? 1;
        sg.catalogDict = CloneDict(sg.reader.Catalog);
        sg.catalogDict.Set("AcroForm", new PdfIndirectRef(sg.acroFormObjNum, 0));

        // Certifying signature: catalog /Perms /DocMDP points at the sig value.
        if (sg.options.DocMdpPermissions is not null)
        {
            var perms = new PdfDictionary();
            perms.Set("DocMDP", new PdfIndirectRef(sg.sigValObjNum, 0));
            sg.catalogDict.Set("Perms", perms);
        }

        // LTV: the signer's chain and its revocation standing go into a /DSS (Document Security
        // Store), so the signature stays verifiable after the certificates expire.
        if (sg.ltv is { } ltv)
            sg.catalogDict.Set("DSS", WriteDss(sg.ms, sg.offsets, sg.dssFirstObjNum, ltv, sg.reader.ResolveDict(sg.catalogDict.Get("DSS"))));

        sg.offsets[sg.catalogObjNum] = sg.ms.Position;
        WriteIndirectObject(sg.ms, sg.catalogObjNum, sg.catalogDict);

        sg.originalStartXref = OriginalStartXref(sg.pdfData, sg.original);
        WriteXRefAndTrailer(sg.ms, sg.offsets, sg.trailer, sg.nextObj, sg.originalStartXref);

        sg.fileBytes = sg.ms.ToArray();
    }

    /// <summary>When a direct (non-indirect) field is adopted, rewrites the first page's Annots so the adopted widget points at the new signature field object.</summary>
    private static void ReplaceAdoptedFieldAnnot(SignFlowState sg)
    {
        if (sg.adoptDirectField)
        {
            var annotPageRef = FindPageRef(sg.reader, 0);
            if (annotPageRef is not null && sg.reader.ResolveDict(annotPageRef) is { } annotPage
                && sg.reader.Resolve(annotPage.Get("Annots")) is PdfArray oldAnnotArr)
            {
                var newAnnots = new PdfArray();
                var replaced = false;
                foreach (var a in oldAnnotArr)
                {
                    if (!replaced && a is PdfDictionary ad
                        && (sg.reader.Resolve(ad.Get("T")) as PdfString)?.ToText() == sg.fieldName)
                    {
                        newAnnots.Add(new PdfIndirectRef(sg.sigFieldObjNum, 0));
                        replaced = true;
                        continue;
                    }
                    newAnnots.Add(a);
                }
                if (replaced)
                {
                    var newAnnotPage = CloneDict(annotPage);
                    newAnnotPage.Set("Annots", newAnnots);
                    sg.offsets[annotPageRef.ObjectNumber] = sg.ms.Position;
                    WriteIndirectObject(sg.ms, annotPageRef.ObjectNumber, newAnnotPage);
                }
            }
        }
    }

    /// <summary>Copies the original bytes and writes the signature value (with its contents placeholder), the signature field (with the banner appearance), the AcroForm and the banner objects, recording every offset.</summary>
    private static void WriteSignatureObjects(SignFlowState sg)
    {
        if (sg.original is null) sg.ms.Write(sg.pdfData);

        sg.sigValDict = BuildSignatureValueDict(sg.certificate, sg.options, sg.contentsSize);
        // An encrypted document's reader decrypts every string but /Contents: the signer's
        // text and a PKCS#1 /Cert are written encrypted, as the visible path writes them.
        if (sg.reader.Decryptor is { } decryptor)
            EncryptAppendedDict(decryptor, sg.sigValObjNum, sg.sigValDict);

        sg.sigFieldDict = sg.existingFieldDict is not null
            ? BuildUpdatedSignatureFieldDict(sg.existingFieldDict, sg.sigValObjNum)
            : BuildSignatureFieldDict(sg.fieldName, sg.sigValObjNum, sg.pageRef);
        if (sg.banner is { } bannerAp)
        {
            var apDict = new PdfDictionary();
            apDict.Set("N", new PdfIndirectRef(bannerAp.ApObjNum, 0));
            sg.sigFieldDict.Set("AP", apDict);
        }

        sg.acroFormDict = BuildAcroFormDict(sg.doc, sg.sigFieldObjNum,
            appendField: sg.existingFieldDict is null,
            replaceFieldNamed: sg.adoptDirectField ? sg.fieldName : null,
            reader: sg.doc.Reader);
        if (sg.reader.Decryptor is { } formDecryptor)
            EncryptAppendedDict(formDecryptor, sg.acroFormObjNum, sg.acroFormDict);

        sg.offsets = new Dictionary<int, long>();

        // Write sig value dict — we need to track the /Contents placeholder position
        sg.offsets[sg.sigValObjNum] = sg.ms.Position;
        (sg.sigValBytes, sg.contentsOffset, sg.contentsLength) = SerializeObject(sg.sigValObjNum, sg.sigValDict, sg.contentsSize);
        sg.ms.Write(sg.sigValBytes);

        // Adjust sg.contentsOffset to be relative to the full file
        sg.contentsOffset += sg.offsets[sg.sigValObjNum];

        // Write sig field
        sg.offsets[sg.sigFieldObjNum] = sg.ms.Position;
        WriteIndirectObject(sg.ms, sg.sigFieldObjNum, sg.sigFieldDict);

        // Write AcroForm
        sg.offsets[sg.acroFormObjNum] = sg.ms.Position;
        WriteIndirectObject(sg.ms, sg.acroFormObjNum, sg.acroFormDict);

        if (sg.existingFieldDict is null) LinkInvisibleWidgetToPage(sg);

        // The banner's own objects: the face, then the nested forms.
        if (sg.banner is { } bnObjs)
            foreach (var (num, dict, isStream) in bnObjs.Objects)
            {
                sg.offsets[num] = sg.ms.Position;
                if (isStream) WriteStreamObject(sg.ms, num, dict);
                else WriteIndirectObject(sg.ms, num, dict);
            }
    }

    /// <summary>A new widget is an annotation of its page (ISO 32000-1 12.5.2, Table 30), invisible or not:
    /// the page is rewritten with the widget added to its /Annots.</summary>
    private static void LinkInvisibleWidgetToPage(SignFlowState sg)
    {
        if (sg.pageRef is null || sg.reader.ResolveDict(sg.pageRef) is not { } pageDict) return;
        var page = CloneDict(pageDict);
        var annots = new PdfArray();
        if (sg.reader.Resolve(pageDict.Get("Annots")) is PdfArray oldAnnots)
            foreach (var annot in oldAnnots) annots.Add(annot);
        annots.Add(new PdfIndirectRef(sg.sigFieldObjNum, 0));
        page.Set("Annots", annots);
        if (sg.reader.Decryptor is { } decryptor)
            EncryptAppendedDict(decryptor, sg.pageRef.ObjectNumber, page);
        sg.offsets[sg.pageRef.ObjectNumber] = sg.ms.Position;
        WriteIndirectObject(sg.ms, sg.pageRef.ObjectNumber, page);
    }

    /// <summary>Resolves the field name, allocates the object numbers of the incremental update (value, field, AcroForm, DSS) around an existing field and builds the widget banner.</summary>
    private static void AllocateSignatureObjects(SignFlowState sg)
    {
        sg.fieldName = ResolveSignatureFieldName(sg.doc, sg.options.FieldName);

        sg.maxObj = 0;
        foreach (var objectNumber in sg.xref.Entries.Values.Select(entry => entry.ObjectNumber))
            if (objectNumber > sg.maxObj) sg.maxObj = objectNumber;
        sg.nextObj = sg.maxObj + 1;

        // If the document already contains a (blank) signature field with this
        // name, reuse it — update its /V in place rather than appending a
        // duplicate field. Otherwise allocate a fresh field object.
        var existingField = FindField(sg.doc, sg.fieldName);
        sg.existingFieldRef = existingField.Ref;
        sg.existingFieldDict = existingField.Dict;
        sg.adoptDirectField = sg.existingFieldRef is null && sg.existingFieldDict is not null;
        sg.pageRef = FindPageRef(sg.reader, Math.Max(0, sg.options.PageNumber - 1)) ?? FindPageRef(sg.reader, 0);

        sg.sigValObjNum = sg.nextObj++;
        sg.sigFieldObjNum = sg.existingFieldRef is not null
            ? sg.existingFieldRef.ObjectNumber
            : sg.nextObj++;
        sg.acroFormObjNum = sg.nextObj++;
        sg.ltv = sg.options.UseLtv ? LtvEvidence.Collect(sg.certificate.CertificateDer, sg.certificate.ChainDer, sg.options.RevocationTimeoutMs) : null;
        sg.dssFirstObjNum = sg.nextObj;
        sg.nextObj += sg.ltv?.Count ?? 0;

        sg.banner = sg.existingFieldDict is not null
            ? BuildBannerObjects(sg.existingFieldDict, sg.reader, sg.options, sg.certificate, sg.nextObj, sg.pageRef)
            : null;
        if (sg.banner is { } built) sg.nextObj = built.NextObj;
    }
}
