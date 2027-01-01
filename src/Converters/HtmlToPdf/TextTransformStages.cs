using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    private const double TextTransformViewportWPx = 816.0;
    private const double TextTransformViewportHPx = 1056.0;

    /// <summary>The markup with every text the sheet's `text-transform` reaches written in the case it states.
    /// The property is inherited, so the cascade is read element by element down the tree - a rule, then the
    /// element's own style over it - and each text node takes its parent's value: `uppercase`, `lowercase`
    /// and `capitalize` rewrite it (character references stay as written), anything else leaves it alone. A
    /// block's `::first-letter` rule that states a case is applied to the first letter of its text, over the
    /// block's own (`.name { text-transform: lowercase } .name::first-letter { text-transform: uppercase }`
    /// writes "Boat mooring records").</summary>
    private static string WithTextTransformsApplied(string html, HtmlLoadOptions? options)
    {
        if (html.IndexOf("text-transform", StringComparison.OrdinalIgnoreCase) < 0) return html;
        var sheet = FbReadSheet(html, options, TextTransformViewportWPx, TextTransformViewportHPx);
        // (script, style and comment bodies are no markup: blanked in place, so the tree's positions stay the source's)
        var masked = SafeRegex.Replace(html, @"<(script|style)\b[^>]*>[\s\S]*?</\1\s*>|<!--[\s\S]*?-->", m => new string(' ', m.Length), RegexOptions.IgnoreCase);
        var edits = new List<(int From, int To, string Case, string First)>();
        CollectTextTransforms(sheet, ParseDom(masked), "none", null, edits);
        if (edits.Count == 0) return html;
        var sb = new StringBuilder(html);
        for (var i = edits.Count - 1; i >= 0; i--)
        {
            var (from, to, letterCase, first) = edits[i];
            var text = CaseOutsideReferences(html.Substring(from, to - from), letterCase);
            if (first.Length > 0) text = WithFirstLetterInCase(text, first);
            sb.Remove(from, to - from).Insert(from, text);
        }
        return sb.ToString();
    }

    /// <summary>A block's first-letter case, waiting for the first text of the block.</summary>
    private sealed class FirstLetterCase
    {
        public string Case = "";
        public bool Spent;
    }

    private static void CollectTextTransforms(FbSheet sheet, HtmlNode node, string inherited, FirstLetterCase? first, List<(int From, int To, string Case, string First)> edits)
    {
        foreach (var child in node.Children)
        {
            if (child.Tag.Length == 0)
            {
                if (child.SrcEnd <= child.SrcIndex || child.Text.Trim().Length == 0) continue;
                var firstCase = first is { Spent: false } ? first.Case : "";
                if (first is not null) first.Spent = true;
                if (inherited is "uppercase" or "lowercase" or "capitalize" || firstCase.Length > 0)
                    edits.Add((child.SrcIndex, child.SrcEnd, inherited, firstCase));
                continue;
            }
            var decls = FbSheetDecls(sheet, child);
            var own = decls.TryGetValue("text-transform", out var stated) ? StripImportant(stated).ToLowerInvariant() : "inherit";
            CollectTextTransforms(sheet, child, own is "inherit" or "" ? inherited : own, FirstLetterOf(sheet, child, decls) ?? first, edits);
        }
    }

    private static readonly HashSet<string> InlineTags = new(StringComparer.Ordinal) { "span", "a", "b", "i", "em", "strong", "u", "small", "font", "sub", "sup", "code", "label" };

    /// <summary>The case an element's `::first-letter` rule states, when the element is a block container (an
    /// inline element has no first letter of its own unless the sheet makes it a block or an inline block).</summary>
    private static FirstLetterCase? FirstLetterOf(FbSheet sheet, HtmlNode el, Dictionary<string, string> decls)
    {
        if (!FbCascade(sheet, el, "first-letter").TryGetValue("text-transform", out var stated)) return null;
        var letterCase = StripImportant(stated).Trim().ToLowerInvariant();
        if (letterCase is not ("uppercase" or "lowercase" or "capitalize")) return null;
        var display = decls.TryGetValue("display", out var d) ? StripImportant(d).Trim().ToLowerInvariant() : "";
        if (InlineTags.Contains(el.Tag) && display is not ("block" or "inline-block" or "table-cell" or "list-item" or "flex")) return null;
        return new FirstLetterCase { Case = letterCase };
    }

    /// <summary>The text with its first letter in a case (white space and punctuation ahead of it, and a
    /// character reference, are passed over).</summary>
    private static string WithFirstLetterInCase(string text, string letterCase)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '&') return text;
            if (!char.IsLetter(text[i])) continue;
            var letter = letterCase == "lowercase" ? char.ToLowerInvariant(text[i]) : char.ToUpperInvariant(text[i]);
            return text[..i] + letter + text[(i + 1)..];
        }
        return text;
    }

    /// <summary>The text in the case a `text-transform` states, its character references (`&amp;nbsp;`, `&amp;#233;`) as written.</summary>
    private static string CaseOutsideReferences(string text, string letterCase)
        => SafeRegex.Replace(text, @"&#?\w+;|[^&]+|&", m => m.Value.Length > 1 && m.Value[0] == '&' && m.Value[^1] == ';'
            ? m.Value : InCase(m.Value, letterCase));

    private static string InCase(string text, string letterCase) => letterCase switch
    {
        "uppercase" => text.ToUpperInvariant(),
        "lowercase" => text.ToLowerInvariant(),
        "capitalize" => SafeRegex.Replace(text, @"(?<![\p{L}\p{N}'\u2019])\p{Ll}", m => m.Value.ToUpperInvariant()),
        _ => text,
    };
}
