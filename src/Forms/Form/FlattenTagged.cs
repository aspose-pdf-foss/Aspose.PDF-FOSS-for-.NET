using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Forms;

public sealed partial class Form
{
    /// <summary>A widget that the document's structure tree holds is flattened INTO the structure: the content
    /// its appearance becomes is a marked-content sequence of the widget's own structure element, which names
    /// it where it named the widget. Read in the tree's order, a filled form then says its values where its
    /// fields stood; left untagged, they were drawn after the page's content and belonged to no element, while
    /// the tree went on naming widgets the page no longer has. Returns the fragment wrapped in its
    /// marked-content sequence, or the fragment as it is for a widget no structure element holds.</summary>
    private static string TaggedFlattenFragment(Page page, PdfDictionary widget, PdfReader reader, string fragment)
    {
        if (widget.Get("StructParent") is not PdfInteger key) return fragment;
        var root = reader.ResolveDict(reader.Catalog.Get("StructTreeRoot"));
        var parentTree = root is null ? null : reader.ResolveDict(root.Get("ParentTree"));
        if (parentTree is null || page.Dict.Get("StructParents") is not PdfInteger pageKey) return fragment;
        var elementRef = NumberTreeEntry(parentTree, key.Value, reader)?.Get();
        var pageContent = NumberTreeEntry(parentTree, pageKey.Value, reader) is { } entry ? reader.Resolve(entry.Get()) as PdfArray : null;
        if (reader.ResolveDict(elementRef) is not { } element || pageContent is null) return fragment;
        if (!RenameObjectReference(element, widget, pageContent.Count, page, reader)) return fragment;

        // The page's entry of the parent tree lists, by marked-content number, the element each sequence belongs to.
        var mcid = pageContent.Count;
        pageContent.Add(elementRef!);
        widget.Remove("StructParent");
        var tag = element.GetName("S") ?? "Form";
        return $"/{tag} <</MCID {mcid}>> BDC\n{fragment}EMC\n";
    }

    /// <summary>In the element's kids, the object reference to <paramref name="widget"/> becomes the
    /// marked-content sequence <paramref name="mcid"/> of <paramref name="page"/>: the number alone when the
    /// element's content is on that page, a marked-content reference naming the page otherwise. False when the
    /// element holds no reference to the widget.</summary>
    private static bool RenameObjectReference(PdfDictionary element, PdfDictionary widget, int mcid, Page page, PdfReader reader)
    {
        bool Refers(PdfObject? kid) => reader.ResolveDict(kid) is { } reference && reference.GetName("Type") == "OBJR"
            && ReferenceEquals(reader.ResolveDict(reference.Get("Obj")), widget);

        var elementPage = reader.ResolveDict(element.Get("Pg"));
        PdfObject content = new PdfInteger(mcid);
        if (!ReferenceEquals(elementPage, page.Dict))
        {
            var pageNumber = reader.OwnerDocument?.FindObjectNumber(page.Dict) ?? -1;
            if (elementPage is null && pageNumber > 0) element.Set("Pg", new PdfIndirectRef(pageNumber, 0));
            else if (pageNumber > 0)
            {
                var reference = new PdfDictionary();
                reference.Set("Type", new PdfName("MCR"));
                reference.Set("Pg", new PdfIndirectRef(pageNumber, 0));
                reference.Set("MCID", new PdfInteger(mcid));
                content = reference;
            }
            else return false;
        }

        var kids = element.Get("K");
        if (Refers(kids)) { element.Set("K", content); return true; }
        if (reader.Resolve(kids) is not PdfArray list) return false;
        for (var i = 0; i < list.Count; i++)
            if (Refers(list[i])) { list.ReplaceAt(i, content); return true; }
        return false;
    }

    /// <summary>One entry of a number tree: reads the value as the tree holds it, unresolved.</summary>
    private sealed class NumberTreeSlot(PdfArray numbers, int valueIndex)
    {
        public PdfObject Get() => numbers[valueIndex];
    }

    private static NumberTreeSlot? NumberTreeEntry(PdfDictionary node, long key, PdfReader reader)
    {
        if (reader.Resolve(node.Get("Nums")) is PdfArray numbers)
            for (var i = 0; i + 1 < numbers.Count; i += 2)
                if (reader.Resolve(numbers[i]) is PdfInteger n && n.Value == key)
                    return new NumberTreeSlot(numbers, i + 1);
        if (reader.Resolve(node.Get("Kids")) is PdfArray kids)
            foreach (var kid in kids)
                if (reader.ResolveDict(kid) is { } child && NumberTreeEntry(child, key, reader) is { } found)
                    return found;
        return null;
    }
}
