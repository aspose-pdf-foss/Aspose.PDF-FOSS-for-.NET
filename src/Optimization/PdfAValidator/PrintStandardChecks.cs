using Aspose.Pdf.Core;

namespace Aspose.Pdf.Optimization;

internal static partial class PdfAValidator
{
    /// <summary>
    /// What PDF/X-1a and PDF/X-3 ask of a file beyond its output intent: nothing stated in
    /// device RGB and no soft mask (the file goes to a press that prints in process inks, and
    /// neither standard admits transparency), the version key and the trapping state in the
    /// information dictionary, and on every page the box the sheet is trimmed to.
    /// </summary>
    private static void CheckPrintStandard(Document document, List<string> issues, List<PdfAViolation> violations)
    {
        void Report(string rule, string description, int? page = null)
        {
            issues.Add(description);
            violations.Add(new PdfAViolation { Rule = rule, Description = description, PageNumber = page });
        }

        if (string.IsNullOrEmpty(document.Info.GetCustom("GTS_PDFXVersion")))
            Report("GTS_PDFXVersion", "The information dictionary does not state the PDF/X version (GTS_PDFXVersion).");
        if (document.Info.Trapped is not ("True" or "False"))
            Report("Trapped", "The information dictionary does not say whether the file is trapped (Trapped is to be True or False).");

        var reader = document.Reader;
        var probe = new ProcessInkConverter(reader);
        foreach (var page in document.Pages)
        {
            if (!page.Dict.ContainsKey("TrimBox") && !page.Dict.ContainsKey("ArtBox"))
                Report("TrimBox", $"Page {page.Number} states neither a TrimBox nor an ArtBox.", page.Number);
            probe.Page(page, reader.ResolveDict(page.Dict.Get("Resources")) ?? InheritedResources(reader, page.Dict));
        }
        probe.Finish();
        foreach (var found in probe.Found)
            Report(found.Contains("soft mask", StringComparison.Ordinal) ? "Transparency" : "DeviceRGB",
                $"The document holds {found}, which PDF/X does not admit.");
    }

    /// <summary>The /Resources a page takes from its ancestors in the page tree when it states none.</summary>
    private static PdfDictionary? InheritedResources(IO.PdfReader reader, PdfDictionary page)
    {
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        for (var node = reader.ResolveDict(page.Get("Parent")); node is not null && seen.Add(node); node = reader.ResolveDict(node.Get("Parent")))
            if (reader.ResolveDict(node.Get("Resources")) is { } resources) return resources;
        return null;
    }
}
