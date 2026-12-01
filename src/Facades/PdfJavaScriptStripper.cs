using System.IO;
using Aspose.Pdf.Core;

namespace Aspose.Pdf.Facades;

/// <summary>
/// Removes all JavaScript from a PDF document.
/// </summary>
public sealed class PdfJavaScriptStripper
{
#pragma warning disable S2325 // public API: the published instance member
    /// <summary>
    /// Strip all JavaScript from the PDF.
    /// Returns true if any JavaScript was found and removed.
    /// </summary>
    public bool Strip(byte[] input, out byte[] output)
#pragma warning restore S2325
    {
        using var doc = Document.Open(input);
        var removed = StripJavaScript(doc);
        output = doc.ToArray();
        return removed;
    }

    /// <summary>
    /// Strip all JavaScript from <c>inputPath</c> and write the
    /// result to <c>outputPath</c>. Mirrors the
    /// <c>Aspose.Pdf.Facades.PdfJavaScriptStripper.Strip(string, string)</c> overload.
    /// </summary>
    public bool Strip(string inputFile, string outputFile)
    {
        var bytes = File.ReadAllBytes(inputFile);
        var ok = Strip(bytes, out var output);
        File.WriteAllBytes(outputFile, output);
        return ok;
    }

    /// <summary>Stream-based Strip overload.</summary>
    public bool Strip(Stream inStream, Stream outStream)
    {
        using var ms = new MemoryStream();
        inStream.CopyTo(ms);
        var ok = Strip(ms.ToArray(), out var bytes);
        outStream.Write(bytes, 0, bytes.Length);
        return ok;
    }

    /// <summary>
    /// Strip all JavaScript from a document in-place.
    /// Returns true if any JavaScript was found and removed.
    /// </summary>
    public static bool StripJavaScript(Document doc)
    {
        var reader = doc.Reader;
        var catalog = reader.Catalog;
        bool removed = false;

        // Remove /AA (Additional Actions) from catalog
        if (catalog.ContainsKey("AA"))
        {
            catalog.Remove("AA");
            removed = true;
        }

        // Remove JavaScript name tree from /Names
        var names = reader.ResolveDict(catalog.Get("Names"));
        if (names is not null && names.ContainsKey("JavaScript"))
        {
            names.Remove("JavaScript");
            removed = true;
        }

        // Remove /OpenAction if it's a JavaScript action; another action keeps its place, and a
        // script chained after it in /Next is emptied.
        var openAction = reader.ResolveDict(catalog.Get("OpenAction"));
        if (openAction is not null && openAction.GetName("S") == "JavaScript")
        {
            catalog.Remove("OpenAction");
            removed = true;
        }
        else if (EmptyScripts(reader, openAction))
            removed = true;

        // The field tree: a field node that is no widget carries its own /AA (keystroke, format,
        // validate, calculate) and /A, which the page's annotations never reach.
        if (StripFieldScripts(reader, reader.Resolve(reader.ResolveDict(catalog.Get("AcroForm"))?.Get("Fields")) as PdfArray))
            removed = true;

        // The outline: a bookmark's action may be a script, or chain one in /Next.
        if (StripOutlineScripts(reader, reader.ResolveDict(reader.ResolveDict(catalog.Get("Outlines"))?.Get("First"))))
            removed = true;

        // Remove JavaScript from page-level actions
        foreach (var dict in doc.Pages.Select(page => page.Dict))
        {
            var pageDict = dict;

            // Remove /AA from page
            if (pageDict.ContainsKey("AA"))
            {
                pageDict.Remove("AA");
                removed = true;
            }

            // Remove JavaScript actions from annotations
            var annots = reader.Resolve(pageDict.Get("Annots")) as PdfArray;
            if (annots is null) continue;

            foreach (var annotRef in annots)
            {
                var annotDict = reader.ResolveDict(annotRef);
                if (annotDict is null) continue;

                // Neutralise a JavaScript /A action rather than dropping it: the
                // widget/field keeps its action structure (so Field.OnActivated still
                // resolves to a JavascriptAction) but the script body is emptied,
                // leaving a zero-length script
                // in place instead of removing the trigger outright.
                // A script already emptied is not JavaScript found: a stripped file has none.
                if (EmptyScripts(reader, annotDict.Get("A")))
                    removed = true;

                // Remove /AA
                if (annotDict.ContainsKey("AA"))
                {
                    annotDict.Remove("AA");
                    removed = true;
                }
            }
        }

        // The scripts of an XFA form are in its template packet, outside every action.
        if (StripXfaTemplateScripts(doc)) removed = true;

        // What was unlinked is still an object of the file: the save leaves it out.
        if (removed) reader.MayHaveOrphansOnSave = true;
        return removed;
    }

