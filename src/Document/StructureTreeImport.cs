using System.Linq;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf;

public sealed partial class Document
{
    // The sources whose structure this document already took in: a second copy of their pages comes without it.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PdfReader, object> _structureTakenFrom = new();

    /// <summary>
    /// Take the logical structure of <paramref name="source"/> in with the pages just imported from it (the
    /// pages after <paramref name="pagesBefore"/>): its elements are copied with the pages and marked content
    /// they name and hung under this document's one Document element, its parent tree is appended to this
    /// document's under fresh keys, and the imported pages, their annotations and XObjects take those keys.
    /// Role map, class map and element ids come along where this document has none of the same name. Used by
    /// <c>PdfFileEditor.Concatenate</c> when <c>CopyLogicalStructure</c> is set.
    /// </summary>
    internal void MergeLogicalStructure(Document source, int pagesBefore)
    {
        if (source is null || ReferenceEquals(source, this)) return;
        var sourceRoot = source._reader.Catalog.Get("StructTreeRoot");
        if (source._reader.ResolveDict(sourceRoot) is null || _structureTakenFrom.TryGetValue(source._reader, out _))
        {
            DropImportedStructureKeys(pagesBefore);
            return;
        }
        _structureTakenFrom.Add(source._reader, this);

        var copied = Pages.ImportForeignGraph(sourceRoot!, source._reader);
        var copy = copied as PdfDictionary ?? _reader.ResolveDict(copied);
        if (copy is null) return;

        var root = EnsureStructTreeRoot();
        var keyBase = ParentTreeKeySpan(root);
        AdoptStructElements(root, copy, source);
        AppendParentTree(root, copy, keyBase);
        MoveImportedStructureKeys(pagesBefore, keyBase);
        foreach (var map in new[] { "RoleMap", "ClassMap" }) AddMissingEntries(root, copy, map);
        MergeElementIds(root, copy);
        if (copy.Get("Namespaces") is { } namespaces && !root.ContainsKey("Namespaces")) root.Set("Namespaces", namespaces);

        // A tagged result says it is tagged.
        if (_reader.ResolveDict(_reader.Catalog.Get("MarkInfo")) is not { } markInfo)
        {
            markInfo = new PdfDictionary();
            _reader.Catalog.Set("MarkInfo", markInfo);
        }
        if (!markInfo.ContainsKey("Marked")) markInfo.Set("Marked", PdfBoolean.True);

        // The copy of the source's root is not part of this document: its kids hang elsewhere now. It stays
        // as an empty object - the import numbers its objects by their count.
        foreach (var key in copy.Keys.ToList()) copy.Remove(key);
    }

    /// <summary>Pages imported without their structure name no parent-tree keys: left on, a key would answer
    /// with an element of this document's own pages.</summary>
    internal void DropImportedStructureKeys(int pagesBefore) => MoveImportedStructureKeys(pagesBefore, null);

    /// <summary>This document's structure root as an object of its own, made when it has none.</summary>
    private PdfDictionary EnsureStructTreeRoot()
    {
        if (_reader.ResolveDict(_reader.Catalog.Get("StructTreeRoot")) is { } root) return root;
        root = new PdfDictionary();
        root.Set("Type", new PdfName("StructTreeRoot"));
        var number = AllocateObjectNumber();
        AddNewObject(number, root, registerOverlay: true);
        _reader.Catalog.Set("StructTreeRoot", new PdfIndirectRef(number, 0));
        return root;
    }

    /// <summary>The /K of the root or of an element as an array that can take more items; a single kid
    /// becomes the first item.</summary>
    private PdfArray StructKidArray(PdfDictionary owner)
    {
        var held = owner.Get("K");
        if (_reader.Resolve(held) is PdfArray array) return array;
        array = new PdfArray();
        if (held is not null and not PdfNull) array.Add(held);
        owner.Set("K", array);
        return array;
    }

