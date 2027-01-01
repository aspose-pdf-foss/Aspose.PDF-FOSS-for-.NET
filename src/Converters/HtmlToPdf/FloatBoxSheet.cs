using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

// THE STYLED SHEET: the float-box formatter's third claim - a standards-mode page whose linked
// stylesheet declares its own faces (@font-face programs beside the page) and lays the page out
// by media features (a responsive site's factsheet). The reference converter (probed on
// synthetic fixtures) reads the sheet as media type PRINT in a real feature context - width and
// height are the page's content box in CSS px, the device 1024 x 768 - keeps a query's block in
// its source-order place when it evaluates true, cascades by specificity then source order,
// renders ::before / ::after content (attr() included), embeds the @font-face programs and sets
// the text in them, and lays the kept rules out as the same block / float / table flow.
internal static partial class HtmlToPdfConverter
{
    private const double FbRootFontPx = 16.0;                 // 1 rem
    private const double FbDeviceWidthPx = 1024.0;            // the media context's device (probed: fixed)
    private const double FbDeviceHeightPx = 768.0;
    private const int FbSpecId = 100, FbSpecClass = 10, FbSpecTag = 1;

    /// <summary>One compound of a selector and its relation to the compound on its left.</summary>
    private sealed class FbSelPart
    {
        public char Comb;                                     // '\0' first, ' ' descendant, '>' child, '+' adjacent, '~' sibling
        public string? Tag;                                   // null = any
        public string? Id;
        public List<string>? Classes;
        public List<(string name, string op, string val)>? Attrs;
        public List<string>? Pseudos;                         // pseudo-classes, lower case, with their argument
        public bool Universal;                                // a lone `*` kept as a compound of its own (the column claim)
    }

    private sealed class FbSheetRule
    {
        public List<FbSelPart> Parts = null!;
        public string? PseudoElement;                         // "before" / "after"; null = the element itself
        public bool Unsupported;                              // a pseudo the formatter cannot match: the rule never applies
        public Dictionary<string, string> Decls = null!;
        public Dictionary<string, string>? Important;
        public int Spec, Order;
    }

    /// <summary>A font program the sheet ships: measured with its own advances and kerning, embedded on first use.</summary>
    private sealed class FbFace
    {
        public string Family = "";
        public int Weight = RegularWeight;                   // the weight and slope its rule declares it for
        public bool Italic;
        public byte[] Ttf = null!;
        public Text.GlyphOutlineParser Glyphs = null!;
        public Text.TrueTypeParser Metrics = null!;
        public string Res = "";
        public Core.PdfIndirectRef? FontRef;
        public HashSet<int> Pages = new();
    }

    private sealed class FbSheet
    {
        public List<FbSheetRule> Rules = new();
        public Dictionary<string, List<FbFace>> Faces = new(StringComparer.OrdinalIgnoreCase);   // a family's faces, in sheet order
        public int FaceCount;
        public Dictionary<HtmlNode, Dictionary<string, string>> Computed = new();
        public Dictionary<HtmlNode, Dictionary<string, string>> Generated = new();   // a ::before / ::after node's declarations
        public HashSet<HtmlNode> GeneratedDone = new();
        public HtmlLoadOptions? Options;
        public Dictionary<string, List<FbSheetRule>>? RulesByKey;    // the rules by their subject's id, class or tag ("" = any element), built on first use
        public bool KeepsUniversal;                           // `*` is a compound: `a * b` and a bare `*` rule match as written
        public Dictionary<string, (int objNum, string embedName)> FontFileCache = new();
        public string Medium = "print";                       // the media type the queries are read in: the caller's, print unless screen
        public Dictionary<string, string>? PageDecls;         // the `@page` rule's declarations (no page selector), later ones winning
    }

    /// <summary>Why the styled-sheet claim declines a document, or null when it claims it: standards
    /// mode, no explicit margins, a sheet that declares its own faces from files beside the page and
    /// lays out by width media features, no frames.</summary>
    private static string? FbSheetDeclines(ConvertState cv, HtmlLoadOptions? options)
    {
        var html = cv.html;
        if (cv.marginsExplicit) return "margins";
        if (options is { HtmlMediaType: HtmlMediaType.Screen }) return "screen media";   // (the law is the PRINT context)
        if (ReadsInQuirksMode(html) && !ReadsInLimitedQuirks(html)) return "quirks";
        if (SafeRegex.IsMatch(html, @"<(frameset|iframe|svg)\b", RegexOptions.IgnoreCase)) return "frames";
        if (!SafeRegex.IsMatch(html, @"@font-face\s*\{[^}]*url\(\s*[""']?(?!https?:|data:)[^)]*\.(ttf|woff|otf)", RegexOptions.IgnoreCase)) return "no own faces";
        if (!SafeRegex.IsMatch(html, @"@media[^{]*\(\s*max-width\s*:", RegexOptions.IgnoreCase)) return "no width features";
        return null;
    }

