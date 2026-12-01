using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    private const double TextTransformViewportWPx = 816.0;
    private const double TextTransformViewportHPx = 1056.0;

    /// <summary>The markup with every text the sheet's `text-transform` reaches written in the case it states.
    /// The property is inherited, so the cascade is read element by element down the tree - a rule, then the
    /// element's own style over it - and each text node takes its parent's value: `uppercase` and `lowercase`
    /// rewrite it (character references stay as written), anything else leaves it alone.</summary>
    private static string WithTextTransformsApplied(string html, HtmlLoadOptions? options)
    {
        if (html.IndexOf("text-transform", StringComparison.OrdinalIgnoreCase) < 0) return html;
        var sheet = FbReadSheet(html, options, TextTransformViewportWPx, TextTransformViewportHPx);
        // (script, style and comment bodies are no markup: blanked in place, so the tree's positions stay the source's)
        var masked = SafeRegex.Replace(html, @"<(script|style)\b[^>]*>[\s\S]*?</\1\s*>|<!--[\s\S]*?-->", m => new string(' ', m.Length), RegexOptions.IgnoreCase);
        var edits = new List<(int From, int To, bool Upper)>();
        CollectTextTransforms(sheet, ParseDom(masked), "none", edits);
        if (edits.Count == 0) return html;
        var sb = new StringBuilder(html);
        for (var i = edits.Count - 1; i >= 0; i--)
        {
            var (from, to, upper) = edits[i];
            var text = html.Substring(from, to - from);
            sb.Remove(from, to - from).Insert(from, CaseOutsideReferences(text, upper));
        }
        return sb.ToString();
    }

    private static void CollectTextTransforms(FbSheet sheet, HtmlNode node, string inherited, List<(int From, int To, bool Upper)> edits)
    {
        foreach (var child in node.Children)
        {
            if (child.Tag.Length == 0)
            {
                if (inherited is "uppercase" or "lowercase" && child.SrcEnd > child.SrcIndex && child.Text.Trim().Length > 0)
                    edits.Add((child.SrcIndex, child.SrcEnd, inherited == "uppercase"));
                continue;
            }
            var own = FbSheetDecls(sheet, child).TryGetValue("text-transform", out var stated) ? stated.Trim().ToLowerInvariant() : "inherit";
            CollectTextTransforms(sheet, child, own is "inherit" or "" ? inherited : own, edits);
        }
    }

    /// <summary>The text in upper or lower case, its character references (`&amp;nbsp;`, `&amp;#233;`) as written.</summary>
    private static string CaseOutsideReferences(string text, bool upper)
        => SafeRegex.Replace(text, @"&#?\w+;|[^&]+|&", m => m.Value.Length > 1 && m.Value[0] == '&' && m.Value[^1] == ';'
            ? m.Value : upper ? m.Value.ToUpperInvariant() : m.Value.ToLowerInvariant());
}
