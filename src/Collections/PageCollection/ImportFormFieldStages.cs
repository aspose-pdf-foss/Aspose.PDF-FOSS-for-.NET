using System.Collections;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf;

public sealed partial class PageCollection
{
    /// <summary>Page form-field import: one widget annotation of the source page imported into the acroform.</summary>
    private bool ImportFormFieldAnnotation(FormFieldImportState im, int i)
    {
        im.annotObj = im.annots[i];
        var annotDict = ResolveForImport(im.annotObj);
        if (annotDict is null) return true;
        im.annotDict = annotDict;

        im.subtype = im.annotDict.GetName("Subtype");
        if (im.subtype != "Widget") return true;

        var partialName = GetFieldPartialName(im.annotDict);

        // If no /T in clone (Parent was stripped), look up from source
        if (string.IsNullOrEmpty(partialName) && im.srcAnnots is not null && i < im.srcAnnots.Count)
        {
            var srcAnnotDict = im.sourceReader.ResolveDict(im.srcAnnots[i]);
            if (srcAnnotDict is not null)
                partialName = GetFullFieldName(srcAnnotDict, im.sourceReader);
        }

        if (string.IsNullOrEmpty(partialName)) return true;
        im.partialName = partialName;

        // A foreign widget with a /T of its own below a field (Conumber's kid "2") keeps its place in
        // its tree: the field nodes above it are cloned once and it hangs under them.
        // (a widget the source form lists at its top, whatever /Parent it also names, is a top-level field there)
        if (im.sourceReader != _reader && im.srcAnnots is not null && i < im.srcAnnots.Count
            && im.sourceReader.ResolveDict(im.srcAnnots[i]) is { } namedKid
            && namedKid.Get("T") is not null && namedKid.Get("Parent") is PdfIndirectRef
            && !ListedAtTheTopOfTheSourceForm(im, im.srcAnnots[i])
            && im.annotObj is PdfIndirectRef namedKidRef
            && HangUnderClonedParents(im, namedKid, namedKidRef))
            return true;

        im.srcParentNum = null;
        if (im.sourceReader != _reader && im.srcAnnots is not null && i < im.srcAnnots.Count
            && im.sourceReader.ResolveDict(im.srcAnnots[i]) is { } srcWidget
            && srcWidget.Get("T") is null
            && srcWidget.Get("Parent") is PdfIndirectRef srcParentRef)
            im.srcParentNum = srcParentRef.ObjectNumber;
        // (an owner whose field was taken out of /Fields since - a page import undone - is forgotten)
        if (im.srcParentNum is int parentNum
            && im.owners.TryGetValue(parentNum, out var owner)
            && !ListedInFields(owner.fieldRef, im.fieldsArr))
        {
            im.owners.Remove(parentNum);
            owner = default;
        }
        if (im.srcParentNum is int ownedNum
            && im.owners.TryGetValue(ownedNum, out owner)
            && im.annotObj is PdfIndirectRef kidRef)
        {
            // The field imported first was a merged field-widget; the moment a
            // second widget arrives it becomes a PURE field whose kids are ALL its
            // widgets (the first one included) - a radio group's Value setter walks
            // /Kids for the option state, so the first widget must be a kid too.
            if (!owner.promoted)
            {
                owner = PromoteImportedWidgetToField(owner, im.fieldsArr);
                im.owners[ownedNum] = owner;
            }
            im.annotDict.Remove("T");
            im.annotDict.Set("Parent", owner.fieldRef);
            ((PdfArray)owner.fieldDict.Get("Kids")!).Add(kidRef);
            return true;
        }

        // Set the name on the cloned Widget so it becomes a standalone field
        im.annotDict.Set("T", new PdfString(Compat.Latin1.GetBytes(im.partialName)));

        // For same-source multi-widget fields: skip if same name already exists
        // (same field appearing on multiple pages within one document)
        if (MergeWidgetIntoExistingField(im, i)) return true;
        im.existingNames.Add(im.partialName);

        // Copy field properties from parent chain if missing on the Widget
        if (im.srcAnnots is not null && i < im.srcAnnots.Count)
        {
            var srcAnnotDict = im.sourceReader.ResolveDict(im.srcAnnots[i]);
            if (srcAnnotDict is not null)
                CopyFieldPropertiesFromParent(srcAnnotDict, im.sourceReader, im.annotDict);
        }

        // Add to AcroForm /Fields
        im.fieldsArr.Add(im.annotObj);
        if (im.srcParentNum is int ownedParentNum && im.annotObj is PdfIndirectRef fieldRef)
            im.owners[ownedParentNum] = (fieldRef, im.annotDict, im.fieldsArr.Count - 1, false);
        return true;
    }

