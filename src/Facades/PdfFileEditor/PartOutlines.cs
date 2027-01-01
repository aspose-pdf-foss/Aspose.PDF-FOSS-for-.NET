using Aspose.Pdf.Core;

namespace Aspose.Pdf.Facades;

public sealed partial class PdfFileEditor
{
    /// <summary>Leaves a document that is about to be cut down to the pages <paramref name="startPage"/> to
    /// <paramref name="endPage"/> the bookmarks of those pages: a bookmark stays when it opens one of them or
    /// holds one that stays - then without its own destination, which is no longer in the file - and a
    /// bookmark that opens no page of the document (a link elsewhere, a bare title) stays as it is.</summary>
    private static void KeepOutlinesOfPages(Document doc, int startPage, int endPage)
    {
        if (!doc.Catalog.ContainsKey("Outlines") || doc.Outlines.Count == 0) return;
        var oc = new OutlineCopyState
        {
            source = doc,
            dest = doc,
            pageNumbers = new Dictionary<PdfDictionary, int>(ReferenceEqualityComparer.Instance),
        };
        foreach (var page in doc.Pages) oc.pageNumbers[page.Dict] = page.Number;
        foreach (var item in doc.Outlines.ToList<OutlineItemCollection>())
            if (!KeepOutline(oc, item, startPage, endPage)) doc.Outlines.Remove(item);
    }

    private static bool KeepOutline(OutlineCopyState oc, OutlineItemCollection item, int startPage, int endPage)
    {
        var children = item.ToList<OutlineItemCollection>();
        var keptChild = false;
        foreach (var child in children)
        {
            if (KeepOutline(oc, child, startPage, endPage)) keptChild = true;
            else item.Remove(child);
        }
        if (LocalDestination(oc, item) is not { Count: > 0 } destination) return keptChild || children.Count == 0;
        if (SourcePageNumber(oc, item, destination) is { } number && number >= startPage && number <= endPage) return true;
        if (!keptChild) return false;
        item.Dict.Remove("Dest");
        item.Dict.Remove("A");
        return true;
    }
}
