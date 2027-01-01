using System.Xml;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Forms;

/// <summary>
/// What an XFA form shows for the values of its fields: a field's template may give it a display picture -
/// <c>num{zzz,zz9.99}</c> shows 750 as 750.00 - and a reader of the form shows the value through it, whatever the
/// widget's stored appearance was drawn from.
/// </summary>
internal sealed class XfaDisplayFormats
{
    private readonly XmlElement _template;

    private XfaDisplayFormats(XmlElement template) => _template = template;

    /// <summary>The display formats of the reader's form, or null when it is no XFA form or its template gives
    /// no field a picture.</summary>
    internal static XfaDisplayFormats? Of(PdfReader reader)
    {
        var acroForm = reader.ResolveDict(reader.Catalog.Get("AcroForm"));
        if (acroForm is null || !acroForm.ContainsKey("XFA")) return null;
        var xml = new Form(acroForm, reader).GetXfaTemplateXmlResolved();
        if (string.IsNullOrEmpty(xml) || xml!.IndexOf("<picture", StringComparison.Ordinal) < 0) return null;
        var document = new XmlDocument();
        try
        {
            document.LoadXml(xml);
        }
        catch (XmlException)
        {
            return null;
        }
        return document.DocumentElement is { } root ? new XfaDisplayFormats(root) : null;
    }

    /// <summary>What the form shows for <paramref name="value"/> in the field of that full name, when the field's
    /// template has a display picture and the picture changes the value; null otherwise.</summary>
    internal string? Shown(string fullName, string value)
    {
        if (Form.WalkTemplateBySomPath(_template, fullName) is not XmlElement { LocalName: "field" } field) return null;
        var hasPicture = field.ChildNodes.OfType<XmlElement>()
            .Any(c => c.LocalName == "format" && c.ChildNodes.OfType<XmlElement>().Any(p => p.LocalName == "picture" && p.InnerText.Trim().Length > 0));
        if (!hasPicture) return null;
        var shown = Xfa.XfaRenderer.DisplayValue(field, value);
        return string.IsNullOrEmpty(shown) || shown == value ? null : shown;
    }
}