    // ── the media context ────────────────────────────────────────────────────────────────────

    /// <summary>Does a media query hold in the context (print unless the caller asked for screen)? Types:
    /// the medium's own / all (and `not` another) yes, anything else no; a comma list holds when one term
    /// does; width / height are the viewport, device sizes the fixed device, orientation landscape;
    /// colour, grid, scan and resolution always hold; monochrome, aspect ratios, hover, pointer,
    /// preferences, vendor and unknown features never; the numeral of a value is read as px whatever its unit.</summary>
    private static bool FbMediaApplies(string query, double vpW, double vpH, string medium = "print")
    {
        query = query.Trim();
        if (query.Length == 0) return true;
        foreach (var termRaw in query.Split(','))
        {
            var term = termRaw.Trim().ToLowerInvariant();
            if (term.Length == 0) continue;
            var negate = false;
            if (term.StartsWith("only ")) term = term[5..].Trim();
            if (term.StartsWith("not ")) { negate = true; term = term[4..].Trim(); }
            var holds = true;
            foreach (var partRaw in SafeRegex.Split(term, @"\s+and\s+"))
            {
                var part = partRaw.Trim();
                if (part.Length == 0) continue;
                if (part[0] != '(') { holds &= part == medium || part == "all"; continue; }
                holds &= FbMediaFeatureHolds(part.Trim('(', ')').Trim(), vpW, vpH);
                if (!holds) break;
            }
            if (negate ? !holds : holds) return true;
        }
        return false;
    }

    private static bool FbMediaFeatureHolds(string feature, double vpW, double vpH)
    {
        var colon = feature.IndexOf(':');
        var name = (colon < 0 ? feature : feature[..colon]).Trim();
        var value = colon < 0 ? "" : feature[(colon + 1)..].Trim();
        var num = SafeRegex.Match(value, @"-?\d+(?:\.\d+)?");
        var n = num.Success ? double.Parse(num.Value, System.Globalization.CultureInfo.InvariantCulture) : double.NaN;
        string prefix = "";
        if (name.StartsWith("min-")) prefix = "min";
        else if (name.StartsWith("max-")) prefix = "max";
        var bare = prefix.Length > 0 ? name[4..] : name;
        double? measured = bare switch
        {
            "width" => vpW, "height" => vpH,
            "device-width" => FbDeviceWidthPx, "device-height" => FbDeviceHeightPx,
            _ => null,
        };
        if (measured is { } m)
        {
            if (double.IsNaN(n)) return prefix.Length == 0;      // a bare `(width)`
            return prefix switch { "min" => m >= n - FbEpsilon, "max" => m <= n + FbEpsilon, _ => Math.Abs(m - n) < FbEpsilon };
        }
        return bare switch
        {
            "orientation" => value == "landscape",
            "color" or "grid" or "scan" or "resolution" => true,
            _ => false,
        };
    }

    // ── reading the sheet ────────────────────────────────────────────────────────────────────

    /// <summary>Read every style block of the document (a linked sheet is inlined with its media
    /// attribute) into the rule list and the face table, in source order.</summary>
    private static FbSheet FbReadSheet(string html, HtmlLoadOptions? options, double vpW, double vpH, bool keepsUniversal = false)
    {
        var sheet = new FbSheet { Options = options, KeepsUniversal = keepsUniversal };
        if (options is { HtmlMediaType: HtmlMediaType.Screen }) sheet.Medium = "screen";
        var order = 0;
        foreach (var groups in SafeRegex.Matches(html, @"<style\b([^>]*)>([\s\S]*?)</style>", RegexOptions.IgnoreCase).Select(block => block.Groups))
        {
            var mediaAttr = SafeRegex.Match(groups[1].Value, @"\bmedia\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase);
            if (mediaAttr.Success && !FbMediaApplies(mediaAttr.Groups[1].Value, vpW, vpH, sheet.Medium)) continue;
            var css = SafeRegex.Replace(groups[2].Value, @"/\*[\s\S]*?\*/", "");
            css = SafeRegex.Replace(css, @"@(import|charset)\b[^;]*;", "", RegexOptions.IgnoreCase);
            FbReadCssBlock(sheet, css, ref order, vpW, vpH);
        }
        return sheet;
    }

    private static void FbReadCssBlock(FbSheet sheet, string css, ref int order, double vpW, double vpH)
    {
        var i = 0;
        while (i < css.Length)
        {
            var brace = css.IndexOf('{', i);
            if (brace < 0) break;
            var head = css[i..brace].Trim();
            var end = FbBlockEnd(css, brace);
            var body = css[(brace + 1)..end];
            i = end + 1;
            if (head.StartsWith("@media", StringComparison.OrdinalIgnoreCase))
            {
                if (FbMediaApplies(head[6..], vpW, vpH, sheet.Medium)) FbReadCssBlock(sheet, body, ref order, vpW, vpH);
                continue;
            }
            if (head.StartsWith("@font-face", StringComparison.OrdinalIgnoreCase)) { FbReadFontFace(sheet, body); continue; }
            if (head.Equals("@page", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var (name, value) in FbParseDecls(body).decls) (sheet.PageDecls ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))[name] = value;
                continue;
            }
            if (head.StartsWith("@", StringComparison.Ordinal)) continue;     // keyframes, a page selector's rule, supports: not laid out
            var (decls, important) = FbParseDecls(body);
            if (decls.Count == 0 && important is null) continue;
            foreach (var selRaw in head.Split(','))
            {
                var sel = selRaw.Trim();
                if (sel.Length == 0) continue;
                var rule = FbParseSelector(sel, sheet.KeepsUniversal);
                if (rule is null) continue;
                rule.Decls = decls;
                rule.Important = important;
                rule.Order = order++;
                sheet.Rules.Add(rule);
            }
        }
    }

