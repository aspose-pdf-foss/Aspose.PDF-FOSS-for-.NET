namespace Aspose.Pdf.Converters;

// The sheet rules an inline element takes beyond a span's: the size and baseline shift of a sup or sub, the
// face of a code element, and the block box and ink of a span the rules above it make a block.
internal static partial class HtmlToPdfConverter
{
    /// <summary>`vertical-align: super` and `sub`, the UA sheet's for sup and sub, as browsers shift the
    /// baseline: up by a third of the parent's font size and a pixel, down by a fifth of it and a pixel.</summary>
    private static double SubSupRisePt(bool super, double parentPt)
        => super ? parentPt / SuperRiseDivisor + PxToPt : -(parentPt / SubDropDivisor + PxToPt);

    private const double SuperRiseDivisor = 3;
    private const double SubDropDivisor = 5;

    /// <summary>The rules reaching the opening span through its ancestors, when the last `display` they give it is
    /// block; null otherwise.</summary>
    private static List<Dictionary<string, string>>? ContextRulesDisplayBlock(ParseBlocksState pb, Token tok)
    {
        // (most sheets have no such rule: the walk over the open elements is skipped for every span of the page)
        pb.sheetHasContextDisplayBlock ??= SheetHasContextDisplayBlock(pb);
        if (pb.sheetHasContextDisplayBlock == false) return null;
        var clsNames = tok.Attributes is { } clsAttrs && clsAttrs.TryGetValue("class", out var cls) ? cls : null;
        string? display = null;
        // (the styled flow reads the span's whole cascade - its type and class rules and its id's too, so
        //  `#name { display: block; margin-bottom: 10px }` and `.indent { margin-left: 8px }` reach its box)
        var styled = IsStyledFlow(pb);
        var rules = InlineTypographyRules(pb, tok, clsNames, contextOnly: !styled);
        if (styled && tok.Attributes is { } idAttrs && idAttrs.TryGetValue("id", out var id) && id is { Length: > 0 }
            && pb.css!.TryGetValue("#" + id.Trim(), out var idRule))
            rules.Add(idRule);
        foreach (var rule in rules)
            if (rule.TryGetValue("display", out var dv)) display = StripImportant(dv);
        return string.Equals(display, "block", StringComparison.OrdinalIgnoreCase) ? rules : null;
    }

    /// <summary>The styled flow: the browser's own sheet under the page's, its blocks laid out by their boxes.</summary>
    private static bool IsStyledFlow(ParseBlocksState pb) => pb.browserUa && pb.cv is { uaNoFontDoc: true };

    /// <summary>Whether a descendant or child rule of the sheet - flat (`blockquote span`) or a longer chain - says
    /// `display: block`; on the styled flow, whether any rule does.</summary>
    private static bool SheetHasContextDisplayBlock(ParseBlocksState pb)
    {
        static bool SaysBlock(Dictionary<string, string> decls)
            => decls.TryGetValue("display", out var dv) && StripImportant(dv).Equals("block", StringComparison.OrdinalIgnoreCase);
        var styled = IsStyledFlow(pb);
        if (pb.css is not null)
            foreach (var (selector, decls) in pb.css)
                if ((styled || selector.IndexOfAny(SelectorCombinators) >= 0) && SaysBlock(decls)) return true;
        return pb.chainRules?.Any(r => SaysBlock(r.Decls)) == true;
    }

    private static readonly char[] SelectorCombinators = { ' ', '>' };

    /// <summary>A block-span's own line takes its rules' ink and an upright `font-style: normal` over the host's
    /// italic (a quotation's attribution, grey and upright under the italic quote); the close gives them back.</summary>
    private static void StyleContextBlockSpan(ParseBlocksState pb, List<Dictionary<string, string>> rules, bool textBefore)
    {
        var host = pb.styleStack.Peek();
        pb.blockSpanStyleSaves.Push((pb.spanDepth, host.FontRes, host.EmItalic, host.ForeColor, host.FontSize, host.MarginTop, host.MarginBottom, textBefore));
        if (IsStyledFlow(pb)) { StyleStyledBlockSpan(pb, host, rules, textBefore); return; }
        // (a block box stands on its own margins and size: the element's text before it keeps no bottom margin, and the
        //  span's block takes its rule's margins - none where it states none - and its size, its lines paced by it;
        //  the attribution under a quotation stands its 3px under the quote, where it stood the quotation's margin)
        if (textBefore)
        {
            pb.blocks[^1].MarginBottom = 0;
            host.MarginTop = 0;
            host.MarginBottom = 0;
        }
        foreach (var rule in rules)
        {
            if (textBefore && rule.TryGetValue("margin-top", out var mtv) && TryParseLength(StripImportant(mtv)) is >= 0 and var mt)
                host.MarginTop = mt;
            if (textBefore && rule.TryGetValue("margin-bottom", out var mbv) && TryParseLength(StripImportant(mbv)) is >= 0 and var mb)
                host.MarginBottom = mb;
            if (rule.TryGetValue("font-size", out var szv) && TryParseCssFontSize(StripImportant(szv)) is > 0 and var size)
                host.FontSize = size;
            if (rule.TryGetValue("color", out var cv) && ParseCssColor(StripImportant(cv)) is { } ink)
                host.ForeColor = ink;
            if (rule.TryGetValue("font-style", out var fsv) && StripImportant(fsv).Equals("normal", StringComparison.OrdinalIgnoreCase))
            {
                host.EmItalic = false;
                if (host.FontRes == "F3") host.FontRes = "F1";
            }
        }
    }

