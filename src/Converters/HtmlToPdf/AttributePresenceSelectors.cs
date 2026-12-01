using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

// Attribute presence selectors (`[name]`, `.title[_ngcontent-c1]`): the sheet's matchers read tags, classes and
// ids, so a presence test is spelt as a class the elements that carry the attribute are given - an exact reading,
// a class matching wherever the attribute stands.
internal static partial class HtmlToPdfConverter
{
    /// <summary>The prefix of the class an element carrying a presence-tested attribute is given.</summary>
    private const string PresenceClassPrefix = "attr-present-";

    /// <summary>A rule's selector text holding an attribute test, up to its declaration block.</summary>
    private static readonly Regex SheetSelectorRx = new(@"([^{};\[]*\[[^{};]*)\{",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>A presence test inside a selector: `[name]`, no value compared - not one a negation holds
    /// (`a:not([class])`), which no matcher here reads.</summary>
    private static readonly Regex PresenceTestRx = new(@"(?<!:not\(\s*)\[\s*([A-Za-z_][\w:.-]*)\s*\]",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>An element's open tag with its attribute text.</summary>
    private static readonly Regex OpenTagRx = new(@"<([A-Za-z][\w:-]*)(\s[^<>]*?)?(/?)>",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>A class attribute and its value, quoted or not.</summary>
    private static readonly Regex ClassAttrRx = new(@"(\sclass\s*=\s*)(?:""([^""]*)""|'([^']*)'|([^\s""'>/]+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>The markup with each presence test of its style blocks spelt as a class, and that class added to every
    /// element carrying the attribute; a document whose sheets test no attribute's presence comes back unchanged.</summary>
    private static string PresenceAttributesAsClasses(string html)
    {
        if (html.IndexOf('[') < 0 || html.IndexOf("<style", StringComparison.OrdinalIgnoreCase) < 0) return html;
        var tested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var spelt = SafeRegex.Replace(html, @"(<style\b[^>]*>)([\s\S]*?)(</style\s*>)",
            m => m.Groups[1].Value + SpellPresenceTests(m.Groups[2].Value, tested) + m.Groups[3].Value,
            RegexOptions.IgnoreCase);
        if (tested.Count == 0) return html;
        return SafeRegex.Replace(OpenTagRx, spelt, m => WithPresenceClasses(m, tested));
    }

    /// <summary>A sheet's selectors with their presence tests spelt as classes; the attribute names land in
    /// <paramref name="tested"/>. Declaration values are left as written, and so is a selector the matchers
    /// cannot read once spelt (a pseudo-class or a value test left in it: `a[href]:after`) - its elements are
    /// given no class.</summary>
    private static string SpellPresenceTests(string sheet, HashSet<string> tested)
    {
        if (sheet.IndexOf('[') < 0) return sheet;
        return SafeRegex.Replace(SheetSelectorRx, sheet, rule => string.Join(",", rule.Value.Split(',').Select(selector =>
        {
            var names = new List<string>();
            var spelt = SafeRegex.Replace(PresenceTestRx, selector, test =>
            {
                names.Add(test.Groups[1].Value);
                return "." + PresenceClassOf(test.Groups[1].Value);
            });
            if (names.Count == 0 || spelt.TrimEnd('{', ' ', '\t', '\r', '\n').IndexOfAny(new[] { ':', '[' }) >= 0) return selector;
            tested.UnionWith(names);
            return spelt;
        })));
    }

    /// <summary>The class standing for an attribute's presence: its name in class characters.</summary>
    private static string PresenceClassOf(string attribute)
        => PresenceClassPrefix + SafeRegex.Replace(attribute.ToLowerInvariant(), @"[^\w-]", "-");

    /// <summary>An open tag with the presence classes of the tested attributes it carries added to its class list.</summary>
    private static string WithPresenceClasses(Match tag, HashSet<string> tested)
    {
        var attrText = tag.Groups[2].Value;
        if (attrText.Length == 0 || ParseAttributes(attrText) is not { } attrs) return tag.Value;
        var added = new StringBuilder();
        foreach (var name in attrs.Keys)
            if (tested.Contains(name)) added.Append(' ').Append(PresenceClassOf(name));
        if (added.Length == 0) return tag.Value;
        var classAttr = ClassAttrRx.Match(attrText);
        var newAttrs = classAttr.Success
            ? attrText[..classAttr.Index] + classAttr.Groups[1].Value + "\""
                + (classAttr.Groups[2].Success ? classAttr.Groups[2].Value : classAttr.Groups[3].Success ? classAttr.Groups[3].Value : classAttr.Groups[4].Value)
                + added + "\"" + attrText[(classAttr.Index + classAttr.Length)..]
            : attrText + " class=\"" + added.ToString().TrimStart() + "\"";
        return "<" + tag.Groups[1].Value + newAttrs + tag.Groups[3].Value + ">";
    }
}
