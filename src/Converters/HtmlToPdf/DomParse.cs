using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>Parse the markup into a lightweight element tree. Void elements never
    /// nest; a mismatched close tag pops up to its nearest matching ancestor (or is
    /// dropped). Script/style/comment content must already be stripped.</summary>
    private static HtmlNode ParseDom(string html)
    {
        var root = new HtmlNode { Tag = "#root", SrcIndex = 0, SrcEnd = html.Length };
        var cur = root;
        foreach (var tok in Tokenize(html))
        {
            if (tok.Kind == TokenKind.Text)
            {
                if (tok.Value.Length > 0)
                    cur.Children.Add(new HtmlNode { Text = tok.Value, Parent = cur, SrcIndex = tok.SrcIndex, SrcEnd = tok.SrcEnd });
                continue;
            }
            if (tok.IsClose)
            {
                for (var n = cur; n is not null && n != root; n = n.Parent)
                {
                    if (n.Tag.Equals(tok.Tag, StringComparison.OrdinalIgnoreCase))
                    {
                        n.SrcEnd = tok.SrcEnd;
                        // Everything between stays where it landed; unclosed inner
                        // elements keep their children but end here too.
                        for (var m = cur; m != n; m = m.Parent!) m.SrcEnd = tok.SrcIndex;
                        cur = n.Parent ?? root;
                        break;
                    }
                }
                continue;
            }
            var el = new HtmlNode
            {
                Tag = tok.Tag!.ToLowerInvariant(),
                Attrs = tok.Attributes,
                Parent = cur,
                SrcIndex = tok.SrcIndex,
                SrcEnd = tok.SrcEnd,
            };
            cur.Children.Add(el);
            if (!tok.IsSelfClosing && !VoidTags.Contains(el.Tag))
                cur = el;
        }
        return root;
    }

    private static List<Token> Tokenize(string html)
    {
        var tokens = new List<Token>();
        int idx = 0;
        foreach (Match m in SafeRegex.Matches(TagRx, html))
        {
            if (m.Index > idx)
            {
                var text = html.Substring(idx, m.Index - idx);
                if (text.Length > 0)
                    tokens.Add(new Token { Kind = TokenKind.Text, Value = text, SrcIndex = idx, SrcEnd = m.Index });
            }
            var attrs = ParseAttributes(m.Groups[3].Value);
            tokens.Add(new Token
            {
                Kind = TokenKind.Tag,
                Tag = m.Groups[2].Value,
                // (an END tag named br is a line break like a start tag - the HTML parser's rule; measured
                // on the enterprise summary: `<br></br>` between its tables opens two lines)
                IsClose = m.Groups[1].Value == "/" && !m.Groups[2].Value.Equals("br", StringComparison.OrdinalIgnoreCase),
                IsSelfClosing = m.Groups[4].Value == "/",
                Attributes = attrs,
                SrcIndex = m.Index,
                SrcEnd = m.Index + m.Length,
            });
            idx = m.Index + m.Length;
        }
        if (idx < html.Length)
        {
            var text = html.Substring(idx);
            // A tag the input ends inside (`</html` without its closing bracket) is dropped, as the
            // HTML tokenizer drops a tag the end of the file cuts off; the text before it stays.
            var cut = UnterminatedTagStart(text);
            if (cut >= 0) text = text.Substring(0, cut);
            if (text.Length > 0)
                tokens.Add(new Token { Kind = TokenKind.Text, Value = text, SrcIndex = idx, SrcEnd = idx + text.Length });
        }
        return tokens;
    }

    /// <summary>Where a tag that never closes starts in the text ending the input: its `&lt;` is
    /// followed by a tag name or a slash and no `&gt;` comes after it. -1 when the text ends no tag.</summary>
    private static int UnterminatedTagStart(string text)
    {
        var lt = text.LastIndexOf('<');
        if (lt < 0 || lt + 1 >= text.Length || text.IndexOf('>', lt) >= 0) return -1;
        var next = text[lt + 1];
        return next == '/' || char.IsLetter(next) ? lt : -1;
    }

    private static Dictionary<string, string>? ParseAttributes(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        // JSON-escaped HTML dialect (CMS/SharePoint exports wrap the markup in a quoted
        // string): attribute quotes arrive as \" — the value then reads as an UNQUOTED
        // token up to the next whitespace, KEEPING the \" wrappers (so a href URI keeps
        // them and a style value with spaces truncates at the first one) — this dialect
        // parses exactly so.
        if (s.IndexOf("\\\"", StringComparison.Ordinal) >= 0)
        {
            var dictEsc = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mGroups in SafeRegex.Matches(EscapedAttrRx, s).Where(m => !dictEsc.ContainsKey(m.Groups[1].Value)).Select(m => m.Groups))
                dictEsc[mGroups[1].Value] = mGroups[2].Success ? mGroups[2].Value : "";
            return dictEsc.Count > 0 ? dictEsc : null;
        }
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var groups in SafeRegex.Matches(AttrRx, s).Select(m => m.Groups))
        {
            var name = groups[1].Value;
            string val = "";
            if (groups[2].Success) val = groups[2].Value;
            else if (groups[3].Success) val = groups[3].Value;
            else if (groups[4].Success) val = groups[4].Value;
            // A repeated attribute keeps its FIRST value (the HTML parsing rule) —
            // generated markup carries duplicates like a display:none style followed
            // by a second layout style, and the hiding one must win.
            if (!dict.ContainsKey(name)) dict[name] = val;
            // …except that a repeated STYLE is not thrown away: generated markup splits
            // one declaration block over two attributes (`style='display:block' …
            // style="padding-right:20px"`) and BOTH are honoured. Merge them
            // first-wins PER PROPERTY, so the display:none case above still holds and
            // the second block only contributes what the first never declared.
            else if (val.Length > 0 && name.Equals("style", StringComparison.OrdinalIgnoreCase))
                dict[name] = MergeStyleFirstWins(dict[name], val);
        }
        return dict.Count > 0 ? dict : null;
    }

    /// <summary>WordWrapPastFloat on a face's REAL advances: the lines level with a float
    /// break at <paramref name="narrowWidth"/> and the rest at <paramref name="fullWidth"/>.
    /// The 0.52-em estimate over-measures Arial and broke the certificate's paragraphs four
    /// lines early.</summary>
    private static string[] MeasuredWordWrapPastFloat(string text, double narrowWidth,
        double fullWidth, int narrowLines, string face, double sizePt)
    {
        if (string.IsNullOrEmpty(text)) return [""];
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [""];
        var spaceW = MeasureFaceText(face, " ", sizePt);
        var result = new List<string>();
        var line = new StringBuilder();
        double lineW = 0;
        // (a word holding CJK text breaks between its characters too, its pieces joining unspaced)
        foreach (var (word, spaced) in WrapUnits(words, dashBreaks: false))
        {
            var limit = result.Count < narrowLines ? narrowWidth : fullWidth;
            var w = MeasureFaceText(face, word, sizePt);
            var gap = line.Length > 0 && spaced ? spaceW : 0;
            if (line.Length > 0 && lineW + gap + w > limit)
            {
                result.Add(line.ToString());
                line.Clear(); lineW = 0; gap = 0;
            }
            if (gap > 0) { line.Append(' '); lineW += gap; }
            line.Append(word); lineW += w;
        }
        if (line.Length > 0) result.Add(line.ToString());
        return result.Count == 0 ? [""] : result.ToArray();
    }

    private static string EscapePdfString(string s)
    {
        // The content stream is written with Encoding.ASCII, so a raw non-ASCII char
        // (bullet U+2022, curly quotes, en/em dash, accented Latin) would be flattened
        // to '?'. Encode to Windows-1252 (the fonts declare /WinAnsiEncoding) and emit
        // any byte outside printable ASCII as an octal escape so it survives the ASCII
        // write and renders as the right glyph.
        var sb = new StringBuilder(s.Length + 8);
        foreach (var ch in s)
        {
            if (Aspose.Pdf.Text.Cp1252.TryGetByte(ch) is not { } b)
            {
                // A format character outside WinAnsi (a zero-width space, a byte order mark left in
                // the text) has no glyph anywhere: it draws nothing, not the '?' of an unknown letter.
                if (char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format) continue;
                b = (byte)'?';
            }
            switch (b)
            {
                case (byte)'\\': sb.Append("\\\\"); break;
                case (byte)'(': sb.Append("\\("); break;
                case (byte)')': sb.Append("\\)"); break;
                default:
                    if (b >= 0x20 && b <= 0x7E) sb.Append((char)b);
                    else sb.Append('\\').Append(System.Convert.ToString(b, 8).PadLeft(3, '0'));
                    break;
            }
        }
        return sb.ToString();
    }

    private static void EnsureFonts(Page page, Core.PdfDictionary? sharedFontDict = null)
    {
        // When the caller supplies a per-conversion font dict, every page of the
        // conversion shares that ONE /Font resource dictionary. Type0FontEmbedder's
        // cache is keyed on the font dict, so a fallback face's program (Arial,
        // SimSun, … — megabytes each) is embedded once per DOCUMENT instead of once
        // per page; the writer serializes the shared objects a single time.
        if (sharedFontDict is not null)
        {
            var resources = page.Dict.Get("Resources") as Core.PdfDictionary;
            if (resources is null)
            {
                resources = new Core.PdfDictionary();
                page.Dict.Set("Resources", resources);
            }
            if (resources.Get("Font") is null)
                resources.Set("Font", sharedFontDict);
        }
        EnsureFont(page, "Helvetica", "F1");
        EnsureFont(page, "Helvetica-Bold", "F2");
        EnsureFont(page, "Helvetica-Oblique", "F3");
        EnsureFont(page, "Courier", "F4");
        // Standard-14 serif faces for the UA-default flow (Times-Roman/-Bold/-Italic):
        // serif output that embeds nothing, so a font-family-free document renders in
        // the browser default face without bloating the file or embedding a program.
        EnsureFont(page, "Times-Roman", "F5");
        EnsureFont(page, "Times-Bold", "F6");
        EnsureFont(page, "Times-Italic", "F7");
    }

    /// <summary>The Standard-14 entries EnsureFonts registered on every page that no page's content names are
    /// dropped (a page lists only the faces it draws with). The pages share one font
    /// dictionary, so a name counts as used when any page names it.</summary>
    private static Document PruneUnusedStandardFonts(Document doc)
    {
        var used = new HashSet<string>();
        var fontDicts = new List<(Core.PdfDictionary Fonts, Page Page)>();
        foreach (var page in doc.Pages)
        {
            foreach (Match m in SafeRegex.Matches(Compat.Latin1.GetString(page.GetDecodedContentBytes()), @"/(F[1-7])(?![\w.])"))
                used.Add(m.Groups[1].Value);
            if (page.Dict.Get("Resources") is Core.PdfDictionary res && res.Get("Font") is Core.PdfDictionary fonts
                && !fontDicts.Exists(d => ReferenceEquals(d.Fonts, fonts)))
                fontDicts.Add((fonts, page));
        }
        foreach (var (fonts, page) in fontDicts)
            foreach (var name in new[] { "F1", "F2", "F3", "F4", "F5", "F6", "F7" })
                if (!used.Contains(name) && fonts.Get(name) is { } entry
                    && (entry as Core.PdfDictionary ?? page.Reader.ResolveDict(entry)) is { } fontDict
                    && fontDict.GetName("Subtype") == "Type1" && fontDict.Get("FontDescriptor") is null)
                    fonts.Remove(name);
        return doc;
    }

    private static void EnsureFont(Page page, string baseFontName, string resName)
    {
        var resources = page.Dict.Get("Resources") as Core.PdfDictionary;
        if (resources is null)
        {
            resources = new Core.PdfDictionary();
            page.Dict.Set("Resources", resources);
        }
        var fontDict = resources.Get("Font") as Core.PdfDictionary;
        if (fontDict is null)
        {
            fontDict = new Core.PdfDictionary();
            resources.Set("Font", fontDict);
        }
        if (fontDict.ContainsKey(resName)) return;
        // An embedded face is one font object for the whole document: every page that
        // registers it refers to the same dictionary, so its program is written once.
        var shared = Text.Standard14Fonts.IsStandard14(baseFontName) ? null : page.Reader?.OwnerDocument?.SharedNamedFaces;
        if (shared is not null && shared.TryGetValue(baseFontName, out var known))
        {
            fontDict.Set(resName, known);
            return;
        }
        var font = new Core.PdfDictionary();
        font.Set("Type", new Core.PdfName("Font"));
        font.Set("Subtype", new Core.PdfName("Type1"));
        font.Set("BaseFont", new Core.PdfName(baseFontName));
        font.Set("Encoding", new Core.PdfName("WinAnsiEncoding"));
        fontDict.Set(resName, font);
        EmbedNamedFace(page, font, baseFontName);
        if (shared is not null) shared[baseFontName] = font;
    }

    /// <summary>True when the /Font entry <paramref name="taken"/> already holds the face
    /// <paramref name="baseFontName"/>: the dictionary the document shares for it - an embedded
    /// face's BaseFont carries a subset tag and its style-qualified name - or one under the bare name.</summary>
    private static bool HoldsFace(Page page, Core.PdfObject taken, string baseFontName)
        => taken is Core.PdfDictionary font
           && (font.GetName("BaseFont") == baseFontName
               || (page.Reader?.OwnerDocument?.SharedNamedFaces.TryGetValue(baseFontName, out var shared) == true
                   && ReferenceEquals(shared, font)));

    /// <summary>A named face outside the Standard 14 (a `font face="Verdana"` cell, an "ArialBold" run)
    /// carries its installed program and widths: a bare named Type1 has no widths, and the
    /// rasteriser spaces its glyphs at the default advance.</summary>
    private static void EmbedNamedFace(Page page, Core.PdfDictionary font, string baseFontName)
    {
        if (Text.Standard14Fonts.IsStandard14(baseFontName)) return;
        if (page.Reader?.OwnerDocument is not { } doc) return;
        var spaced = SafeRegex.Replace(baseFontName, "(?<=[a-z])(Bold|Italic)", " $1");
        var ttf = Text.FontRepository.GetTtfData(baseFontName) ?? Text.FontRepository.GetTtfData(spaced);
        if (ttf is null) return;
        // The face is presented under its style-qualified PostScript name when it has one
        // ("HelveticaNeueLTStd-Roman" for the family "HelveticaNeueLTStd"), as the family
        // writer presents it; an unqualified face keeps the requested name.
        var presented = baseFontName;
        try
        {
            var ttp = new Text.TrueTypeParser(ttf);
            ttp.Parse();
            if (!string.IsNullOrEmpty(ttp.PostScriptName) && ttp.PostScriptName != "Unknown"
                && ttp.PostScriptName.Contains('-'))
                presented = ttp.PostScriptName.Replace(" ", "");
        }
        catch { /* keep the requested name */ }
        // The program is cut to the glyphs the WinAnsi dictionary can show (the face is shared by
        // every page, so the cut is made once): a whole system face runs to hundreds of KB. The cut
        // looks the codes' characters up in the face's cmap, so a symbol face, whose cmap holds byte
        // codes, travels whole.
        var subset = Text.TrueTypeParser.HasUnicodeCmap(ttf);
        try { Text.FontEmbedder.EmbedIntoFontDict(doc, ttf, font, presented, subset: subset); }
        catch { /* the bare name stands */ }
    }
    private enum TokenKind { Text, Tag }

    // Quote-aware tag scan: an attribute VALUE may carry raw markup with '>'
    // inside its quotes (Angular popover payloads embed whole <div> trees) —
    // the tag ends at the first '>' OUTSIDE any quoted value. A REAL closing
    // quote is followed by whitespace, '/' or '>' — a quote whose "close"
    // lands mid-word (the typo'd `class="clearfix>` reaching into a later
    // tag's attribute) falls back to a plain character, so that tag still
    // ends at its '>' exactly as the legacy scan did, while legitimate
    // multi-line style values keep their spans.
    /// <summary>A downlevel-revealed conditional comment marker (`&lt;![if …]>` / `&lt;![endif]>`).</summary>
    private const string ConditionalCommentMarker = @"<!\[(?:if\b[^\]]*|endif)\]>";

    private static readonly Regex TagRx = new(
        @"<(/?)([A-Za-z][A-Za-z0-9]*)\s*((?:[^>""']|""[^""]*""(?=[\s/>])|'[^']*'(?=[\s/>])|[""'])*?)(/?)>",
        RegexOptions.Compiled, RegexLimits.Timeout);

    private static readonly Regex EscapedAttrRx = new(
        @"([A-Za-z_:][-A-Za-z0-9_:.]*)\s*(?:=\s*(\S+))?",
        RegexOptions.Compiled, RegexLimits.Timeout);

    private static readonly Regex AttrRx = new(
        "([A-Za-z_:][-A-Za-z0-9_:.]*)\\s*(?:=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s\">]+)))?",
        RegexOptions.Compiled, RegexLimits.Timeout);

}
