using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    // The page's sheet reaching into its inline drawings: a rule of the page that names a class or an id an inline
    // svg holds styles that svg's elements as it does in a browser (a diagram library's sheet says its links are
    // not filled and its editing handles not shown). Each drawing is rendered on its own, so the rules that can
    // reach it go with it, as a style element at its start - its own style elements, coming after, still win.

    /// <summary>The properties of a page rule a drawing's elements take.</summary>
    private static readonly HashSet<string> SvgSheetProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "fill", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin", "stroke-dasharray", "stroke-dashoffset",
        "fill-rule", "fill-opacity", "stroke-opacity", "opacity", "visibility", "display", "text-anchor",
        "font-family", "font-size", "font-weight", "font-style", "text-decoration", "color",
    };

    private const double RootEmPx = 16;

    /// <summary>The page's rules a drawing can take, each under the class or id its subject names: the rules of the
    /// page's style elements outside its drawings, but for those inside an at-rule, those whose selector tests more
    /// than tags, classes and ids, and those that name neither a class nor an id.</summary>
    private static List<(string Key, string Rule)> PageRulesForDrawings(string htmlWithoutDrawings)
    {
        var rules = new List<(string Key, string Rule)>();
        foreach (Match block in SafeRegex.Matches(htmlWithoutDrawings, @"<style\b[^>]*>([\s\S]*?)</style\s*>", RegexOptions.IgnoreCase))
        {
            var sheet = SafeRegex.Replace(block.Groups[1].Value, @"/\*[\s\S]*?\*/", "");
            sheet = SafeRegex.Replace(sheet, @"@[^{};]*\{(?:[^{}]*\{[^{}]*\})*[^{}]*\}|@[^{};]*;", "");
            foreach (Match rule in SafeRegex.Matches(sheet, @"([^{}]+)\{([^{}]*)\}"))
            {
                var declarations = DrawingDeclarations(rule.Groups[2].Value);
                if (declarations.Length == 0) continue;
                foreach (var selector in rule.Groups[1].Value.Split(','))
                    if (DrawingRuleKey(selector.Trim()) is { } key) rules.Add((key, selector.Trim() + " { " + declarations + " }"));
            }
        }
        return rules;
    }

    /// <summary>The class or id the subject of a selector names (`.link .connection` is `connection`); null for
    /// a selector a drawing's rules cannot hold - a pseudo-class, an attribute test, a sibling - or one that names
    /// no class or id.</summary>
    private static string? DrawingRuleKey(string selector)
    {
        if (selector.Length == 0 || selector.IndexOfAny(new[] { ':', '[', '+', '~', '*', '(' }) >= 0) return null;
        var subject = selector.Split(new[] { ' ', '>', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[^1];
        var mark = subject.LastIndexOfAny(new[] { '.', '#' });
        return mark < 0 || mark == subject.Length - 1 ? null : subject[(mark + 1)..];
    }

    /// <summary>A rule's declarations a drawing's elements take, as they are to be read there: a rem is 16 px, an
    /// !important is dropped, a display other than none says nothing about a drawing's element.</summary>
    private static string DrawingDeclarations(string body)
    {
        var kept = new StringBuilder();
        foreach (var declaration in body.Split(';'))
        {
            var colon = declaration.IndexOf(':');
            if (colon <= 0) continue;
            var name = declaration[..colon].Trim();
            var value = SafeRegex.Replace(declaration[(colon + 1)..], @"!\s*important", "", RegexOptions.IgnoreCase).Trim();
            if (value.Length == 0 || !SvgSheetProperties.Contains(name)) continue;
            if (name.Equals("display", StringComparison.OrdinalIgnoreCase) && !value.Equals("none", StringComparison.OrdinalIgnoreCase)) continue;
            if (SafeRegex.Match(value, @"^([\d.]+)rem$", RegexOptions.IgnoreCase) is { Success: true } rem
                && double.TryParse(rem.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var count))
                value = (count * RootEmPx).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "px";
            if (kept.Length > 0) kept.Append("; ");
            kept.Append(name).Append(": ").Append(value);
        }
        return kept.ToString();
    }

    /// <summary>The drawing with the page's rules that name one of its classes or ids set at its start; the
    /// drawing as it is where none does.</summary>
    private static string WithThePageRules(string svg, List<(string Key, string Rule)> pageRules)
    {
        if (pageRules.Count == 0) return svg;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match attribute in SafeRegex.Matches(svg, @"\s(?:class|id)\s*=\s*(?:""([^""]*)""|'([^']*)')", RegexOptions.IgnoreCase))
            foreach (var name in (attribute.Groups[1].Value + attribute.Groups[2].Value).Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                names.Add(name);
        var rootEnd = svg.IndexOf('>');
        if (names.Count == 0 || rootEnd < 0 || svg[rootEnd - 1] == '/') return svg;
        var sheet = new StringBuilder();
        foreach (var (key, rule) in pageRules)
            if (names.Contains(key)) sheet.Append(rule).Append('\n');
        return sheet.Length == 0
            ? svg
            : svg.Insert(rootEnd + 1, "<style><![CDATA[\n" + sheet.Replace("]]>", "") + "]]></style>");
    }
}