    /// <summary>The index of the brace closing the block opened at <paramref name="open"/>.</summary>
    private static int FbBlockEnd(string css, int open)
    {
        var depth = 0;
        for (var j = open; j < css.Length; j++)
        {
            if (css[j] == '{') depth++;
            else if (css[j] == '}' && --depth == 0) return j;
        }
        return css.Length;
    }

    /// <summary>The declarations of a rule body: name to value, later declarations winning; the
    /// `!important` ones kept apart.</summary>
    private static (Dictionary<string, string> decls, Dictionary<string, string>? important) FbParseDecls(string body)
    {
        var decls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? important = null;
        foreach (var d in FbSplitDecls(body))
        {
            var colon = d.IndexOf(':');
            if (colon <= 0) continue;
            var name = d[..colon].Trim().ToLowerInvariant();
            var value = d[(colon + 1)..].Trim();
            if (name.Length == 0 || value.Length == 0) continue;
            var imp = value.IndexOf("!important", StringComparison.OrdinalIgnoreCase);
            if (imp >= 0) { (important ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))[name] = value[..imp].Trim(); continue; }
            decls[name] = value;
        }
        return (decls, important);
    }

    /// <summary>Split a rule body on the semicolons outside quotes and parentheses.</summary>
    private static List<string> FbSplitDecls(string body)
    {
        var parts = new List<string>();
        var sb = new StringBuilder();
        var depth = 0; var quote = '\0';
        foreach (var ch in body)
        {
            if (quote != '\0') { sb.Append(ch); if (ch == quote) { quote = '\0'; } continue; }
            if (ch is '"' or '\'') { quote = ch; sb.Append(ch); continue; }
            if (ch == '(') depth++; else if (ch == ')') depth--;
            if (ch == ';' && depth <= 0) { parts.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(ch);
        }
        if (sb.Length > 0) parts.Add(sb.ToString());
        return parts;
    }

    /// <summary>Parse one selector into its compounds; null when it is not a selector at all.</summary>
    private static FbSheetRule? FbParseSelector(string sel, bool keepsUniversal = false)
    {
        var rule = new FbSheetRule { Parts = new List<FbSelPart>() };
        var part = new FbSelPart();
        var i = 0;
        char pendingComb;
        void Close()
        {
            if (part.Tag is null && part.Id is null && part.Classes is null && part.Attrs is null && part.Pseudos is null && !part.Universal) return;
            rule.Parts.Add(part);
            part = new FbSelPart();
        }
        while (i < sel.Length)
        {
            var c = sel[i];
            if (char.IsWhiteSpace(c) || c is '>' or '+' or '~')
            {
                var comb = ' ';
                while (i < sel.Length && (char.IsWhiteSpace(sel[i]) || sel[i] is '>' or '+' or '~'))
                {
                    if (sel[i] is '>' or '+' or '~') comb = sel[i];
                    i++;
                }
                Close();
                pendingComb = comb;
                if (rule.Parts.Count > 0) part.Comb = pendingComb;
                continue;
            }
            if (c == '*') { part.Universal = keepsUniversal; i++; continue; }
            if (c == '#') { var j = FbIdentEnd(sel, i + 1); part.Id = sel[(i + 1)..j]; i = j; continue; }
            if (c == '.') { var j = FbIdentEnd(sel, i + 1); (part.Classes ??= new List<string>()).Add(sel[(i + 1)..j]); i = j; continue; }
            if (c == '[')
            {
                var j = sel.IndexOf(']', i);
                if (j < 0) return null;
                var m = SafeRegex.Match(sel[(i + 1)..j], @"^\s*([\w-]+)\s*(?:([~|^$*]?=)\s*[""']?([^""']*?)[""']?)?\s*$");
                if (!m.Success) return null;
                (part.Attrs ??= new List<(string, string, string)>()).Add((m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value, m.Groups[3].Value));
                i = j + 1;
                continue;
            }
            if (c == ':')
            {
                var dbl = i + 1 < sel.Length && sel[i + 1] == ':';
                var j = FbIdentEnd(sel, i + (dbl ? 2 : 1));
                var name = sel[(i + (dbl ? 2 : 1))..j].ToLowerInvariant();
                var arg = "";
                if (j < sel.Length && sel[j] == '(')
                {
                    var k = sel.IndexOf(')', j);
                    if (k < 0) return null;
                    arg = sel[(j + 1)..k].Trim();
                    j = k + 1;
                }
                i = j;
                if (name is "before" or "after") { rule.PseudoElement = name; continue; }
                // (a first letter's rule is kept for the one thing read off it: the case it states - TextTransformStages.cs)
                if (name == "first-letter") { rule.PseudoElement = name; continue; }
                if (name is "first-line" or "selection" or "placeholder") { rule.Unsupported = true; continue; }
                (part.Pseudos ??= new List<string>()).Add(arg.Length > 0 ? name + "(" + arg + ")" : name);
                continue;
            }
            if (char.IsLetter(c))
            {
                var j = FbIdentEnd(sel, i);
                part.Tag = sel[i..j].ToLowerInvariant();
                i = j;
                continue;
            }
            return null;                                         // not a selector this formatter reads
        }
        Close();
        if (rule.Parts.Count == 0) return null;
        foreach (var p in rule.Parts)
        {
            if (p.Id is not null) rule.Spec += FbSpecId;
            rule.Spec += ((p.Classes?.Count ?? 0) + (p.Attrs?.Count ?? 0) + (p.Pseudos?.Count ?? 0)) * FbSpecClass;
            if (p.Tag is not null) rule.Spec += FbSpecTag;
        }
        if (rule.PseudoElement is not null) rule.Spec += FbSpecTag;
        return rule;
    }

    private static int FbIdentEnd(string s, int from)
    {
        var j = from;
        while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] is '-' or '_' || s[j] > 127)) j++;
        return j;
    }

    /// <summary>An @font-face block: its family, the weight and slope it stands for, and the first program the page
    /// carries (a WOFF is unwrapped; EOT and SVG programs are passed over). The first rule of a family, weight and
    /// slope stands.</summary>
    private static void FbReadFontFace(FbSheet sheet, string body)
    {
        var (decls, _) = FbParseDecls(body);
        if (!decls.TryGetValue("font-family", out var famRaw) || !decls.TryGetValue("src", out var src)) return;
        var family = famRaw.Trim().Trim('"', '\'');
        if (family.Length == 0) return;
        var weight = FbFaceWeight(decls);
        var italic = decls.TryGetValue("font-style", out var slope)
            && (slope.Trim().StartsWith("italic", StringComparison.OrdinalIgnoreCase) || slope.Trim().StartsWith("oblique", StringComparison.OrdinalIgnoreCase));
        if (sheet.Faces.TryGetValue(family, out var known) && known.Exists(f => f.Weight == weight && f.Italic == italic)) return;
        foreach (Match u in SafeRegex.Matches(src, @"url\(\s*[""']?([^)""']+?)[""']?\s*\)", RegexOptions.IgnoreCase))
        {
            var url = u.Groups[1].Value.Trim();
            var lower = url.ToLowerInvariant();
            // (a protocol-relative source - `//cdn.example/face.woff2` - is a remote one too)
            if (lower.Contains(".eot") || lower.Contains(".svg") || lower.StartsWith("http:") || lower.StartsWith("https:") || lower.StartsWith("//")) continue;
            var bytes = LoadConverterImage(url, sheet.Options);
            if (bytes is null || bytes.Length < 12) continue;
            var sfnt = TryReadWoff(bytes) ?? (FbIsFontProgram(bytes) ? bytes : null);
            if (sfnt is null) continue;
            try
            {
                var metrics = new Text.TrueTypeParser(sfnt);
                metrics.Parse();
                var face = new FbFace
                {
                    Family = family, Weight = weight, Italic = italic, Ttf = sfnt, Glyphs = new Text.GlyphOutlineParser(sfnt),
                    Metrics = metrics, Res = "FF" + ++sheet.FaceCount,
                };
                if (known is null) sheet.Faces[family] = known = new List<FbFace>();
                known.Add(face);
                return;
            }
            catch { /* an unreadable program: try the next source */ }
        }
    }

    /// <summary>An OpenType program as it stands: TrueType outlines (version 1.0) or PostScript ones ('OTTO').</summary>
    private static bool FbIsFontProgram(byte[] bytes) =>
        (bytes[0] == 0x00 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] == 0x00) || Text.FontProgramFlavour.IsOpenTypeCff(bytes);

    /// <summary>The weight an @font-face rule stands for: its number, `bold`, or the regular one.</summary>
    private static int FbFaceWeight(Dictionary<string, string> decls)
    {
        if (!decls.TryGetValue("font-weight", out var raw)) return RegularWeight;
        var first = raw.Trim().Split(' ')[0];
        if (first.Equals("bold", StringComparison.OrdinalIgnoreCase)) return BoldWeight;
        return int.TryParse(first, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var weight)
            ? weight : RegularWeight;
    }

    /// <summary>The face of a sheet's family that draws a weight and slope: of those with the slope (of them all when
    /// none has it) the one nearest in weight, the first declared of two as near.</summary>
    private static FbFace FbSheetFace(List<FbFace> faces, bool bold, bool italic)
    {
        if (faces.Count == 1) return faces[0];
        var sloped = faces.FindAll(f => f.Italic == italic);
        var target = bold ? BoldWeight : RegularWeight;
        return (sloped.Count > 0 ? sloped : faces).OrderBy(f => Math.Abs(f.Weight - target)).First();
    }

    // ── matching and the cascade ─────────────────────────────────────────────────────────────

    private static bool FbPartMatches(FbSelPart p, HtmlNode el)
    {
        if (el.Tag.Length == 0) return false;
        if (p.Tag is not null && !p.Tag.Equals(FbSelectorTag(el), StringComparison.OrdinalIgnoreCase)) return false;
        if (p.Id is not null && !(el.Attrs is not null && el.Attrs.TryGetValue("id", out var id) && id.Trim() == p.Id)) return false;
        if (p.Classes is not null)
        {
            if (el.Attrs is null || !el.Attrs.TryGetValue("class", out var cls)) return false;
            var have = cls.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Classes.Any(c => Array.IndexOf(have, c) < 0)) return false;
        }
        if (p.Attrs is not null)
            foreach (var (name, op, val) in p.Attrs)
            {
                if (el.Attrs is null || !el.Attrs.TryGetValue(name, out var v)) return false;
                var ok = op switch
                {
                    "" => true,
                    "=" => v == val,
                    "~=" => Array.IndexOf(v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), val) >= 0,
                    "|=" => v == val || v.StartsWith(val + "-", StringComparison.Ordinal),
                    "^=" => val.Length > 0 && v.StartsWith(val, StringComparison.Ordinal),
                    "$=" => val.Length > 0 && v.EndsWith(val, StringComparison.Ordinal),
                    "*=" => val.Length > 0 && v.Contains(val, StringComparison.Ordinal),
                    _ => false,
                };
                if (!ok) return false;
            }
        if (p.Pseudos is not null && p.Pseudos.Any(ps => !FbPseudoClassMatches(ps, el))) return false;
        return true;
    }

    /// <summary>The structural pseudo-classes the formatter evaluates; the dynamic ones (hover, focus,
    /// visited, checked…) never hold on a printed page.</summary>
    private static bool FbPseudoClassMatches(string ps, HtmlNode el)
    {
        var paren = ps.IndexOf('(');
        var name = paren < 0 ? ps : ps[..paren];
        var arg = paren < 0 ? "" : ps[(paren + 1)..^1].Trim();
        // (the siblings are listed only for a pseudo-class that counts them, and once a parent - see FbElementSiblings)
        switch (name)
        {
            case "first-child": return FbElementIndex(el) == 0;
            case "last-child": return FbElementIndex(el) == FbElementSiblings(el).Count - 1;
            case "only-child": return FbElementSiblings(el).Count == 1;
            case "first-of-type": return FbTypeIndex(FbElementSiblings(el), el) == 0;
            case "last-of-type": return FbTypeIndex(FbElementSiblings(el), el) == FbTypeCount(FbElementSiblings(el), el) - 1;
            case "nth-child": return FbNthMatches(arg, FbElementIndex(el) + 1);
            case "nth-of-type": return FbNthMatches(arg, FbTypeIndex(FbElementSiblings(el), el) + 1);
            case "root": return el.Parent is null || el.Parent.Tag.Length == 0;
            case "empty": return el.Children.Count == 0;
            case "link": return el.Tag == "a" && el.Attrs is not null && el.Attrs.ContainsKey("href");
            case "not":
                var inner = FbParseSelector(arg);
                return inner is { Parts.Count: 1 } && !FbPartMatches(inner.Parts[0], el);
            default: return false;
        }
    }

    /// <summary>The element children of an element's parent, the element among them. The list is read once a
    /// parent and kept on it with each child's place - a rule that counts siblings is asked of every child, and
    /// listing the children anew for each made a parent of forty thousand rows cost its square; a parent whose
    /// children have changed in number since is listed again.</summary>
    private static List<HtmlNode> FbElementSiblings(HtmlNode el)
    {
        if (el.Parent is not { } parent) return new List<HtmlNode> { el };
        if (parent.FbElements is { } listed && parent.FbElementsOf == parent.Children.Count) return listed;
        var list = new List<HtmlNode>();
        foreach (var c in parent.Children)
        {
            // (text is no element, and neither is the box a ::before or ::after rule generated)
            if (c.Tag.Length == 0 || c.Tag.StartsWith("::", StringComparison.Ordinal)) continue;
            c.FbElementAt = list.Count;
            list.Add(c);
        }
        parent.FbElements = list;
        parent.FbElementsOf = parent.Children.Count;
        return list;
    }

    /// <summary>An element's place among its parent's element children.</summary>
    private static int FbElementIndex(HtmlNode el)
    {
        FbElementSiblings(el);
        return el.Parent is null ? 0 : el.FbElementAt;
    }

    private sealed partial class HtmlNode
    {
        public List<HtmlNode>? FbElements;                     // its element children, as last listed (FbElementSiblings)
        public int FbElementsOf = -1;                          // …when it had this many children
        public int FbElementAt = -1;                           // this node's place in its parent's list
    }

    private static int FbTypeIndex(List<HtmlNode> siblings, HtmlNode el)
    {
        var k = 0;
        foreach (var s in siblings) { if (ReferenceEquals(s, el)) return k;
        if (s.Tag == el.Tag) k++; }
        return k;
    }

    private static int FbTypeCount(List<HtmlNode> siblings, HtmlNode el)
    {
        var k = 0;
        foreach (var s in siblings) if (s.Tag == el.Tag) k++;
        return k;
    }

    /// <summary>`an+b`, `odd`, `even` or a number against a 1-based position.</summary>
    private static bool FbNthMatches(string arg, int pos)
    {
        arg = arg.Replace(" ", "").ToLowerInvariant();
        if (arg == "odd") return pos % 2 == 1;
        if (arg == "even") return pos % 2 == 0;
        var m = SafeRegex.Match(arg, @"^(?:(-?\d*)n)?([+-]?\d+)?$");
        if (!m.Success) return false;
        var hasN = arg.Contains('n');
        var a = !hasN ? 0 : m.Groups[1].Value switch { "" or "+" => 1, "-" => -1, var s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture) };
        var b = m.Groups[2].Value.Length > 0 ? int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        if (a == 0) return pos == b;
        var k = pos - b;
        return k % a == 0 && k / a >= 0;
    }

    private static bool FbSelectorMatches(List<FbSelPart> parts, int i, HtmlNode el)
    {
        if (!FbPartMatches(parts[i], el)) return false;
        if (i == 0) return true;
        switch (parts[i].Comb)
        {
            case '>':
                return el.Parent is { Tag.Length: > 0 } parent && FbSelectorMatches(parts, i - 1, parent);
            case '+':
            {
                var sib = FbElementSiblings(el);
                var ix = FbElementIndex(el);
                return ix > 0 && FbSelectorMatches(parts, i - 1, sib[ix - 1]);
            }
            case '~':
            {
                var sib = FbElementSiblings(el);
                var ix = FbElementIndex(el);
                for (var k = ix - 1; k >= 0; k--) if (FbSelectorMatches(parts, i - 1, sib[k])) return true;
                return false;
            }
            default:
                for (var p = el.Parent; p is { Tag.Length: > 0 }; p = p.Parent)
                    if (FbSelectorMatches(parts, i - 1, p)) return true;
                return false;
        }
    }

    /// <summary>The element's declarations: every matching rule merged from the least specific
    /// (source order breaking ties), the important ones over them, the inline style over all.</summary>
    private static Dictionary<string, string> FbSheetDecls(FbSheet sheet, HtmlNode el)
    {
        if (sheet.Generated.TryGetValue(el, out var gen)) return gen;
        if (sheet.Computed.TryGetValue(el, out var done)) return done;
        var merged = FbCascade(sheet, el, null);
        if (el.Attrs is not null && el.Attrs.TryGetValue("style", out var inline) && !string.IsNullOrEmpty(inline))
        {
            var (decls, important) = FbParseDecls(inline);
            foreach (var kv in decls) FbMergeDecl(merged, kv.Key, kv.Value);
            if (important is not null) foreach (var kv in important) FbMergeDecl(merged, kv.Key, kv.Value);
        }
        sheet.Computed[el] = merged;
        return merged;
    }

    private static Dictionary<string, string> FbCascade(FbSheet sheet, HtmlNode el, string? pseudoElement)
    {
        var hits = new List<FbSheetRule>();
        foreach (var key in FbRuleKeys(el))
        {
            if (!FbRulesByKey(sheet).TryGetValue(key, out var rules)) continue;
            foreach (var r in rules)
                if (!r.Unsupported && r.PseudoElement == pseudoElement && FbSelectorMatches(r.Parts, r.Parts.Count - 1, el)) hits.Add(r);
        }
        hits.Sort((a, b) => a.Spec != b.Spec ? a.Spec.CompareTo(b.Spec) : a.Order.CompareTo(b.Order));
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in hits) foreach (var kv in r.Decls) FbMergeDecl(merged, kv.Key, kv.Value);
#pragma warning disable S3267 // the if's null test narrows the item for the body - a Where predicate does not carry that null state into the loop
        foreach (var r in hits) if (r.Important is not null) foreach (var kv in r.Important) FbMergeDecl(merged, kv.Key, kv.Value);