    /// <summary>Hang the copied top elements under this document's Document element. A destination that has
    /// a Document element of its own takes the children of a source's Document, so one document tree is read
    /// and not a document in a document; a destination whose top elements are no Document takes the source's
    /// top elements beside them; an untagged destination gets one container, under which every source keeps
    /// its own top elements.</summary>
    private void AdoptStructElements(PdfDictionary root, PdfDictionary copy, Document source)
    {
        var rootKids = StructKidArray(root);
        var rootRef = _reader.Catalog.Get("StructTreeRoot") as PdfIndirectRef;
        var first = rootKids.Count > 0 ? _reader.ResolveDict(rootKids[0]) : null;
        PdfDictionary container;
        PdfObject? containerRef;
        if (first is not null && first.GetName("S") == "Document")
        {
            container = first;
            containerRef = rootKids[0] as PdfIndirectRef;
        }
        else if (first is not null)
        {
            // A tree whose top elements are no Document takes the source's beside them.
            container = root;
            containerRef = rootRef;
        }
        else
        {
            container = new PdfDictionary();
            container.Set("Type", new PdfName("StructElem"));
            container.Set("S", new PdfName("Document"));
            if (rootRef is not null) container.Set("P", rootRef);
            var number = AllocateObjectNumber();
            AddNewObject(number, container, registerOverlay: true);
            containerRef = new PdfIndirectRef(number, 0);
            rootKids.Add(containerRef);
            // Later sources of the same concatenation must not take this container for the destination's own tree.
            _syntheticMergedStructDoc = container;
        }
        var containerKids = ReferenceEquals(container, root) ? rootKids : StructKidArray(container);
        var collapse = !ReferenceEquals(container, _syntheticMergedStructDoc) && !ReferenceEquals(container, root);

        // A source in another language than this document says so on the elements it brings.
        var language = source._reader.Resolve(source._reader.Catalog.Get("Lang")) as PdfString;
        var ownLanguage = (_reader.Resolve(_reader.Catalog.Get("Lang")) as PdfString)?.ToText();
        if (language is not null && (language.ToText().Length == 0
            || string.Equals(language.ToText(), ownLanguage, StringComparison.OrdinalIgnoreCase)))
            language = null;

        foreach (var item in StructItems(copy))
        {
            if (StructElement(item) is not { } element) continue;
            var inner = StructItems(element);
            var adopted = collapse && element.GetName("S") == "Document" && inner.All(i => StructElement(i) is not null)
                ? inner
                : [item];
            foreach (var kid in adopted)
            {
                var kidElement = StructElement(kid)!;
                if (containerRef is not null) kidElement.Set("P", containerRef);
                if (language is not null && !kidElement.ContainsKey("Lang")) kidElement.Set("Lang", language);
                containerKids.Add(kid);
            }
        }
    }

    /// <summary>The items of a /K: one kid or an array of them.</summary>
    private List<PdfObject> StructItems(PdfDictionary owner)
    {
        var held = owner.Get("K");
        return _reader.Resolve(held) switch
        {
            PdfArray array => array.ToList(),
            null or PdfNull => [],
            _ => [held!],
        };
    }

    /// <summary>The structure element a /K item is, null for a marked-content id or a content reference.</summary>
    private PdfDictionary? StructElement(PdfObject item)
        => _reader.Resolve(item) is PdfDictionary dict && dict.GetName("Type") is null or "StructElem" ? dict : null;

    /// <summary>The number of parent-tree keys a structure root has given out.</summary>
    private int ParentTreeKeySpan(PdfDictionary root)
    {
        var span = _reader.Resolve(root.Get("ParentTreeNextKey")) is PdfInteger next ? (int)next.Value : 0;
        foreach (var (key, _) in NumberTree.Entries(_reader.ResolveDict(root.Get("ParentTree")), _reader))
            if (key >= span) span = key + 1;
        return span;
    }

    /// <summary>Write this document's parent tree as one node holding its own entries and, after them, the
    /// copied tree's under keys moved by <paramref name="keyBase"/>.</summary>
    private void AppendParentTree(PdfDictionary root, PdfDictionary copy, int keyBase)
    {
        var nums = new PdfArray();
        foreach (var (key, value) in NumberTree.Entries(_reader.ResolveDict(root.Get("ParentTree")), _reader).OrderBy(e => e.Key))
        {
            nums.Add(new PdfInteger(key));
            nums.Add(value);
        }
        foreach (var (key, value) in NumberTree.Entries(_reader.ResolveDict(copy.Get("ParentTree")), _reader).OrderBy(e => e.Key))
        {
            nums.Add(new PdfInteger(key + keyBase));
            nums.Add(value);
        }
        if (nums.Count == 0) return;
        var tree = new PdfDictionary();
        tree.Set("Nums", nums);
        root.Set("ParentTree", tree);
        root.Set("ParentTreeNextKey", new PdfInteger(keyBase + ParentTreeKeySpan(copy)));
    }

