using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Optimization;

internal static partial class PdfAValidator
{
    /// <summary>
    /// PDF/UA-1 clause 7.1 (ISO 32000-1, 14.7.3): the role map shall lead every structure
    /// type to a standard one. A type the map leads back to itself - directly, or through
    /// other types - never arrives, so nothing tells a reader what the element is.
    /// </summary>
    /// <remarks>Reported once per type the document's elements use, not once per element:
    /// the fault is in the map, and every element of the type shares it.</remarks>
    private static void CheckUaRoleMap(Document document, StructureTreeView tree, UaReport report)
    {
        var reader = document.Reader;
        var structRoot = reader.ResolveDict(document.Catalog.Get("StructTreeRoot"));
        if (reader.ResolveDict(structRoot?.Get("RoleMap")) is not { } roleMap) return;

        var examined = new HashSet<string>(StringComparer.Ordinal);
        foreach (var view in tree.Elements)
        {
            if (view.Element.GetName("S") is not { } type || !examined.Add(type)) continue;
            if (!MapsInCircle(roleMap, type)) continue;
            report.Add(UaProblems.RoleMapCircular, "UaRoleMap",
                $"Structure type '{type}' is mapped in a circle by the role map");
        }
    }

    /// <summary>True when following the role map from a type comes back to a type already
    /// passed instead of ending at one the map does not mention.</summary>
    private static bool MapsInCircle(PdfDictionary roleMap, string type)
    {
        var passed = new HashSet<string>(StringComparer.Ordinal);
        for (var current = type; current is not null; current = roleMap.GetName(current))
            if (!passed.Add(current)) return true;
        return false;
    }

    /// <summary>
    /// PDF/UA-1 clause 7.2 (ISO 32000-1, 14.9.2.2): the natural language of all text shall
    /// be determinable. The document states it for everything in the catalog's /Lang; with
    /// none there, each run of tagged text needs a language of its own - on its
    /// marked-content sequence, or on the structure element that owns it or one above.
    /// </summary>
    /// <remarks>Reported once per page that shows text with no language. Text outside the
    /// structure is not judged here: it is an artifact, or it is reported as untagged.</remarks>
    private static void CheckUaNaturalLanguage(Document document, StructureTreeView tree,
        UaReport report)
    {
        var reader = document.Reader;
        if (IsLanguage(reader.Resolve(document.Catalog.Get("Lang")))) return;

        var spoken = new Dictionary<PdfDictionary, HashSet<int>>(ReferenceEqualityComparer.Instance);
        foreach (var claim in tree.Claims)
        {
            if (!claim.HasLanguage || claim.Page is null) continue;
            if (!spoken.TryGetValue(claim.Page, out var ids)) spoken[claim.Page] = ids = [];
            ids.Add(claim.Mcid);
        }

        foreach (var page in document.Pages)
        {
            spoken.TryGetValue(page.Dict, out var ids);
            if (ShowsTextWithoutLanguage(page, ids))
                report.Add(UaProblems.NaturalLanguageUndetermined, "UaNaturalLanguage",
                    "Natural language for text object cannot be determined", page.Number);
        }
    }

    /// <summary>True when the page shows glyphs inside a marked-content sequence of the
    /// structure and neither that sequence, nor one around it, nor the element that owns it
    /// states a language.</summary>
    private static bool ShowsTextWithoutLanguage(Page page, HashSet<int>? spokenIds)
    {
        IEnumerable<Operator> ops;
        try { ops = page.Contents; } catch { return false; }

        // One entry per open sequence: whether text inside it is settled (a language, an
        // artifact, or a property list that cannot be read here) and whether it is tagged
        // content whose language is still open.
        var open = new Stack<(bool Settled, bool Tagged)>();
        var settled = 0;
        var tagged = 0;
        foreach (var op in ops)
        {
            switch (op)
            {
                case Aspose.Pdf.Operators.BDC bdc:
                    var properties = bdc.Properties;
                    var isSettled = bdc.Tag == "Artifact" || properties is null
                        || !string.IsNullOrEmpty(properties.Lang)
                        || (properties.MCID is { } id && spokenIds?.Contains(id) == true);
                    var isTagged = !isSettled && properties?.MCID is not null;
                    open.Push((isSettled, isTagged));
                    if (isSettled) settled++;
                    if (isTagged) tagged++;
                    continue;
                case Aspose.Pdf.Operators.BMC bmc:
                    var artifact = bmc.Tag == "Artifact";
                    open.Push((artifact, false));
                    if (artifact) settled++;
                    continue;
                case Aspose.Pdf.Operators.EMC:
                    if (open.Count == 0) continue;
                    var (wasSettled, wasTagged) = open.Pop();
                    if (wasSettled) settled--;
                    if (wasTagged) tagged--;
                    continue;
                case Aspose.Pdf.Operators.TextShowOperator { Text.Length: > 0 }
                    when settled == 0 && tagged > 0:
                    return true;
            }
        }
        return false;
    }

    /// <summary>True when a structure element states a language of its own.</summary>
    private static bool StatesLanguage(PdfReader reader, PdfDictionary element) =>
        IsLanguage(reader.Resolve(element.Get("Lang")));

    /// <summary>True when a /Lang value names a language: a string that is not empty.</summary>
    private static bool IsLanguage(PdfObject? value) =>
        value is PdfString text && text.ToText().Trim().Length > 0;
}