    // A script element of an XFA template, empty or with its content.
    private const string XfaScriptElement = @"<script\b[^>]*?(?:/>|>[\s\S]*?</script\s*>)";

    /// <summary>Remove every script element from the XFA template: the events, calculations and
    /// validations that held them stay, with nothing to run.</summary>
    private static bool StripXfaTemplateScripts(Document doc)
    {
        var acroForm = doc.Reader.ResolveDict(doc.Reader.Catalog.Get("AcroForm"));
        if (acroForm is null || !acroForm.ContainsKey("XFA")) return false;
        var form = doc.Form;
        var template = form.GetXfaTemplateXml();
        if (template is null || template.IndexOf("<script", StringComparison.Ordinal) < 0) return false;
        var stripped = SafeRegex.Replace(template, XfaScriptElement, string.Empty);
        if (stripped.Length == template.Length) return false;
        form.SetXfaTemplateXml(stripped);
        return true;
    }

    /// <summary>Empty the script of every JavaScript action along an action and its /Next chain
    /// (a dictionary or an array of them). The actions stay, so a trigger still resolves to its
    /// action; only the script body goes. True when a script was emptied.</summary>
    private static bool EmptyScripts(IO.PdfReader reader, PdfObject? action)
    {
        var removed = false;
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<PdfObject>();
        if (action is not null) pending.Push(action);
        while (pending.Count > 0)
        {
            switch (reader.Resolve(pending.Pop()))
            {
                case PdfDictionary dict when seen.Add(dict):
                    if (dict.GetName("S") == "JavaScript" && HasScript(reader, dict))
                    {
                        dict.Set("JS", new PdfString(System.Array.Empty<byte>()));
                        removed = true;
                    }
                    if (dict.Get("Next") is { } next) pending.Push(next);
                    break;
                case PdfArray array:
                    foreach (var item in array) pending.Push(item);
                    break;
            }
        }
        return removed;
    }

    /// <summary>Every node of the field tree: its /AA leaves, its /A is emptied.</summary>
    private static bool StripFieldScripts(IO.PdfReader reader, PdfArray? fields)
    {
        var removed = false;
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<PdfObject>(fields ?? new PdfArray());
        while (pending.Count > 0)
        {
            if (reader.ResolveDict(pending.Pop()) is not { } node || !seen.Add(node)) continue;
            if (node.ContainsKey("AA"))
            {
                node.Remove("AA");
                removed = true;
            }
            if (EmptyScripts(reader, node.Get("A"))) removed = true;
            if (reader.Resolve(node.Get("Kids")) is PdfArray kids)
                foreach (var kid in kids) pending.Push(kid);
        }
        return removed;
    }

    /// <summary>Every outline item, depth first: its /A is emptied.</summary>
    private static bool StripOutlineScripts(IO.PdfReader reader, PdfDictionary? first)
    {
        var removed = false;
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<PdfDictionary>();
        if (first is not null) pending.Push(first);
        while (pending.Count > 0)
        {
            var item = pending.Pop();
            if (!seen.Add(item)) continue;
            if (EmptyScripts(reader, item.Get("A"))) removed = true;
            if (reader.ResolveDict(item.Get("Next")) is { } next) pending.Push(next);
            if (reader.ResolveDict(item.Get("First")) is { } child) pending.Push(child);
        }
        return removed;
    }

    private static bool HasScript(IO.PdfReader reader, PdfDictionary action) =>
        reader.Resolve(action.Get("JS")) switch
        {
            PdfString script => script.Value.Length > 0,
            PdfStream => true,
            _ => false,
        };
}
