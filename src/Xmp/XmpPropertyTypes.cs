using System.Text;
using System.Xml.Linq;

namespace Aspose.Pdf;

/// <summary>The container each list property of the XMP standard schemas is written in (ISO 16684-1): PDF/A rejects
/// such a property stated as plain text (ISO 19005-1 6.7.9, 19005-2/-3 6.6.2.3.1).</summary>
internal static class XmpPropertyTypes
{
    private const string Seq = "Seq";
    private const string Bag = "Bag";
    private const string Alt = "Alt";
    private const string DefaultLanguage = "x-default";

    private static readonly Dictionary<string, string> Containers = new(StringComparer.Ordinal)
    {
        ["dc:contributor"] = Bag, ["dc:creator"] = Seq, ["dc:date"] = Seq, ["dc:description"] = Alt,
        ["dc:language"] = Bag, ["dc:publisher"] = Bag, ["dc:relation"] = Bag, ["dc:rights"] = Alt,
        ["dc:subject"] = Bag, ["dc:title"] = Alt, ["dc:type"] = Bag,
        ["xmp:Identifier"] = Bag, ["xmpRights:Owner"] = Bag, ["xmpRights:UsageTerms"] = Alt,
    };

#pragma warning disable S1075 // XML namespace names, identifiers and not locations
    private static readonly Dictionary<string, string> Prefixes = new(StringComparer.Ordinal)
    {
        ["http://purl.org/dc/elements/1.1/"] = "dc",
        ["http://ns.adobe.com/xap/1.0/"] = "xmp",
        ["http://ns.adobe.com/xap/1.0/rights/"] = "xmpRights",
    };

    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
#pragma warning restore S1075

    /// <summary>The container (Seq, Bag or Alt) of the property <paramref name="key"/> names under its usual prefix;
    /// null for one that holds a single value or is not known.</summary>
    internal static string? ContainerOf(string key) => Containers.TryGetValue(key, out var kind) ? kind : null;

    /// <summary>The packet with every list property that states plain text given its container, and every item of a
    /// language alternative its language; null when the packet needs no change or is not well-formed.</summary>
    internal static byte[]? WithContainers(byte[] packet)
    {
        XDocument tree;
        try { tree = XDocument.Parse(Encoding.UTF8.GetString(packet).Trim('\uFEFF', '\0', ' ', '\r', '\n'), System.Xml.Linq.LoadOptions.PreserveWhitespace); }
        catch (System.Xml.XmlException) { return null; }

        var changed = false;
        foreach (var description in tree.Descendants(Rdf + "RDF").Elements(Rdf + "Description").ToList())
        {
            foreach (var attribute in description.Attributes().Where(a => ContainerOf(a.Name) is not null).ToList())
            {
                attribute.Remove();
                description.Add(new XElement(attribute.Name, attribute.Value));
            }
            foreach (var property in description.Elements())
                if (ContainerOf(property.Name) is { } kind) changed |= GiveContainer(property, kind);
        }
        return changed ? Encoding.UTF8.GetBytes(tree.ToString(System.Xml.Linq.SaveOptions.DisableFormatting)) : null;
    }

    private static string? ContainerOf(XName name) =>
        Prefixes.TryGetValue(name.NamespaceName, out var prefix) ? ContainerOf(prefix + ":" + name.LocalName) : null;

    /// <summary>Write a property's plain text as the one item of its container, or state the language an item of
    /// its alternative lacks; false when it is as it should be.</summary>
    private static bool GiveContainer(XElement property, string kind)
    {
        if (!property.HasElements)
        {
            var item = new XElement(Rdf + "li", property.Value.Trim());
            if (kind == Alt)
            {
                var language = property.Attribute(XNamespace.Xml + "lang");
                item.SetAttributeValue(XNamespace.Xml + "lang", language?.Value ?? DefaultLanguage);
                language?.Remove();
            }
            property.ReplaceNodes(new XElement(Rdf + kind, item));
            return true;
        }
        if (kind != Alt || property.Element(Rdf + Alt) is not { } alternative) return false;
        var unnamed = alternative.Elements(Rdf + "li").Where(li => li.Attribute(XNamespace.Xml + "lang") is null).ToList();
        foreach (var li in unnamed) li.SetAttributeValue(XNamespace.Xml + "lang", DefaultLanguage);
        return unnamed.Count > 0;
    }
}
