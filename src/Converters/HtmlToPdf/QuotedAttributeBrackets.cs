using System.Text;

namespace Aspose.Pdf.Converters;

// A quoted attribute value may hold angle brackets - a server template's tag left in a link's address
// (`href='<wps:url file="x"/>'`). The scans of the markup read a tag up to its first `>`, so the value's own bracket
// ended the tag and the rest of it was laid out as text. The brackets inside a quoted value are spelt as character
// references, which a value reads back as the same characters.
internal static partial class HtmlToPdfConverter
{
    /// <summary>The elements whose content is raw text: nothing in it is a tag but their own closing one.</summary>
    private static readonly string[] RawTextElements = { "script", "style", "textarea", "title", "xmp" };

    /// <summary>The markup with the angle brackets inside its tags' quoted attribute values spelt as character
    /// references; a document holding none comes back as it is. A quote that is not closed before the tag's own end -
    /// one followed by more of the tag, or by the tag's close - is no value's and is left alone.</summary>
    private static string SpellBracketsInQuotedAttributes(string html)
    {
        StringBuilder? spelt = null;
        var copied = 0;
        var at = 0;
        while (at < html.Length && (at = html.IndexOf('<', at)) >= 0)
        {
            if (string.CompareOrdinal(html, at, "<!--", 0, 4) == 0)
            {
                var end = html.IndexOf("-->", at + 4, StringComparison.Ordinal);
                if (end < 0) break;
                at = end + 3;
                continue;
            }
            if (at + 1 >= html.Length || !IsAsciiLetter(html[at + 1])) { at++; continue; }
            var nameEnd = at + 1;
            while (nameEnd < html.Length && (char.IsLetterOrDigit(html[nameEnd]) || html[nameEnd] is ':' or '-')) nameEnd++;
            var name = html.Substring(at + 1, nameEnd - at - 1);
            at = SpellTagValues(html, nameEnd, ref spelt, ref copied);
            if (Array.Exists(RawTextElements, raw => raw.Equals(name, StringComparison.OrdinalIgnoreCase))
                && html.IndexOf("</" + name, at, StringComparison.OrdinalIgnoreCase) is var close and >= 0)
                at = close;
        }
        if (spelt is null) return html;
        spelt.Append(html, copied, html.Length - copied);
        return spelt.ToString();
    }

    private static bool IsAsciiLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    /// <summary>Reads a tag from the end of its name to its closing bracket, spelling the brackets of each quoted value
    /// into <paramref name="spelt"/>; returns where the tag ends.</summary>
    private static int SpellTagValues(string html, int at, ref StringBuilder? spelt, ref int copied)
    {
        var afterEquals = false;
        for (; at < html.Length; at++)
        {
            var c = html[at];
            if (c == '>') return at + 1;
            if (c == '<') return at;
            if (c is '"' or '\'' && afterEquals && ValueEnd(html, at) is var end and > 0)
            {
                for (var i = at + 1; i < end; i++)
                {
                    if (html[i] is not ('<' or '>')) continue;
                    spelt ??= new StringBuilder(html.Length + 16);
                    spelt.Append(html, copied, i - copied).Append(html[i] == '<' ? "&lt;" : "&gt;");
                    copied = i + 1;
                }
                at = end;
            }
            if (!char.IsWhiteSpace(c)) afterEquals = c == '=';
        }
        return at;
    }

    /// <summary>Where the value a quote opens at <paramref name="open"/> closes: at the same quote followed by
    /// white space, a solidus or the tag's end - or nowhere (0), the quote opening no value that closes so.</summary>
    private static int ValueEnd(string html, int open)
    {
        var close = html.IndexOf(html[open], open + 1);
        if (close < 0 || close + 1 >= html.Length) return 0;
        return html[close + 1] is '>' or '/' || char.IsWhiteSpace(html[close + 1]) ? close : 0;
    }
}
