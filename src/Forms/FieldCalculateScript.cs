using System;
using System.Collections.Generic;
using System.Globalization;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Forms;

/// <summary>
/// A form field's <c>/AA/C</c> Calculate action, run on the form's script host as the viewer runs it, so a
/// calculated field reports its recomputed value on read (the viewer's auto-calculate); plus the field reads
/// the host shares - a field's text, the number it holds, its full name, a field found by name.
/// </summary>
internal static class FieldCalculateScript
{
    /// <summary>Return the recomputed value string for a field carrying a calculate action, or null when the
    /// field has none or its script does not run to a value.</summary>
    internal static string? ComputeValue(PdfDictionary fieldDict, PdfReader reader)
    {
        var script = ExtractCalculateScript(fieldDict, reader);
        if (script is null) return null;
        // A paper-barcode field's content script (the form application's tab-delimited or XFDF export).
        if (PaperBarcodeScript.TryCompute(script, reader) is { } content) return content;
        return AcroFormScriptHost.For(reader).Calculate(fieldDict, FullName(fieldDict, reader), script);
    }

    private static string? ExtractCalculateScript(PdfDictionary fieldDict, PdfReader reader)
    {
        var aa = reader.ResolveDict(fieldDict.Get("AA"));
        if (aa is null) return null;
        var c = reader.ResolveDict(aa.Get("C"));
        if (c is null) return null;
        var js = reader.Resolve(c.Get("JS"));
        return js switch
        {
            PdfString s => s.ToText(),
            PdfStream stream => Compat.Latin1.GetString(reader.DecodeStream(stream)),
            _ => null,
        };
    }

    /// <summary>Format a computed number the way Acrobat reports a calculated
    /// field value: an integral result carries no decimals ("21", "2000"); otherwise
    /// trailing zeros are trimmed.</summary>
    internal static string FormatNumber(double result)
    {
        if (Math.Abs(result - Math.Round(result)) < 1e-9)
            return ((long)Math.Round(result)).ToString(CultureInfo.InvariantCulture);
        return result.ToString("0.######", CultureInfo.InvariantCulture);
    }

    // ── field-value resolution ──────────────────────────────────────────

    internal static string? ReadRawValue(PdfDictionary dict, PdfReader reader)
        => reader.Resolve(dict.Get("V")) switch
        {
            PdfString s => s.ToText(),
            PdfName n => n.Value,
            _ => null,
        };

    /// <summary>The number a field's text holds, or null for a blank or a text that is no number.</summary>
    internal static double? ParseNumber(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        // Tolerate thousands separators / stray currency; keep digits, sign, dot.
        var cleaned = SafeRegex.Replace(s, @"[^\d.\-]", "");
        return double.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    /// <summary>A field's fully qualified name: its /T and its parents', joined with dots.</summary>
    internal static string FullName(PdfDictionary dict, PdfReader reader)
    {
        var parts = new List<string>();
        var visited = new HashSet<PdfDictionary>();
        for (var d = dict; d is not null && visited.Add(d); d = reader.ResolveDict(d.Get("Parent")))
        {
            if ((reader.Resolve(d.Get("T")) as PdfString)?.ToText() is { } t) parts.Insert(0, t);
        }
        return string.Join(".", parts);
    }

    /// <summary>Locate a field dictionary in the AcroForm field tree by its fully
    /// qualified name (parent.child…) or, failing that, its leaf /T.</summary>
    internal static PdfDictionary? FindFieldByName(PdfReader reader, string name)
    {
        PdfDictionary? acroForm;
        try { acroForm = reader.ResolveDict(reader.Catalog?.Get("AcroForm")); }
        catch (InvalidOperationException) { return null; }
        if (acroForm is null) return null;
        if (reader.Resolve(acroForm.Get("Fields")) is not PdfArray fields) return null;

        PdfDictionary? leafMatch = null;
        PdfDictionary? Walk(PdfArray arr, string prefix)
        {
            foreach (var item in arr)
            {
                if (reader.Resolve(item) is not PdfDictionary d) continue;
                var t = (reader.Resolve(d.Get("T")) as PdfString)?.ToText();
                string full;
                if (t is null) full = prefix;
                else full = prefix.Length == 0 ? t : prefix + "." + t;
                if (full == name) return d;
                if (t == name) leafMatch ??= d;
                if (reader.Resolve(d.Get("Kids")) is PdfArray kids)
                {
                    var found = Walk(kids, full);
                    if (found is not null) return found;
                }
            }
            return null;
        }
        return Walk(fields, string.Empty) ?? leafMatch;
    }
}
