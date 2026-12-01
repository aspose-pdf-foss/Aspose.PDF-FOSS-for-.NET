using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    private static readonly Regex FragmentTagRx = new(
        @"<(/?)([a-zA-Z][\w-]*)((?:[^>""']|""[^""]*""|'[^']*')*)>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexLimits.Timeout);

    private static readonly Regex StyleAttrRx = new(
        @"\sstyle\s*=\s*(?:""([^""]*)""|'([^']*)')",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);

    /// <summary>Elements a sheet rule never reaches through the inline style: the document scaffolding (whose body
    /// rule the fragment flows read themselves) and the non-rendered elements.</summary>
    private static readonly HashSet<string> SheetInlineSkipTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "html", "head", "body", "style", "script", "meta", "link", "title", "br", "hr",
    };

    /// <summary>An HtmlFragment's own &lt;style&gt; rules cascaded onto its elements: each element takes the
    /// declarations of the rules its tag, classes and id select - also under one open ancestor, for the two-part
    /// descendant rules - weakest first, written ahead of its own style attribute, which still wins. The fragment
    /// layouts read inline styles; a fragment without a sheet comes back unchanged. A sheet the fragment
    /// links by a full local path, or by a path under the base path its load options name, counts as its own.</summary>
    internal static string InlineFragmentSheet(string html, string? basePath = null)
    {
        html = InlineFragmentLinkedSheets(html, basePath);
        if (html.IndexOf("<style", StringComparison.OrdinalIgnoreCase) < 0) return html;
        // (an import statement names a sheet of faces, which the layouts load from the fragment as it
        //  was given; its address may hold the characters that end a declaration)
        html = SafeRegex.Replace(FragmentImportRx, html, "");
        var sheet = ParseStyleSheet(html);
        if (!sheet.Keys.Any(k => !k.Equals("body", StringComparison.OrdinalIgnoreCase)
                && !k.Equals("html", StringComparison.OrdinalIgnoreCase)))
            return html;
        var open = new List<(string Tag, List<string> Hooks)>();
        var inStyle = false;
        return SafeRegex.Replace(FragmentTagRx, html, m =>
        {
            var tag = m.Groups[2].Value.ToLowerInvariant();
            if (tag == "style") { inStyle = m.Groups[1].Length == 0; return m.Value; }
            if (inStyle) return m.Value;
            if (m.Groups[1].Length > 0)
            {
                var at = open.FindLastIndex(o => o.Tag == tag);
                if (at >= 0) open.RemoveRange(at, open.Count - at);
                return m.Value;
            }
            var attrs = m.Groups[3].Value;
            var hooks = SelectorHooks(tag, attrs);
            var selfClosing = attrs.EndsWith("/", StringComparison.Ordinal) || VoidTags.Contains(tag);
            var result = SheetInlineSkipTags.Contains(tag) ? m.Value : WithSheetDeclarations(m.Value, sheet, tag, hooks, open);
            if (!selfClosing) open.Add((tag, hooks));
            return result;
        });
    }

    /// <summary>Every sheet a fragment links by a full local path, read into a style element in the
    /// link's place. A relative link is looked for under the base path the caller named; without one
    /// it stays as it is: a fragment has no folder of its own to look in.</summary>
    private static string InlineFragmentLinkedSheets(string html, string? basePath)
    {
        if (html.IndexOf("<link", StringComparison.OrdinalIgnoreCase) < 0) return html;
        return SafeRegex.Replace(html, @"<link(?=[^>]*\brel\s*=\s*[""']?stylesheet)[^>]*>", m =>
        {
            var href = SafeRegex.Match(m.Value, @"\bhref\s*=\s*(?:""(?<h>[^""]*)""|'(?<h>[^']*)'|(?<h>[^\s>]+))", RegexOptions.IgnoreCase);
            if (!href.Success) return m.Value;
            try
            {
                var path = IO.CallerPaths.FileUriToPath(DecodeEntities(href.Groups["h"].Value));
                if (!System.IO.Path.IsPathRooted(path))
                {
                    if (string.IsNullOrEmpty(basePath) || path.Contains("://", StringComparison.Ordinal)) return m.Value;
                    path = System.IO.Path.Combine(basePath, path);
                }
                if (!System.IO.File.Exists(path)) return m.Value;
                var css = System.IO.File.ReadAllText(path);
                return "<style>" + css.Replace("</style", @"<\/style",StringComparison.OrdinalIgnoreCase) + "</style>";
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return m.Value;
            }
        }, RegexOptions.IgnoreCase);
    }

    /// <summary>An @import statement: its address in url(...) or quotes, any media list, up to its semicolon.</summary>
    private static readonly Regex FragmentImportRx = new(
        @"@import\s+(?:url\(\s*(?:""(?<u>[^""]*)""|'(?<u>[^']*)'|(?<u>[^)]*))\s*\)|""(?<u>[^""]*)""|'(?<u>[^']*)')[^;{}]*;?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);

    /// <summary>One face a fragment's sheet declares with @font-face: its family, weight and slant,
    /// and the sources that may carry its program, in the order the sheet names them.</summary>
    internal sealed record FragmentFace(string Family, int Weight, bool Italic, IReadOnlyList<string> Sources);

    private const int RegularWeight = 400;
    private const int BoldWeight = 700;

    /// <summary>The faces a fragment's own sheets declare - in a style element, or in a sheet one of
    /// them imports from a web address (not asked for when the options keep the conversion off the
    /// web). A fragment without such a sheet declares none.</summary>
    internal static List<FragmentFace> FragmentFaces(string html, HtmlLoadOptions? options)
    {
        var faces = new List<FragmentFace>();
        if (html.IndexOf("@font-face", StringComparison.OrdinalIgnoreCase) < 0
            && html.IndexOf("@import", StringComparison.OrdinalIgnoreCase) < 0) return faces;
        foreach (var sheet in SafeRegex.Matches(html, @"<style\b[^>]*>(.*?)</style\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline).Select(m => m.Groups[1].Value))
        {
            var css = SafeRegex.Replace(FragmentImportRx, sheet,
                m => options?.WithoutExternalResources == true ? "" : ImportedSheetText(m.Groups["u"].Value));
            AddSheetFaces(css, faces);
        }
        return faces;
    }

    /// <summary>The faces one sheet's @font-face rules declare, appended to <paramref name="faces"/> in sheet order.</summary>
    private static void AddSheetFaces(string css, List<FragmentFace> faces)
    {
        foreach (var body in SafeRegex.Matches(css, @"@font-face\s*\{(?<b>[^{}]*)\}", RegexOptions.IgnoreCase | RegexOptions.Singleline).Select(m => m.Groups["b"].Value))
        {
            var family = SafeRegex.Match(body, @"font-family\s*:\s*([^;]+)", RegexOptions.IgnoreCase).Groups[1].Value.Trim().Trim('"', '\'').Trim();
            var sources = SafeRegex.Matches(body, @"url\(\s*[""']?(?<u>[^""')]+)[""']?\s*\)", RegexOptions.IgnoreCase).Select(u => u.Groups["u"].Value.Trim()).ToList();
            if (family.Length == 0 || sources.Count == 0) continue;
            var weightText = SafeRegex.Match(body, @"font-weight\s*:\s*([^;]+)", RegexOptions.IgnoreCase).Groups[1].Value.Trim();
            var weight = weightText.Equals("bold", StringComparison.OrdinalIgnoreCase) ? BoldWeight
                : int.TryParse(weightText.Split(' ')[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var w) ? w : RegularWeight;
            var italic = SafeRegex.IsMatch(body, @"font-style\s*:\s*(italic|oblique)", RegexOptions.IgnoreCase);
            faces.Add(new FragmentFace(family, weight, italic, sources));
        }
    }

    /// <summary>The text of a sheet imported from a web address; empty when it does not answer.</summary>
    private static string ImportedSheetText(string address) =>
        FetchRemoteImage(address.Trim()) is { Length: > 0 } bytes ? Encoding.UTF8.GetString(bytes) : "";

    /// <summary>The declared face that draws <paramref name="family"/> at a weight and slant: of the
    /// family's faces with the slant asked for (any slant when it has none), the one whose weight is
    /// nearest to bold or to regular. Null when the sheet declares no face of the family.</summary>
    internal static FragmentFace? ChooseFragmentFace(List<FragmentFace> faces, string family, bool bold, bool italic)
    {
        var ofFamily = faces.Where(f => f.Family.Equals(family, StringComparison.OrdinalIgnoreCase)).ToList();
        if (ofFamily.Count == 0) return null;
        var slanted = ofFamily.Where(f => f.Italic == italic).ToList();
        var target = bold ? BoldWeight : RegularWeight;
        return (slanted.Count > 0 ? slanted : ofFamily).OrderBy(f => Math.Abs(f.Weight - target)).First();
    }

    /// <summary>The TrueType program of a declared face: the first of its sources that answers with
    /// one (a WOFF container is unwrapped); null when none does.</summary>
    internal static byte[]? FragmentFaceProgram(FragmentFace face)
    {
        foreach (var source in face.Sources)
        {
            byte[]? bytes = null;
            try
            {
                if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    var comma = source.IndexOf(',');
                    if (comma > 0 && source.IndexOf("base64", 0, comma, StringComparison.OrdinalIgnoreCase) >= 0)
                        bytes = System.Convert.FromBase64String(source[(comma + 1)..]);
                }
                else bytes = FetchRemoteImage(source);
                if (bytes is { Length: > 4 } && bytes[0] == (byte)'w' && bytes[1] == (byte)'O' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F')
                    bytes = TryUnwrapWoff(bytes);
                if (bytes is not { Length: > 4 }) continue;
#pragma warning disable S1848 // constructed only to validate the font program - it throws on a bad one
                new Text.GlyphOutlineParser(bytes);
#pragma warning restore S1848
                return bytes;
            }
            catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or IndexOutOfRangeException or System.IO.IOException)
            {
                // an unreadable source: the next one
            }
        }
        return null;
    }

    /// <summary>The simple selectors one element answers to: its tag, each class bare and tag-qualified, its id.</summary>
    private static List<string> SelectorHooks(string tag, string attrs)
    {
        var hooks = new List<string> { tag };
        if (SafeRegex.Match(attrs, @"\sclass\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>""']+))", RegexOptions.IgnoreCase) is { Success: true } cm)
            foreach (var c in (cm.Groups[1].Success ? cm.Groups[1].Value : cm.Groups[2].Success ? cm.Groups[2].Value : cm.Groups[3].Value)
                         .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                hooks.Add("." + c);
                hooks.Add(tag + "." + c);
            }
        if (SafeRegex.Match(attrs, @"\sid\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>""']+))", RegexOptions.IgnoreCase) is { Success: true } im)
            hooks.Add("#" + (im.Groups[1].Success ? im.Groups[1].Value : im.Groups[2].Success ? im.Groups[2].Value : im.Groups[3].Value));
        return hooks;
    }

    /// <summary>The start tag with the declarations of every rule that selects it, in specificity order (simple
    /// selectors, then descendant rules under its open ancestors), ahead of its own style attribute.</summary>
    private static string WithSheetDeclarations(string startTag, Dictionary<string, Dictionary<string, string>> sheet,
        string tag, List<string> hooks, List<(string Tag, List<string> Hooks)> open)
    {
        var decls = new StringBuilder();
        void Take(string selector)
        {
            if (!sheet.TryGetValue(selector, out var rule)) return;
            foreach (var kv in rule) decls.Append(kv.Key).Append(':').Append(kv.Value).Append(';');
        }
        foreach (var hook in hooks.Where(h => h[0] != '#')) Take(hook);
        foreach (var anc in open)
            foreach (var ah in anc.Hooks)
                foreach (var hook in hooks)
                    Take(ah + " " + hook);
        foreach (var hook in hooks.Where(h => h[0] == '#')) Take(hook);
        if (decls.Length == 0) return startTag;
        var own = SafeRegex.Match(StyleAttrRx, startTag);
        if (!own.Success)
        {
            var end = startTag.EndsWith("/>", StringComparison.Ordinal) ? startTag.Length - 2 : startTag.Length - 1;
            return startTag[..end] + " style=\"" + decls.Replace("\"", "'") + "\"" + startTag[end..];
        }
        var ownValue = own.Groups[1].Success ? own.Groups[1].Value : own.Groups[2].Value;
        var quote = own.Groups[1].Success ? '"' : '\'';
        var merged = decls.Replace(quote.ToString(), quote == '"' ? "'" : "\"") + ownValue;
        return startTag[..own.Index] + " style=" + quote + merged + quote + startTag[(own.Index + own.Length)..];
    }
}