    /// <summary>A block span on the styled flow is a box of its own, as its rules state it: its size, ink and
    /// upright style, the line box its `line-height` names, its own vertical margins - its top one collapsing with
    /// its element's where it is the element's first box, its bottom one under its last line, where the element's
    /// own stood under every span - and its left margin as an indent (Chrome: a form's `.data span { display: block;
    /// line-height: 13px; margin-bottom: 10px }` values pace 23 px, a `.dataindent { margin-left: 8px }` one 8 px in).</summary>
    private static void StyleStyledBlockSpan(ParseBlocksState pb, BlockStyle host, List<Dictionary<string, string>> rules, bool textBefore)
    {
        pb.styledBlockSpanSaves.Push((host.LineBoxPt, host.SheetLineFactor, host.LeftIndent, pb.blocks.Count));
        // (the element's text before the span keeps no bottom margin of the element's; a span's box before it keeps its own)
        if (textBefore && pb.blocks.Count != pb.styledSpanBlockEnd) pb.blocks[^1].MarginBottom = 0;
        foreach (var rule in rules)
        {
            if (rule.TryGetValue("font-size", out var szv) && TryParseCssFontSize(StripImportant(szv)) is > 0 and var size)
                host.FontSize = size;
            if (rule.TryGetValue("color", out var cv) && ParseCssColor(StripImportant(cv)) is { } ink)
                host.ForeColor = ink;
            if (rule.TryGetValue("font-style", out var fsv) && StripImportant(fsv).Equals("normal", StringComparison.OrdinalIgnoreCase))
            {
                host.EmItalic = false;
                if (host.FontRes == "F3") host.FontRes = "F1";
            }
        }
        double top = 0, bottom = 0, left = 0;
        foreach (var rule in rules)
        {
            if (rule.TryGetValue("line-height", out var lhv)) ApplySheetLineHeight(host, StripImportant(lhv));
            if (!rule.Keys.Any(k => k.StartsWith("margin", StringComparison.Ordinal))) continue;
            var decls = string.Concat(rule.Where(kv => kv.Key.StartsWith("margin", StringComparison.Ordinal))
                .Select(kv => kv.Key + ":" + StripImportant(kv.Value) + ";"));
            var box = ParseInlineMarginBox(decls, host.FontSize);
            if (rule.ContainsKey("margin") || rule.ContainsKey("margin-top")) top = Math.Max(0, box.top);
            if (rule.ContainsKey("margin") || rule.ContainsKey("margin-bottom")) bottom = Math.Max(0, box.bottom);
            if (rule.ContainsKey("margin") || rule.ContainsKey("margin-left")) left = Math.Max(0, box.left);
        }
        host.MarginTop = textBefore ? top : Math.Max(host.MarginTop, top);
        host.MarginBottom = bottom;
        host.LeftIndent += left;
    }

    /// <summary>The block span closes: its element's style comes back - the top margin its first block spent stays spent.</summary>
    private static void RestoreContextBlockSpanStyle(ParseBlocksState pb)
    {
        if (pb.blockSpanStyleSaves.Count == 0 || pb.blockSpanStyleSaves.Peek().Depth != pb.spanDepth) return;
        var (_, res, ital, fore, size, marginTop, marginBottom, textBefore) = pb.blockSpanStyleSaves.Pop();
        var host = pb.styleStack.Peek();
        if (IsStyledFlow(pb) && pb.styledBlockSpanSaves.Count > 0)
        {
            var (lineBox, lineFactor, indent, blocksAtOpen) = pb.styledBlockSpanSaves.Pop();
            (host.LineBoxPt, host.SheetLineFactor, host.LeftIndent) = (lineBox, lineFactor, indent);
            host.FontRes = res; host.EmItalic = ital; host.ForeColor = fore; host.FontSize = size;
            var boxed = pb.blocks.Count > blocksAtOpen;
            if (boxed) pb.styledSpanBlockEnd = pb.blocks.Count;
            host.MarginTop = boxed || textBefore ? 0 : marginTop;
            host.MarginBottom = marginBottom;
            return;
        }
        host.FontRes = res; host.EmItalic = ital; host.ForeColor = fore; host.FontSize = size;
        host.MarginTop = textBefore ? 0 : marginTop;
        host.MarginBottom = marginBottom;
    }

    /// <summary>The font size the sheet's rules give the inline element now opening, in points; 0 when they give none.</summary>
    private static double SheetInlineFontSizePt(ParseBlocksState pb, Token tok)
    {
        if (pb.css is null) return 0;
        var clsNames = tok.Attributes is { } clsAttrs && clsAttrs.TryGetValue("class", out var cls) ? cls : null;
        double sizePt = 0;
        foreach (var rule in InlineTypographyRules(pb, tok, clsNames, contextOnly: !pb.browserUa))
            if (rule.TryGetValue("font-size", out var fsv) && TryParseCssFontSize(StripImportant(fsv)) is { } fsPt && fsPt > 0)
                sizePt = fsPt;
        return sizePt;
    }
}
