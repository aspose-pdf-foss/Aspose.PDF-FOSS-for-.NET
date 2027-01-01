using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

// A page whose attribute quotes are written escaped (`style=\"width:99%;margin:10px 5px\"`, a JSON-escaped
// export pasted as markup) and that holds no form control: its attributes are read as HTML reads them.
internal static partial class HtmlToPdfConverter
{
    private static readonly Regex EscapedQuoteTagRx = new(@"<([a-zA-Z][\w-]*)\b([^<>]*=\\""[^<>]*)>",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    private static readonly Regex EscapedQuoteAttributeRx = new(@"\s*([\w:-]+)\s*=\\""(.*?)(?:\\""|$)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.Singleline, RegexLimits.Timeout);

    private static readonly Regex StyleDeclarationRx = new(@"^\s*[\w-]+\s*:\s*[^\s\\""]+\s*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    private static readonly Regex OwnSheetRx = new(@"<style\b[^>]*>[^<]*\{",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    private const string EscapedBorderAttribute = "border=\\\"";

    private static readonly Regex FormControlTagRx = new(@"<(?:input|select|textarea|button)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>The markup with every escaped-quote attribute spelt as a browser parses it. The value is unquoted, so it
    /// ends at the first white space and keeps both escaped quotes: an id, a class or a width so written names nothing;
    /// a style keeps only the whole declarations between its first one, whose property opens with the stray quote, and
    /// the white space - `style=\"width:99%;margin:10px 5px 0px 7px;\"` states `margin:10px` and nothing else (Chrome:
    /// such a table stands 10 px in on every side at its content width, its cells' escaped paddings unread). The page
    /// of form controls keeps its own reading, see the escaped-attribute dialect; so does a page with no sheet of
    /// its own, which nothing styles, and one whose tables carry an escaped `border`, an attribute that frames
    /// the grid by standing there whatever its value.</summary>
    internal static string EscapedQuoteAttributesAsParsed(string html)
    {
        if (!HasEscapedAttributeQuote(html) || SafeRegex.IsMatch(FormControlTagRx, html)) return html;
        if (!SafeRegex.IsMatch(OwnSheetRx, html) || html.Contains(EscapedBorderAttribute, StringComparison.OrdinalIgnoreCase)) return html;
        return SafeRegex.Replace(EscapedQuoteTagRx, html, tag =>
            "<" + tag.Groups[1].Value + SafeRegex.Replace(EscapedQuoteAttributeRx, tag.Groups[2].Value, EscapedQuoteAttributeAsParsed) + ">");
    }

    private static string EscapedQuoteAttributeAsParsed(Match attribute)
    {
        if (!attribute.Groups[1].Value.Equals("style", StringComparison.OrdinalIgnoreCase)) return "";
        var value = attribute.Groups[2].Value;
        var end = value.IndexOfAny(HtmlWhiteSpace);
        // (unbroken to its closing quote, the value's last declaration carries that quote: it states nothing either)
        var pieces = (end < 0 ? value + "\\\"" : value[..end]).Split(';');
        var kept = pieces.Skip(1).Take(Math.Max(0, pieces.Length - (end < 0 ? 2 : 1)))
            .Where(piece => SafeRegex.IsMatch(StyleDeclarationRx, piece)).Select(piece => piece.Trim());
        var style = string.Join(";", kept);
        return style.Length == 0 ? "" : " style=\"" + style + "\"";
    }

    private static readonly char[] HtmlWhiteSpace = { ' ', '\t', '\r', '\n', '\f' };
}
