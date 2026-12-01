using System.Text;
using System.Xml;
using Aspose.Pdf.Forms;

namespace Aspose.Pdf.Facades;

public sealed partial class Form
{
    /// <summary>
    /// Import form field values from an XML stream.
    /// For AcroForm: expects XML with field names as element names, values as text content.
    /// For XFA: replaces the XFA datasets.
    /// </summary>
    public void ImportXml(Stream inputXmlStream, bool IgnoreFormTemplateChanges)
    {
        var xmlStream = inputXmlStream;
        if (_doc is null) throw new InvalidOperationException("No document bound.");

        var xml = new XmlDocument();
        // The XML is read through the Windows default codepage unless
        // the stream carries a BOM or an explicit <?xml encoding=...?> declaration, so
        // UTF-8 bytes in a bare XML arrive as Windows-1252 characters. Field values
        // written that way round-trip through the XFA datasets verbatim; decode the
        // same way so imported values match.
        using (var buffer = new MemoryStream())
        {
            xmlStream.CopyTo(buffer);
            var bytes = buffer.ToArray();
            bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
                || bytes.Length >= 2 && (bytes[0] == 0xFF && bytes[1] == 0xFE || bytes[0] == 0xFE && bytes[1] == 0xFF);
            bool hasDeclaredEncoding = false;
            if (!hasBom && bytes.Length >= 5 && bytes[0] == (byte)'<' && bytes[1] == (byte)'?')
            {
                var declEnd = System.Array.IndexOf(bytes, (byte)'>', 0, Math.Min(bytes.Length, 256));
                if (declEnd > 0)
                    hasDeclaredEncoding = System.Text.Encoding.ASCII
                        .GetString(bytes, 0, declEnd).Contains("encoding=", StringComparison.OrdinalIgnoreCase);
            }
            if (hasBom || hasDeclaredEncoding)
                xml.Load(new MemoryStream(bytes));
            else if (IsValidUtf8(bytes))
                // Bare XML that decodes cleanly as UTF-8 is UTF-8 (the XML default); only
                // byte sequences that can't be UTF-8 take the legacy codepage read.
                xml.LoadXml(new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes));
            else
                xml.LoadXml(Aspose.Pdf.Text.Cp1252.GetString(bytes));
        }

        // Check if this is an XFA form
        if (_doc.Form.IsXfa)
        {
            ImportXmlXfa(xml);
            // XFA-side import doesn't go through FindByName; skip per-field
            // tracking. Callers can still inspect form-level success via the
            // imported XFA datasets state.
            _importResult = Array.Empty<FormImportResult>();
            return;
        }