#pragma warning restore S3267
        return merged;
    }

    /// <summary>The sheet's rules filed under what their subject compound asks of an element first -
    /// its id, else its first class, else its tag, else nothing - so an element is matched against
    /// the rules that can name it, not against the whole sheet.</summary>
    private static Dictionary<string, List<FbSheetRule>> FbRulesByKey(FbSheet sheet)
    {
        if (sheet.RulesByKey is { } built) return built;
        var index = new Dictionary<string, List<FbSheetRule>>(StringComparer.Ordinal);
        foreach (var r in sheet.Rules)
        {
            var subject = r.Parts[^1];
            string key;
            if (subject.Id is not null) key = "#" + subject.Id;
            else if (subject.Classes is { Count: > 0 }) key = "." + subject.Classes[0];
            else key = subject.Tag ?? "";
            if (!index.TryGetValue(key, out var list)) index[key] = list = new List<FbSheetRule>();
            list.Add(r);
        }
        sheet.RulesByKey = index;
        return index;
    }

    /// <summary>The keys an element's rules are filed under: any element, its tag, its id, each of its classes.</summary>
    /// <summary>The tag the sheet's selectors see: an inline drawing's placeholder picture is still the page's `svg`
    /// element (`svg { display: block }` stands it on no line of text, as in Chrome).</summary>
    private static string FbSelectorTag(HtmlNode el)
        => el.Tag.Equals("img", StringComparison.OrdinalIgnoreCase) && el.Attrs is not null
            && el.Attrs.TryGetValue("src", out var src) && src.StartsWith(FbInlineSvgScheme, StringComparison.Ordinal) ? "svg" : el.Tag;

    private static List<string> FbRuleKeys(HtmlNode el)
    {
        var keys = new List<string> { "", FbSelectorTag(el).ToLowerInvariant() };
        if (el.Attrs is null) return keys;
        if (el.Attrs.TryGetValue("id", out var id)) keys.Add("#" + id.Trim());
        if (el.Attrs.TryGetValue("class", out var cls))
            foreach (var c in cls.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                if (!keys.Contains("." + c)) keys.Add("." + c);
        return keys;
    }

    /// <summary>Set one declaration on the merged map: a shorthand that wins later resets the
    /// longhands an earlier rule set (`padding: 0 5%` after `padding-left: 60px` is 5% all round).</summary>
    private static void FbMergeDecl(Dictionary<string, string> merged, string name, string value)
    {
        switch (name)
        {
            case "margin":
            case "padding":
                foreach (var side in new[] { "-top", "-right", "-bottom", "-left" }) merged.Remove(name + side);
                break;
            case "border":
                foreach (var k in new List<string>(merged.Keys).Where(k => k.StartsWith("border-", StringComparison.Ordinal) && !k.StartsWith("border-radius", StringComparison.Ordinal) && !k.StartsWith("border-collapse", StringComparison.Ordinal) && !k.StartsWith("border-spacing", StringComparison.Ordinal))) merged.Remove(k);
                break;
            case "border-top": case "border-right": case "border-bottom": case "border-left":
                foreach (var part in new[] { "-width", "-style", "-color" }) merged.Remove(name + part);
                break;
            case "border-color":
                FbMergeSideColors(merged, value);
                break;
            case "background":
                foreach (var k in new List<string>(merged.Keys).Where(k => k.StartsWith("background-", StringComparison.Ordinal))) merged.Remove(k);
                break;
            case "font":
                foreach (var k in new[] { "font-size", "font-family", "font-weight", "font-style", "line-height" }) merged.Remove(k);
                break;
        }
        merged[name] = value;
    }

    /// <summary>`border-color` sets each side's colour longhand (one to four values, top right bottom left), so it
    /// outranks a side shorthand merged before it - an `!important` theme colour over the framework's
    /// `border-top: 1px solid #eee` - as a side shorthand merged after it outranks it.</summary>
    private static void FbMergeSideColors(Dictionary<string, string> merged, string value)
    {
        var parts = SafeRegex.Split(value.Trim(), @"\s+(?![^(]*\))").Where(part => part.Length > 0).ToArray();
        if (parts.Length is 0 or > 4) return;
        string t = parts[0], r = parts.Length > 1 ? parts[1] : t, b = parts.Length > 2 ? parts[2] : t, l = parts.Length > 3 ? parts[3] : r;
        merged["border-top-color"] = t;
        merged["border-right-color"] = r;
        merged["border-bottom-color"] = b;
        merged["border-left-color"] = l;
    }

    // ── generated content ────────────────────────────────────────────────────────────────────

    /// <summary>Give an element its ::before and ::after boxes once: a pseudo whose `content` is a
    /// string (attr() resolved) becomes a child node carrying that text, styled by the pseudo's rules.</summary>
    private static void FbInsertGenerated(FbState fb, HtmlNode el)
    {
        if (fb.sheet is not { } sheet || el.Tag.Length == 0 || el.Tag.StartsWith("::") || !sheet.GeneratedDone.Add(el)) return;
        foreach (var which in new[] { "before", "after" })
        {
            var decls = FbCascade(sheet, el, which);
            if (!decls.TryGetValue("content", out var content) || FbGeneratedText(content, el) is not { } text) continue;
            // (an empty string still makes the box - `content: ''` is the clearing pseudo-element's usual spelling)
            var node = new HtmlNode { Tag = "::" + which, Parent = el };
            if (text.Length > 0) node.Children.Add(new HtmlNode { Text = text, Parent = node });
            sheet.Generated[node] = decls;
            if (which == "before") el.Children.Insert(0, node); else el.Children.Add(node);
        }
    }

    /// <summary>A `content` value as text: quoted strings (CSS escapes decoded) and attr() parts
    /// concatenated - empty for an empty string, which still generates its box; null for none / normal /
    /// anything else.</summary>
    private static string? FbGeneratedText(string content, HtmlNode el)
    {
        var v = content.Trim();
        if (v.Length == 0 || v.Equals("none", StringComparison.OrdinalIgnoreCase) || v.Equals("normal", StringComparison.OrdinalIgnoreCase)) return null;
        var sb = new StringBuilder();
        var parts = 0;
        foreach (var groups in SafeRegex.Matches(v, @"""((?:[^""\\]|\\.)*)""|'((?:[^'\\]|\\.)*)'|attr\(\s*([\w-]+)\s*\)").Select(m => m.Groups))
        {
            parts++;
            if (groups[3].Success)
            {
                if (el.Attrs is not null && el.Attrs.TryGetValue(groups[3].Value, out var av)) sb.Append(av);
                continue;
            }
            var s = groups[1].Success ? groups[1].Value : groups[2].Value;
            sb.Append(SafeRegex.Replace(s, @"\\([0-9a-fA-F]{1,6})\s?|\\(.)", e =>
                e.Groups[1].Success ? char.ConvertFromUtf32(System.Convert.ToInt32(e.Groups[1].Value, 16)) : e.Groups[2].Value));
        }
        return parts > 0 ? sb.ToString() : null;
    }

    // ── the sheet's faces ────────────────────────────────────────────────────────────────────

    /// <summary>The advance of a text in one of the sheet's faces: the program's own advances and pair kerning.</summary>
    private static double FbMeasureOwn(FbFace face, string text, double pt)
    {
        var g = face.Glyphs;
        double w = 0;
        var prev = 0;
        foreach (var ch in text)
        {
            int cp = ch;
            if (cp == 0xA0 && !g.CMap.ContainsKey(cp)) cp = ' ';
            var gid = g.CMap.TryGetValue(cp, out var id) ? id : 0;
            w += gid == 0 ? 0.5 * pt : g.GetAdvanceWidth(gid) * pt / g.UnitsPerEm;
            if (gid != 0 && prev != 0) w += g.GetKernAdjustment(prev, gid) * pt / g.UnitsPerEm;
            prev = gid;
        }
        return w;
    }

    /// <summary>The metrics of one of the sheet's faces as em fractions: the baseline seats on the OS/2
    /// WIN ascent and descent (probed: the hhea pair does not fit), the normal line is the hhea line.</summary>
    private static (double asc, double desc, double line) FbOwnMetrics(FbFace face)
    {
        var m = face.Metrics;
        double upm = m.UnitsPerEm > 0 ? m.UnitsPerEm : 1000;
        var hheaAsc = m.Ascent > 0 ? m.Ascent / upm : FbSansHheaAsc;
        var hheaDesc = m.Descent != 0 ? Math.Abs(m.Descent) / upm : FbSansHheaDesc;
        var asc = m.UsWinAscent > 0 ? m.UsWinAscent / upm : hheaAsc;
        var desc = m.UsWinDescent > 0 ? m.UsWinDescent / upm : hheaDesc;
        return (asc, desc, hheaAsc + hheaDesc + Math.Max(0, m.LineGap) / upm);
    }

    /// <summary>The resource name one of the sheet's faces draws as on a page: the program is embedded
    /// (WinAnsi TrueType) on the first use in the document and registered on each page that shows it.</summary>
    private static string FbOwnFaceRes(FbState fb, FbFace face, int page)
    {
        if (face.FontRef is null)
        {
            var baseName = face.Metrics.PostScriptName is { Length: > 0 } ps && ps != "Unknown" ? ps.Replace(" ", "") : face.Family.Replace(" ", "");
            var fontDict = new Core.PdfDictionary();
            Text.FontEmbedder.EmbedIntoFontDict(fb.doc, face.Ttf, fontDict, baseName, fb.sheet!.FontFileCache);
            var objNum = fb.doc.AllocateObjectNumber();
            fb.doc.AddNewObject(objNum, fontDict, registerOverlay: true);
            face.FontRef = new Core.PdfIndirectRef(objNum, 0);
        }
        if (page < fb.pageObjs.Count && face.Pages.Add(page)) RegisterPageFont(fb.pageObjs[page], face.Res, face.FontRef);
        return face.Res;
    }
}
