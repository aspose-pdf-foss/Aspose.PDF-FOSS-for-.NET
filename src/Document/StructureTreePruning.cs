using Aspose.Pdf.Core;

namespace Aspose.Pdf;

public sealed partial class Document
{
    /// <summary>Where the content an item of the structure tree marks lies, once pages were removed.</summary>
    private enum StructPagePresence
    {
        /// <summary>The item names no page: an element with no content and no page of its own.</summary>
        None,
        /// <summary>Some of its content lies on a page that is kept.</summary>
        Kept,
        /// <summary>All of its content lies on removed pages.</summary>
        Removed,
    }

    /// <summary>
    /// After pages were removed, take out of the logical structure every element whose content lay only on
    /// the removed pages: an office export tags each paragraph, span and figure of every page, and each such
    /// element names its page, so the tree alone keeps the whole source's elements in a part split off it.
    /// The kept elements lose the children and marked-content references on removed pages, and the parent
    /// tree and ID tree lose their entries for the elements taken out. Returns the object numbers of the
    /// elements taken out, so the save's reachability walk can treat them as cut points like the removed
    /// pages (an outline item's /SE or another element's /Ref may still name one).
    /// </summary>
    private HashSet<int> PruneStructureTreeToKeptPages(HashSet<int> keptPages)
    {
        var removedElements = new HashSet<int>();
        var structRoot = _reader.ResolveDict(_reader.Catalog.Get("StructTreeRoot"));
        if (structRoot is null) return removedElements;

        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        PruneStructKids(structRoot, keptPages, removedElements, seen, isRoot: true);
        if (removedElements.Count == 0) return removedElements;

        PruneStructTreeMap(structRoot, "ParentTree", "Nums", removedElements);
        PruneStructTreeMap(structRoot, "IDTree", "Names", removedElements);
        return removedElements;
    }

    /// <summary>Where the content of <paramref name="owner"/> (the structure root or an element) lies; its
    /// /K loses the items on removed pages unless the whole element goes, which its parent then drops.</summary>
    private StructPagePresence PruneStructKids(PdfDictionary owner, HashSet<int> keptPages,
        HashSet<int> removedElements, HashSet<PdfDictionary> seen, bool isRoot)
    {
        if (!seen.Add(owner)) return StructPagePresence.None;

        // A marked-content id or object reference with no page of its own lies on its element's /Pg;
        // child elements state their own.
        var ownPage = isRoot ? null : owner.Get("Pg");
        var kids = _reader.Resolve(owner.Get("K"));
        List<PdfObject> items = kids switch
        {
            PdfArray array => array.ToList(),
            null or PdfNull => [],
            _ => [owner.Get("K")!],
        };

        var anyKept = false;
        var anyRemoved = false;
        var removedAt = new List<int>();
        for (var i = 0; i < items.Count; i++)
        {
            var presence = StructItemPresence(items[i], ownPage, keptPages, removedElements, seen);
            if (presence == StructPagePresence.Kept) anyKept = true;
            if (presence != StructPagePresence.Removed) continue;
            anyRemoved = true;
            removedAt.Add(i);
        }

        var result = anyKept ? StructPagePresence.Kept
            : anyRemoved || (items.Count == 0 && PagePresence(ownPage, keptPages) == StructPagePresence.Removed)
                ? StructPagePresence.Removed
                : StructPagePresence.None;

        // An element that goes as a whole is dropped by its parent; the root always stays.
        if (removedAt.Count > 0 && (result != StructPagePresence.Removed || isRoot))
        {
            if (kids is PdfArray kidArray)
            {
                for (var i = removedAt.Count - 1; i >= 0; i--)
                    kidArray.RemoveAt(removedAt[i]);
            }
            else
            {
                owner.Remove("K");
            }
        }
        return result;
    }

    /// <summary>Where one /K item lies: a marked-content id, a marked-content or object reference, or a
    /// child element (pruned in turn, and recorded as taken out when all of it lay on removed pages).</summary>
    private StructPagePresence StructItemPresence(PdfObject item, PdfObject? ownPage, HashSet<int> keptPages,
        HashSet<int> removedElements, HashSet<PdfDictionary> seen)
    {
        if (item is PdfInteger) return PagePresence(ownPage, keptPages);
        if (_reader.Resolve(item) is not PdfDictionary dict) return StructPagePresence.None;

        var type = dict.GetName("Type");
        if (type is "MCR" or "OBJR") return PagePresence(dict.Get("Pg") ?? ownPage, keptPages);

        var presence = PruneStructKids(dict, keptPages, removedElements, seen, isRoot: false);
        if (presence == StructPagePresence.Removed && item is PdfIndirectRef elementRef)
            removedElements.Add(elementRef.ObjectNumber);
        return presence;
    }

    /// <summary>Whether a /Pg names a kept page, a removed one, or no page at all.</summary>
    private StructPagePresence PagePresence(PdfObject? page, HashSet<int> keptPages)
    {
        if (page is not PdfIndirectRef pageRef) return StructPagePresence.None;
        if (keptPages.Contains(pageRef.ObjectNumber)) return StructPagePresence.Kept;
        return _reader.ResolveDict(pageRef)?.GetName("Type") == "Page"
            ? StructPagePresence.Removed
            : StructPagePresence.None;
    }

    /// <summary>Rewrite the number tree (/ParentTree) or name tree (/IDTree) under <paramref name="key"/> as
    /// one flat node without the elements taken out: an entry naming only such elements goes, and an array
    /// entry that also names kept ones holds null in their place.</summary>
    private void PruneStructTreeMap(PdfDictionary structRoot, string key, string entriesKey, HashSet<int> removedElements)
    {
        var tree = _reader.ResolveDict(structRoot.Get(key));
        if (tree is null) return;

        var entries = new PdfArray();
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        CollectStructTreeMapEntries(tree, entriesKey, removedElements, entries, seen);

        var flat = new PdfDictionary();
        flat.Set(entriesKey, entries);
        structRoot.Set(key, flat);
    }

    private void CollectStructTreeMapEntries(PdfDictionary node, string entriesKey, HashSet<int> removedElements,
        PdfArray entries, HashSet<PdfDictionary> seen)
    {
        if (!seen.Add(node)) return;

        if (_reader.Resolve(node.Get(entriesKey)) is PdfArray pairs)
        {
            for (var i = 0; i + 1 < pairs.Count; i += 2)
            {
                var value = pairs[i + 1];
                if (value is PdfIndirectRef single && removedElements.Contains(single.ObjectNumber)) continue;
                if (_reader.Resolve(value) is PdfArray elements)
                {
                    var kept = new PdfArray();
                    var anyKept = false;
                    foreach (var element in elements)
                    {
                        if (element is PdfIndirectRef r && removedElements.Contains(r.ObjectNumber))
                        {
                            kept.Add(PdfNull.Instance);
                            continue;
                        }
                        kept.Add(element);
                        anyKept |= element is not PdfNull;
                    }
                    if (!anyKept) continue;
                    value = kept;
                }
                entries.Add(pairs[i]);
                entries.Add(value);
            }
        }

        if (_reader.Resolve(node.Get("Kids")) is not PdfArray kids) return;
        foreach (var kid in kids)
        {
            if (_reader.ResolveDict(kid) is { } kidNode)
                CollectStructTreeMapEntries(kidNode, entriesKey, removedElements, entries, seen);
        }
    }
}