    /// <summary>Move the parent-tree keys of the pages after <paramref name="pagesBefore"/> - a page's
    /// /StructParents, the /StructParent of its annotations, both on the XObjects it draws - by
    /// <paramref name="shift"/>, or take them off when it is null. An object two pages share moves once.</summary>
    private void MoveImportedStructureKeys(int pagesBefore, int? shift)
    {
        if (shift == 0) return;
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        for (var number = pagesBefore + 1; number <= Pages.Count; number++)
        {
            if (Pages[number] is not { } page) continue;
            MoveStructureKeys(page.Dict, shift, seen);
            if (_reader.Resolve(page.Dict.Get("Annots")) is not PdfArray annotations) continue;
            foreach (var annotation in annotations)
                if (_reader.ResolveDict(annotation) is { } annotationDict && seen.Add(annotationDict))
                    MoveStructureKey(annotationDict, "StructParent", shift);
        }
    }

    /// <summary>Move the keys of a page or form XObject and of every XObject its resources name.</summary>
    private void MoveStructureKeys(PdfDictionary owner, int? shift, HashSet<PdfDictionary> seen)
    {
        var pending = new Stack<PdfDictionary>();
        pending.Push(owner);
        while (pending.Count > 0)
        {
            var dict = pending.Pop();
            if (!seen.Add(dict)) continue;
            MoveStructureKey(dict, "StructParents", shift);
            MoveStructureKey(dict, "StructParent", shift);
            if (_reader.ResolveDict(_reader.ResolveDict(dict.Get("Resources"))?.Get("XObject")) is not { } xobjects) continue;
            foreach (var name in xobjects.Keys)
            {
                var drawn = _reader.Resolve(xobjects.Get(name));
                if ((drawn as PdfStream)?.Dict is { } streamDict) pending.Push(streamDict);
            }
        }
    }

    private void MoveStructureKey(PdfDictionary dict, string key, int? shift)
    {
        if (_reader.Resolve(dict.Get(key)) is not PdfInteger number) return;
        if (shift is { } by) dict.Set(key, new PdfInteger(number.Value + by));
        else dict.Remove(key);
    }

    /// <summary>Add the entries of a copied role or class map this document's map does not have.</summary>
    private void AddMissingEntries(PdfDictionary root, PdfDictionary copy, string mapKey)
    {
        if (_reader.ResolveDict(copy.Get(mapKey)) is not { } brought) return;
        if (_reader.ResolveDict(root.Get(mapKey)) is not { } own)
        {
            own = new PdfDictionary();
            root.Set(mapKey, own);
        }
        foreach (var key in brought.Keys)
            if (!own.ContainsKey(key) && brought.Get(key) is { } value)
                own.Set(key, value);
    }

    /// <summary>Write the ID tree as one node holding this document's element ids and the copied ones it
    /// does not have yet, in name order.</summary>
    private void MergeElementIds(PdfDictionary root, PdfDictionary copy)
    {
        if (_reader.ResolveDict(copy.Get("IDTree")) is not { } brought) return;
        var none = new HashSet<int>();
        var pairs = new PdfArray();
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        if (_reader.ResolveDict(root.Get("IDTree")) is { } own) CollectStructTreeMapEntries(own, "Names", none, pairs, seen);
        CollectStructTreeMapEntries(brought, "Names", none, pairs, seen);

        var byName = new SortedDictionary<string, (PdfObject Name, PdfObject Value)>(StringComparer.Ordinal);
        for (var i = 0; i + 1 < pairs.Count; i += 2)
        {
            if (_reader.Resolve(pairs[i]) is not PdfString name) continue;
            var text = Compat.Latin1.GetString(name.Value);
            if (!byName.ContainsKey(text)) byName[text] = (pairs[i], pairs[i + 1]);
        }
        var names = new PdfArray();
        foreach (var (name, value) in byName.Values)
        {
            names.Add(name);
            names.Add(value);
        }
        var tree = new PdfDictionary();
        tree.Set("Names", names);
        root.Set("IDTree", tree);
    }
}
