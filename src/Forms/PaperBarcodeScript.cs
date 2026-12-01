using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Forms;

/// <summary>
/// The content a paper-barcode field's calculate action builds, for the two shapes the form application writes
/// into such a field: its own <c>strTabDelimited({aFields, bFieldNames, strXclField})</c> - the chosen fields'
/// names on one line and their values on the next, tab-separated - and the viewer API
/// <c>this.exportAsXFDFStr({aFields, cHRef})</c> - the chosen fields that hold a value as an XFDF string. The
/// fields are taken in the order of their names, a pushbutton never, a check box or radio group without a value
/// as "Off"; the line feeds come out as carriage returns, as a field value stores them (both probed on forms the
/// application saved). Any other script, a custom one building its own text, is not evaluated.
/// </summary>
internal static class PaperBarcodeScript
{
    private const int PushButtonFlag = 1 << 16;
    private const string Off = "Off", ButtonType = "Btn";
    private const string XfdfHead = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<xfdf xmlns=\"http://ns.adobe.com/xfdf/\" xml:space=\"preserve\"\n>";

    private static readonly Regex TabDelimitedCall = new(
        @"event\.value\s*=\s*strTabDelimited\s*\(\s*\{(?<params>[^{}]*)\}\s*\)", RegexOptions.Compiled, RegexLimits.Timeout);
    private static readonly Regex XfdfCall = new(
        @"event\.value\s*=\s*this\.exportAsXFDFStr\s*\(\s*\{(?<params>[^{}]*)\}\s*\)", RegexOptions.Compiled, RegexLimits.Timeout);
    private static readonly Regex FieldList = new(@"aFields\s*:\s*(?:\[(?<list>[^\]]*)\]|null)", RegexOptions.Compiled, RegexLimits.Timeout);
    private static readonly Regex Quoted = new(@"""((?:[^""\\]|\\.)*)""", RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>The field content the script computes, or null when it is not one of the two shapes.</summary>
    internal static string? TryCompute(string script, PdfReader reader)
    {
        if (TabDelimitedCall.Match(script) is { Success: true } tab && script.Contains("function strTabDelimited"))
            return TabDelimited(tab.Groups["params"].Value, reader)?.Replace('\n', '\r');
        if (XfdfCall.Match(script) is { Success: true } xfdf)
            return Xfdf(xfdf.Groups["params"].Value, reader)?.Replace('\n', '\r');
        return null;
    }

    /// <summary>The names an <c>aFields</c> parameter lists; null when it is absent or null (every field).</summary>
    private static HashSet<string>? Chosen(string parameters)
    {
        var m = FieldList.Match(parameters);
        if (!m.Success || !m.Groups["list"].Success) return null;
        return new HashSet<string>(Quoted.Matches(m.Groups["list"].Value).Cast<Match>().Select(q => Unescape(q.Groups[1].Value)), StringComparer.Ordinal);
    }

    private static string? StringParameter(string parameters, string name)
    {
        var m = Regex.Match(parameters, name + @"\s*:\s*""((?:[^""\\]|\\.)*)""", RegexOptions.None, RegexLimits.Timeout);
        return m.Success ? Unescape(m.Groups[1].Value) : null;
    }

    private static bool BooleanParameter(string parameters, string name) =>
        Regex.IsMatch(parameters, name + @"\s*:\s*true\b", RegexOptions.None, RegexLimits.Timeout);

    private static string Unescape(string literal) => Regex.Unescape(literal);

    private static string? TabDelimited(string parameters, PdfReader reader)
    {
        var chosen = Chosen(parameters);
        var excluded = StringParameter(parameters, "strXclField");
        var withNames = BooleanParameter(parameters, "bFieldNames");
        var fields = TerminalFields(reader);
        if (fields is null) return null;
        var picked = fields.Where(f => (chosen is null || chosen.Contains(f.Name)) && f.Name != excluded && !f.IsPushButton).ToList();
        var values = string.Join("\t", picked.Select(f => f.Value));
        return withNames ? string.Join("\t", picked.Select(f => f.Name)) + "\n" + values : values;
    }

    private static string? Xfdf(string parameters, PdfReader reader)
    {
        var chosen = Chosen(parameters);
        var href = StringParameter(parameters, "cHRef");
        var fields = TerminalFields(reader);
        if (fields is null) return null;
        var picked = fields.Where(f => (chosen is null || chosen.Contains(f.Name)) && !f.IsPushButton && f.Value.Length > 0).ToList();
        // A dotted name nests its field inside its parents' elements; that layout is not reproduced.
        if (picked.Any(f => f.Name.Contains('.'))) return null;
        var sb = new StringBuilder(XfdfHead);
        if (href is not null) sb.Append("<f href=\"").Append(XmlEscape(href)).Append("\"\n/>");
        sb.Append("<fields\n>");
        foreach (var f in picked)
            sb.Append("<field name=\"").Append(XmlEscape(f.Name)).Append("\"\n><value\n>").Append(XmlEscape(f.Value)).Append("</value\n></field\n>");
        return sb.Append("</fields\n></xfdf\n>").ToString();
    }

    private static string XmlEscape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private sealed record FieldValue(string Name, string Value, bool IsPushButton);

    /// <summary>The form's terminal fields - those whose kids, if any, are bare widgets - by fully qualified name
    /// in ordinal order, with the value a script reads; null when the form has no field tree.</summary>
    private static List<FieldValue>? TerminalFields(PdfReader reader)
    {
        PdfDictionary? acroForm;
        try { acroForm = reader.ResolveDict(reader.Catalog?.Get("AcroForm")); }
        catch (InvalidOperationException) { return null; }
        if (acroForm is null || reader.Resolve(acroForm.Get("Fields")) is not PdfArray roots) return null;
        var found = new List<FieldValue>();
        void Walk(PdfArray nodes, string prefix, string? type, int flags, PdfObject? value)
        {
            foreach (var item in nodes)
            {
                if (reader.Resolve(item) is not PdfDictionary d) continue;
                var t = (reader.Resolve(d.Get("T")) as PdfString)?.ToText();
                var name = t is null ? prefix : prefix.Length == 0 ? t : prefix + "." + t;
                var ft = d.GetName("FT") ?? type;
                var ff = reader.Resolve(d.Get("Ff")) is PdfInteger i ? (int)i.Value : flags;
                var v = d.Get("V") ?? value;
                var kids = reader.Resolve(d.Get("Kids")) as PdfArray;
                var namedKids = kids?.Any(k => reader.ResolveDict(k)?.ContainsKey("T") == true) == true;
                if (namedKids) Walk(kids!, name, ft, ff, v);
                else if (t is not null && ft is not null)
                    found.Add(new FieldValue(name, ValueOf(reader.Resolve(v), ft), ft == ButtonType && (ff & PushButtonFlag) != 0));
            }
        }
        Walk(roots, string.Empty, null, 0, null);
        found.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return found;
    }

    private static string ValueOf(PdfObject? v, string type) => v switch
    {
        PdfString s => s.ToText(),
        PdfName n => n.Value,
        PdfArray a => string.Join(",", a.OfType<PdfString>().Select(e => e.ToText())),
        _ => type == ButtonType ? Off : string.Empty,
    };
}