        // AcroForm: walk XML elements and fill fields
        var names = new List<string>();
        if (xml.DocumentElement is not null)
        {
            CollectXmlFieldNames(xml.DocumentElement, parentPath: null, names);
            // If no <field name="..."> elements found, fall back to XFA-datasets
            // format: each leaf element is a field, dotted path = nested element names.
            if (names.Count == 0)
                CollectXfaDatasetsLeafNames(xml.DocumentElement, parentPath: null, names);
        }
        ImportXmlAcroForm(xml.DocumentElement!);
        _importResult = TrackResults(names);
    }

    /// <summary>
    /// Import form field values from an XML stream (parameterless overload — same as
    /// <see cref="ImportXml(Stream, bool)"/> with <c>ignoreFormTemplateChanges=false</c>).
    /// </summary>
    public void ImportXml(Stream inputXmlStream) => ImportXml(inputXmlStream, IgnoreFormTemplateChanges: false);

    private static bool IsValidUtf8(byte[] bytes)
    {
        try
        {
            new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(bytes);
            return true;
        }
        catch (System.Text.DecoderFallbackException)
        {
            return false;
        }
    }

    private static void CollectXmlFieldNames(XmlNode node, string? parentPath, List<string> result)
    {
        foreach (XmlNode child in node.ChildNodes)
        {
            if (child is not XmlElement el || el.Name != "field") continue;
            var name = el.GetAttribute("name");
            if (string.IsNullOrEmpty(name)) continue;
            var path = parentPath is null ? name : $"{parentPath}.{name}";
            // <field><fields><field name="..."> nesting → dotted child path
            var nestedFields = el.SelectSingleNode("fields");
            if (nestedFields is not null)
                CollectXmlFieldNames(nestedFields, path, result);
            else
                result.Add(path);
        }
    }

    private static void CollectXfaDatasetsLeafNames(XmlNode node, string? parentPath, List<string> result)
    {
        // For XFA <xfa:data> XML, the root element is the data wrapper. Skip it
        // and use its first child (the form root, e.g. <form1>) as the implicit
        // top of the dotted path so the names match XFA's "form1[0]..." pattern.
        if (parentPath is null && node.LocalName == "data")
        {
            foreach (XmlNode firstLevel in node.ChildNodes)
            {
                if (firstLevel is XmlElement)
                {
                    CollectXfaDatasetsLeafNames(firstLevel, parentPath: null, result);
                    return;
                }
            }
            return;
        }

        var elementChildren = new List<XmlElement>();
        foreach (XmlNode c in node.ChildNodes)
            if (c is XmlElement ec) elementChildren.Add(ec);

        if (elementChildren.Count == 0)
        {
            // Leaf — emit the path
            if (parentPath is not null) result.Add(parentPath);
            return;
        }

        foreach (var child in elementChildren)
        {
            var seg = child.LocalName;
            var path = parentPath is null ? seg : $"{parentPath}.{seg}";
            CollectXfaDatasetsLeafNames(child, path, result);
        }
    }

    /// <summary>
    /// Import form field data from an XFDF stream.
    /// </summary>
    public void ImportXfdf(Stream inputXfdfStream)
    {
        if (_doc is null) throw new InvalidOperationException("No document bound.");
        using var reader = new StreamReader(inputXfdfStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true, bufferSize: 4096);
        var xfdfXml = reader.ReadToEnd();
        if (_doc.Form.IsXfa)
        {
            // Persist into the XFA datasets, but still report per-field import
            // status (TrackResults resolves names against the XFA field paths).
            // A self-closing <field/> (no <fields>, no <value>) is ambiguous: it is
            // either an unfilled leaf field or a childless container — both self-close
            // since the export omits the empty <fields> wrapper. Only a genuine field
            // should surface as an import result; a childless container carries no data
            // and must not be reported as FieldNotFound. Gate self-closing entries on
            // the XFA template so containers are dropped while unfilled leaves are kept.
            var xfaPaths = XfaFieldPathsNorm();
            var xfaNames = ParseXfdfFieldNames(xfdfXml,
                selfClosingIsField: path => xfaPaths is not null && IsKnownXfaField(path, xfaPaths));
            ImportXfdfXfa(xfdfXml);
            _importResult = TrackResults(xfaNames);
            return;
        }
        var names = ParseXfdfFieldNames(xfdfXml);
        _doc.Form.ImportXfdf(xfdfXml);
        _importResult = TrackResults(names);
    }

    /// <summary>
    /// Import form field data from an FDF stream.
    /// </summary>
    public void ImportFdf(Stream inputFdfStream)
    {
        if (_doc is null) throw new InvalidOperationException("No document bound.");
        using var ms = new MemoryStream();
        inputFdfStream.CopyTo(ms);
        var bytes = ms.ToArray();
        if (_doc.Form.IsXfa)
        {
            var xfaNames = ParseFdfFieldNames(bytes);
            ImportFdfXfa(bytes);
            _importResult = TrackResults(xfaNames);
            return;
        }
        var names = ParseFdfFieldNames(bytes);
        _doc.Form.ImportFdf(bytes);
        // An FDF exported from a review carries ANNOTATIONS (/FDF /Annots), not
        // field values — the facade imports those too, page by their
        // 0-based /Page, whole appearance graphs included.
        FdfImport.ImportAnnots(_doc, bytes);
        _importResult = TrackResults(names);
    }

    private FormImportResult[] TrackResults(IEnumerable<string> fieldNames)
    {
        if (_doc is null) return Array.Empty<FormImportResult>();
        var form = _doc.Form;
        // For XFA forms, AcroForm FindByName won't match XFA dotted paths; resolve
        // names against the set of XFA field paths instead.
        // For XFA forms, AcroForm FindByName won't match XFA dotted paths. Resolve
        // names against the XFA field paths, index-insensitively: a flat leaf name
        // (from a flat-FDF /T(Employee[0])) matches the full path form1[0]…Employee[0],
        // and a full dotted path matches exactly. Only genuine template fields are in
        // the set, so a field named in the import but absent from the form (e.g.
        // an FDF entry naming a field the template never declares) reports FieldNotFound.
        List<string>? xfaPathsNorm = XfaFieldPathsNorm();

        var list = new List<FormImportResult>();
        foreach (var name in fieldNames)
        {
            bool found = xfaPathsNorm is not null
                ? IsKnownXfaField(name, xfaPathsNorm)
                : form.FindFieldOrNull(name) is not null;
            var status = found ? ImportStatus.Success : ImportStatus.FieldNotFound;
            list.Add(new FormImportResult { FieldName = name, Status = status });
        }
        return list.ToArray();
    }

    /// <summary>The XFA template's field paths with per-segment <c>[n]</c> indices stripped,
    /// or null when the form is not XFA.</summary>
    private List<string>? XfaFieldPathsNorm()
    {
        var form = _doc?.Form;
        if (form is null || !form.IsXfa || form.XFA is null) return null;
        return form.XFA.FieldNames.Select(StripPathIndices).ToList();
    }

    /// <summary>True when <paramref name="name"/> (a flat leaf like <c>Employee[0]</c> or a full
    /// dotted path) resolves to a genuine XFA template field — index-insensitively, matched as a
    /// full path or a trailing segment-suffix of one.</summary>
    private static bool IsKnownXfaField(string name, List<string> normPaths)
    {
        var n = StripPathIndices(name);
        return normPaths.Any(p => p == n || p.EndsWith("." + n, StringComparison.Ordinal));
    }

    private static List<string> ParseXfdfFieldNames(string xfdfXml,
        Func<string, bool>? selfClosingIsField = null)
    {
        var result = new List<string>();
        try
        {
            var doc = System.Xml.Linq.XDocument.Parse(xfdfXml);
            var ns = doc.Root?.GetDefaultNamespace() ?? System.Xml.Linq.XNamespace.None;
            var fields = doc.Root?.Element(ns + "fields");
            if (fields is null) return result;
            CollectXfdfFieldNames(fields, ns, parentPath: null, result, selfClosingIsField);
        }
        catch { /* malformed XFDF — leave list empty */ }
        return result;
    }

    // <paramref name="selfClosingIsField"/> decides whether a self-closing <field/> (one
    // with neither a nested <fields> nor a <value>) names a real importable field. When
    // null every self-closing entry is treated as a field (AcroForm behaviour); the XFA
    // path passes a predicate so childless-container fields — which self-close since the
    // export dropped their empty <fields> wrapper — are not mistaken for missing leaves.
    private static void CollectXfdfFieldNames(System.Xml.Linq.XElement fieldsContainer,
        System.Xml.Linq.XNamespace ns, string? parentPath, List<string> result,
        Func<string, bool>? selfClosingIsField)
    {
        foreach (var fieldEl in fieldsContainer.Elements(ns + "field"))
        {
            var name = fieldEl.Attribute("name")?.Value;
            if (string.IsNullOrEmpty(name)) continue;
            var path = parentPath is null ? name : $"{parentPath}.{name}";
            // <field><fields><field name="..."> nesting → recurse
            var nestedFields = fieldEl.Element(ns + "fields");
            if (nestedFields is not null)
                CollectXfdfFieldNames(nestedFields, ns, path, result, selfClosingIsField);
            else if (fieldEl.Element(ns + "value") is not null)
                result.Add(path); // leaf carrying a value
            else if (selfClosingIsField is null || selfClosingIsField(path))
                result.Add(path); // self-closing: only genuine (unfilled) leaf fields
        }
    }

    /// <summary>The full dotted names of the FDF's leaf fields (see <see cref="FdfFieldScanner"/>).</summary>
    private static List<string> ParseFdfFieldNames(byte[] fdfData)
    {
        var result = new List<string>();
        foreach (var (name, _) in FdfFieldScanner.ReadFields(Compat.Latin1.GetString(fdfData)))
            result.Add(name);
        return result;
    }

    /// <summary>
    /// Imports field values from a JSON stream into the bound document, matching
    /// fields by their full names.
    /// </summary>
    public void ImportJson(Stream inputJsonStream)
    {
        if (inputJsonStream is null)
            throw new ArgumentNullException(nameof(inputJsonStream));
        if (_doc is null)
            throw new InvalidOperationException("No document bound.");

        FormJsonSerializer.ImportFieldData(_doc, inputJsonStream);
    }

    private void ImportXmlAcroForm(XmlElement root)
    {
        var form = _doc!.Form;
        var editor = new FormEditor(_doc);

        foreach (XmlNode node in root.ChildNodes)
        {
            if (node.NodeType != XmlNodeType.Element) continue;

            // Support both formats:
            // 1. <field name="FieldName"><value>val</value></field> (field-element format)
            // 2. <FieldName>val</FieldName> (simple format)
            var nameAttr = node.Attributes?["name"]?.Value;
            var fieldName = nameAttr ?? node.LocalName;
            // An element holding elements of its own is a container: its children address the fields under it
            // (<form1><BarCodeNumber>..</BarCodeNumber></form1> fills form1.BarCodeNumber), and its text is theirs,
            // not a value of its own.
            if (nameAttr is null && HoldsFieldElements(node))
            {
                ImportXmlNode(node, "", editor, form);
                continue;
            }

            // Extract value: check for <value> child element first. Strip the
            // newline characters introduced by pretty-printed (indented) XML —
            // the value's spaces are kept but the layout newlines dropped,
            // so "\n            Product\n        " imports as "            Product        ".
            var valueNode = node.SelectSingleNode("value");
            var fieldValue = WithoutLayoutNewlines(valueNode?.InnerText ?? node.InnerText);

            var field = form.FindFieldOrNull(fieldName);
            if (field is not null)
            {
                if (TakesImportedValue(field, fieldValue)) editor.SetField(fieldName, fieldValue);
            }
            else
            {
                // Try with full path from nested elements
                ImportXmlNode(node, "", editor, form);
            }
        }
    }

    /// <summary>The value without the newlines that only lay the XML out: those before the
    /// first and after the last non-blank character. A line break inside the value is the
    /// value's own, as in a multi-line address, and stays.</summary>
    private static string WithoutLayoutNewlines(string raw)
    {
        var first = 0;
        while (first < raw.Length && char.IsWhiteSpace(raw[first])) first++;
        if (first == raw.Length) return raw.Replace("\r", "").Replace("\n", "");
        var last = raw.Length - 1;
        while (char.IsWhiteSpace(raw[last])) last--;
        return raw.Substring(0, first).Replace("\r", "").Replace("\n", "")
            + raw.Substring(first, last - first + 1)
            + raw.Substring(last + 1).Replace("\r", "").Replace("\n", "");
    }

    /// <summary>False for a combo box the user cannot type into when the value is none of its options:
    /// a viewer offers no way to enter such a value, so an import leaves the field as it was.
    /// Clearing the field, and a combo box that lists no options at all, are let through.</summary>
    private static bool TakesImportedValue(Field field, string value)
    {
        if (field is not ComboBoxField { Editable: false } combo || value.Length == 0) return true;
        var listsOptions = false;
        foreach (var option in combo.Options)
        {
            if (option.Value == value || option.Name == value) return true;
            listsOptions = true;
        }
        return !listsOptions;
    }

    /// <summary>Whether the element holds elements naming fields - any child element but a field-element format's
    /// <c>&lt;value&gt;</c>; the whitespace that lays nested XML out is not a value.</summary>
    private static bool HoldsFieldElements(XmlNode node) =>
        node.ChildNodes.Cast<XmlNode>().Any(child => child.NodeType == XmlNodeType.Element && child.LocalName != "value");

    private static void ImportXmlNode(XmlNode node, string prefix, FormEditor editor, Forms.Form form)
    {
        var name = string.IsNullOrEmpty(prefix) ? node.LocalName : prefix + "." + node.LocalName;
        if (!node.HasChildNodes) return;

        if (!HoldsFieldElements(node))
        {
            var field = form.FindFieldOrNull(name);
            if (field is not null && TakesImportedValue(field, node.InnerText))
                editor.SetField(name, node.InnerText);
            return;
        }

        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType == XmlNodeType.Element)
                ImportXmlNode(child, name, editor, form);
        }
    }

    /// <summary>Read a PDF/FDF string literal beginning at <paramref name="open"/> (the '(').</summary>
    private static (string result, int afterClose) ReadFdfLiteral(string s, int open)
    {
        int afterClose = default;
        var sb = new StringBuilder();
        int depth = 0;
        int i = open;
        for (; i < s.Length; i++)
        {
            char c = s[i];
#pragma warning disable S127 // string-literal lexer - a backslash escape consumes the character after it
            if (c == '\\' && i + 1 < s.Length) { sb.Append(s[++i]); continue; }
#pragma warning restore S127
            if (c == '(') { if (depth > 0) { sb.Append(c); } depth++; continue; }
#pragma warning disable S127 // string-literal lexer - the closing parenthesis is consumed with the literal
            if (c == ')') { depth--; if (depth == 0) { i++; break; } sb.Append(c); continue; }
#pragma warning restore S127
            if (depth > 0) sb.Append(c);
        }
        afterClose = i;
        return (sb.ToString(), afterClose);
    }
}