    /// <summary>The cloned widget <paramref name="kidRef"/> joins the clones of the source field nodes above
    /// <paramref name="srcWidget"/> - made on first use, top node first, the top one listed in /Fields. False
    /// when the /Parent names no node the reader can resolve: the widget is then a field of its own.</summary>
    private bool HangUnderClonedParents(FormFieldImportState im, PdfDictionary srcWidget, PdfIndirectRef kidRef)
    {
        var clones = _importedFieldParents.GetValue(im.sourceReader, _ => new Dictionary<int, (PdfIndirectRef, PdfDictionary)>());
        var chain = new List<(int Num, PdfDictionary Dict)>();
        var parentRef = srcWidget.Get("Parent") as PdfIndirectRef;
        // (a /Parent chain that comes back to a node it visited ends there)
        while (parentRef is not null && im.sourceReader.ResolveDict(parentRef) is { } parentDict
            && !chain.Exists(node => node.Num == parentRef.ObjectNumber))
        {
            chain.Insert(0, (parentRef.ObjectNumber, parentDict));
            parentRef = parentDict.Get("Parent") as PdfIndirectRef;
        }
        if (chain.Count == 0) return false;
        // (a tree whose top was taken out of /Fields since is cloned afresh)
        if (clones.TryGetValue(chain[0].Num, out var top) && !ListedInFields(top.Item1, im.fieldsArr))
            foreach (var (num, _) in chain) clones.Remove(num);
        (PdfIndirectRef Ref, PdfDictionary Dict)? above = null;
        foreach (var (num, dict) in chain)
        {
            if (!clones.TryGetValue(num, out var clone))
            {
                clone = CloneFieldNode(im, dict, above);
                clones[num] = clone;
            }
            above = clone;
        }
        im.annotDict.Set("Parent", above!.Value.Ref);
        ((PdfArray)above.Value.Dict.Get("Kids")!).Add(kidRef);
        // The cloned nodes above only NAME the kid: what it inherited from the source chain -
        // the field type, flags, value, appearance string - it carries itself, so a form read
        // back counts it as the field it is, as the source's own reader does.
        CopyFieldPropertiesFromParent(srcWidget, im.sourceReader, im.annotDict);
        return true;
    }

    /// <summary>A field node of the source cloned into this document as a NAMING node - its /T and the names
    /// shown for it, an empty /Kids - linked under <paramref name="above"/> or, at the top, listed in /Fields
    /// under a name no other field has. The field properties go onto the kids it names.</summary>
    private (PdfIndirectRef Ref, PdfDictionary Dict) CloneFieldNode(FormFieldImportState im, PdfDictionary src,
        (PdfIndirectRef Ref, PdfDictionary Dict)? above)
    {
        var clone = new PdfDictionary();
        foreach (var key in new[] { "T", "TU", "TM" })
            if (src.Get(key) is { } value) clone.Set(key, im.sourceReader.Resolve(value) ?? value);
        clone.Set("Kids", new PdfArray());
        var num = ImportObjNumBase();
        _importedObjects.Add((num, clone));
        var cloneRef = new PdfIndirectRef(num, 0);
        if (above is { } parent)
        {
            clone.Set("Parent", parent.Ref);
            ((PdfArray)parent.Dict.Get("Kids")!).Add(cloneRef);
            return (cloneRef, clone);
        }
        var name = GetFieldPartialName(clone) ?? "";
        if (im.existingNames.Contains(name))
        {
            name = DeduplicateFieldName(name, im.existingNames);
            clone.Set("T", new PdfString(Compat.Latin1.GetBytes(name)));
        }
        im.existingNames.Add(name);
        im.fieldsArr.Add(cloneRef);
        return (cloneRef, clone);
    }

    /// <summary>Whether the source form's /Fields lists the widget <paramref name="srcAnnot"/> itself.</summary>
    private static bool ListedAtTheTopOfTheSourceForm(FormFieldImportState im, PdfObject srcAnnot)
    {
        if (srcAnnot is not PdfIndirectRef widgetRef) return false;
        var acro = im.sourceReader.ResolveDict(im.sourceReader.Catalog.Get("AcroForm"));
        if (im.sourceReader.Resolve(acro?.Get("Fields")) is not PdfArray fields) return false;
        foreach (var entry in fields)
            if (entry is PdfIndirectRef listed && listed.ObjectNumber == widgetRef.ObjectNumber) return true;
        return false;
    }

    /// <summary>Whether the field <paramref name="fieldRef"/> still stands in the form's /Fields.</summary>
    private static bool ListedInFields(PdfIndirectRef fieldRef, PdfArray fieldsArr)
    {
        foreach (var entry in fieldsArr)
            if (entry is PdfIndirectRef listed && listed.ObjectNumber == fieldRef.ObjectNumber) return true;
        return false;
    }

    /// <summary>Page form-field import: a source field tree from another reader cloned into this document.</summary>
    private void ImportCrossReaderFieldTree(FormFieldImportState im)
    {
        if (im.sourceReader != _reader
            && im.sourceReader.ResolveDict(im.sourceReader.Catalog.Get("AcroForm")) is { } srcAcro)
        {
            if (im.acroForm.Get("DA") is null && srcAcro.Get("DA") is PdfString srcDa)
                im.acroForm.Set("DA", srcDa);
            if (im.sourceReader.ResolveDict(srcAcro.Get("DR")) is { } srcDr)
            {
                var remapDr = GetOrCreateCloneCache(im.sourceReader);
                var destDr = _reader.ResolveDict(im.acroForm.Get("DR"));
                if (destDr is null)
                {
                    im.acroForm.Set("DR", RemapObject(srcDr, im.sourceReader, remapDr));
                }
                else if (im.sourceReader.ResolveDict(srcDr.Get("Font")) is { } srcDrFonts)
                {
                    // Merge font aliases that don't collide with existing ones.
                    var destFonts = _reader.ResolveDict(destDr.Get("Font"));
                    if (destFonts is null)
                    {
                        destFonts = new PdfDictionary();
                        destDr.Set("Font", destFonts);
                    }
                    foreach (var alias in srcDrFonts.Keys)
                    {
                        if (destFonts.ContainsKey(alias)) continue;
                        var entry = srcDrFonts.Get(alias);
                        if (entry is not null)
                            destFonts.Set(alias, RemapObject(entry, im.sourceReader, remapDr));
                    }
                }
            }
        }
    }
}
