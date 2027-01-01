using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The rule with the declarations of the styled flow's longer selector chains the element ends laid over
    /// it; the rule itself where no chain reaches the element.</summary>
    private static Dictionary<string, string>? WithLongerChains(ParseBlocksState pb, Token tok, string lower, Dictionary<string, string>? rule)
    {
        if (pb.cv is not { uaNoFontDoc: true } || pb.chainRules is null || MatchChainDecls(pb.chainRules, OpenElementChain(pb, tok, lower)) is not { } longer) return rule;
        var withChains = rule is null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(rule, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in longer) withChains[kv.Key] = kv.Value;
        return withChains;
    }

    /// <summary>The sheet rule that addresses the block. The UA flow keeps its one-rule reading
    /// (its tag qualified by a class, the class alone, or the bare tag - the first that exists).
    /// The calibrated flow's typography reads the CASCADE instead: the bare tag rule, overlaid by
    /// every class rule the element carries, in class order - a reset sheet's `h2 { font-size:
    /// 100% }` then still yields to the title class's own size, as it does in the browser.</summary>
    private static Dictionary<string, string>? SheetRuleFor(ParseBlocksState pb, Token tok, string tag)
    {
        // (a sectioning element the styled flow spells as a div is read by its own tag: `section { }` styles it, `div { }` does not)
        var lower = (tok.Attributes is { } tagAttrs && tagAttrs.TryGetValue(UaSectionTagAttr, out var ownTag) && !string.IsNullOrEmpty(ownTag)
            ? ownTag : tag).ToLowerInvariant();
        var classes = tok.Attributes is { } attrs && attrs.TryGetValue("class", out var cls) && cls is not null
            ? cls.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
        if (!pb.browserUa)
        {
            Dictionary<string, string>? merged = null;
            void Overlay(Dictionary<string, string> rule)
            {
                merged ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in rule) merged[kv.Key] = kv.Value;
            }
            if (pb.css!.TryGetValue(lower, out var tagRule)) Overlay(tagRule);
            foreach (var c in classes)
            {
                if (pb.css.TryGetValue("." + c, out var classRule)) Overlay(classRule);
                if (pb.css.TryGetValue(lower + "." + c, out var tagClassRule)) Overlay(tagClassRule);
            }
            // …then the two-part descendant rules the open ancestors satisfy, outer to
            // inner (the flat map keys them as "ancestor descendant"): `.inlineDisplay h2
            // { font-size: 1.3125rem }` sizes the title a reset sheet's bare `h2 { font-size:
            // 100% }` had just levelled…
            foreach (var anc in OpenAncestors(pb))
                foreach (var hook in AncestorHookKeys(anc, pb.css))
                {
                    if (pb.css.TryGetValue(hook + " " + lower, out var descTagRule)) Overlay(descTagRule);
                    foreach (var c in classes)
                        if (pb.css.TryGetValue(hook + " ." + c, out var descClassRule)) Overlay(descClassRule);
                }
            // …and the longer chains, most specific last.
            if (pb.chainRules is not null && MatchChainDecls(pb.chainRules, OpenElementChain(pb, tok, lower)) is { } chained)
                Overlay(chained);
            if (OwnIdRule(pb, tok, lower) is { } mergedIdRule) Overlay(mergedIdRule);
            return merged;
        }
        Dictionary<string, string>? bmRule = null;
        // (the styled flow reads the cascade: the tag's rule, then every class rule the element matches - a form label's
        //  `label { font-weight: 700; margin-bottom: 5px }` under its `.col-sm-3 { padding-left: 15px }` and its
        //  `.control-label { margin-bottom: 5px }` - where the first class rule alone stood for the element)
        if (pb.cv is { uaNoFontDoc: true } && classes.Length > 0)
        {
            Dictionary<string, string>? cascade = null;
            void Over(Dictionary<string, string> rule)
            {
                cascade ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in rule) cascade[kv.Key] = kv.Value;
            }
            if (pb.css!.TryGetValue(lower, out var tagFirst)) Over(tagFirst);
            foreach (var pc in classes)
            {
                if (pb.css.TryGetValue("." + pc, out var classRule)) Over(classRule);
                if (pb.css.TryGetValue(lower + "." + pc, out var tagClassRule)) Over(tagClassRule);
            }
            bmRule = cascade;
        }
        else
        foreach (var pc in classes)
            if (pb.css!.TryGetValue(lower + "." + pc, out bmRule) || pb.css.TryGetValue("." + pc, out bmRule))
                break;
        if (bmRule is null && pb.css!.TryGetValue(lower, out var bmBare))
            bmRule = bmBare;
        // (…and where BOTH a tag rule and a class rule address the block, the class rule's declarations
        //  stand over the tag rule's, the tag rule's remaining ones still apply - the cascade; the
        //  field-list page's `div { margin-bottom }` under its `div.new-group { margin-top }`)
        else if (bmRule is not null && pb.cv?.profile.fieldListDoc == true && pb.css!.TryGetValue(lower, out var bmTagUnder))
        {
            var cascaded = new Dictionary<string, string>(bmTagUnder, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in bmRule) cascaded[kv.Key] = kv.Value;
            bmRule = cascaded;
        }
        // (…the comment-wrapped sheet's first rule included)
        bmRule ??= CommentWrappedRule(pb.css, lower);
        // ...and on the styled flow the two-part descendant rules the open ancestors satisfy stand over it, outer
        // to inner (`.chart div { margin: 8px; padding: 3px }` dresses every div under the chart)
        if (pb.cv is { uaNoFontDoc: true } && UaDescendantRule(pb, lower, classes) is { } scoped)
        {
            var under = bmRule is null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(bmRule, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in scoped) under[kv.Key] = kv.Value;
            bmRule = under;
        }
        // ...then the longer chains it ends, the more specific (`.form .field .description { margin-bottom: 3px }` over
        // `.page .description { margin-top: 6px }`: the block keeps both sides)
        bmRule = WithLongerChains(pb, tok, lower, bmRule);
        // …and the element's own id rule outranks them (its margins and typography; its box size is
        // the host law's - see Block.HostWidthPt)
        if (OwnIdRule(pb, tok, lower) is { } idRule)
        {
            var withId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (bmRule is not null) foreach (var kv in bmRule) withId[kv.Key] = kv.Value;
            foreach (var kv in idRule) withId[kv.Key] = kv.Value;
            bmRule = withId;
        }
        return bmRule;
    }

    /// <summary>The declarations of the flat map's two-part descendant rules the block satisfies under its open
    /// ancestors - each ancestor's tag, classes and id against the block's tag, its classes and their tag
    /// compounds - outer ancestors first; null where none addresses it.</summary>
    private static Dictionary<string, string>? UaDescendantRule(ParseBlocksState pb, string lowerTag, string[] classes)
    {
        Dictionary<string, string>? merged = null;
        void Overlay(string key)
        {
            if (!pb.css!.TryGetValue(key, out var rule)) return;
            merged ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in rule) merged[kv.Key] = kv.Value;
        }
        foreach (var anc in OpenAncestors(pb))
            foreach (var hook in AncestorHookKeys(anc, pb.css))
            {
                Overlay(hook + " " + lowerTag);
                foreach (var c in classes) { Overlay(hook + " ." + c); Overlay(hook + " " + lowerTag + "." + c); }
            }
        return merged;
    }

    /// <summary>The sheet rule addressed to the element's own id (`#divTitle`, `div#divTitle`), without its
    /// width and height (a sized wrapper is the grid host law's, not the block flow's); null where none.</summary>
    private static Dictionary<string, string>? OwnIdRule(ParseBlocksState pb, Token tok, string lowerTag)
    {
        if (pb.css is null || tok.Attributes is not { } attrs || !attrs.TryGetValue("id", out var idv)
            || idv is null || idv.Trim().Length == 0) return null;
        var id = idv.Trim();
        if (!pb.css.TryGetValue("#" + id, out var rule) && !pb.css.TryGetValue(lowerTag + "#" + id, out rule)) return null;
        Dictionary<string, string>? kept = null;
        foreach (var kv in rule)
        {
            if (kv.Key.Equals("width", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("height", StringComparison.OrdinalIgnoreCase)) continue;
            (kept ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))[kv.Key] = kv.Value;
        }
        return kept;
    }

    /// <summary>The first face of a CSS font-family stack the flow can both measure and embed, or null.</summary>
    private static string? ResolvableFamily(string? stack)
    {
        if (string.IsNullOrEmpty(stack)) return null;
        foreach (var fam in stack.Split(','))
        {
            var f = fam.Trim().Trim('"', '\'');
            if (IsDrawableFace(f)) return f;
        }
        return null;
    }

    /// <summary>A face the flow can measure (installed metrics) and embed (a face program).</summary>
    private static bool IsDrawableFace(string? face) =>
        face is { Length: > 0 } && WinMetricsFor(face) is not null && PosFace(face).ttf is not null;

    /// <summary>The sheet ships its own data: URI faces: it names them through its descendant rules
    /// (`.report p.TableHead { font-family: … }`), so those rules reach the blocks outside the metric flow
    /// too. Every other sheet keeps the flow's calibrated element and class rules.</summary>
    private static bool ShipsOwnFaces(ParseBlocksState pb) => pb.cv?.profile.dataFaces is not null;

    /// <summary>The elements open above the parse position as CSS elements, their ids included: the
    /// ancestors the descendant and chain rules are matched against.</summary>
    private static List<CssElem> OpenAncestors(ParseBlocksState pb) => OpenChain(pb, withIds: true);


    /// <summary>The elements open above the parse position, outermost first: the document's html and
    /// body elements, then the open blocks with the sectioning elements (main, section, nav, ...) that
    /// opened among them in their places - every element a descendant or child selector may step
    /// through (`.page-class .details li`, `body .note`, `main p`, `nav .menu`).</summary>
    private static List<CssElem> OpenChain(ParseBlocksState pb, bool withIds)
    {
        var roots = RootElements(pb);
        var chain = new List<CssElem>(roots.Count + pb.divClassStack.Count + pb.sectionStack.Count + 1);
        chain.AddRange(roots);
        var s = 0;
        for (var i = 0; i < pb.divClassStack.Count; i++)
        {
            for (; s < pb.sectionStack.Count && pb.sectionStack[s].Depth <= i; s++) chain.Add(pb.sectionStack[s].Elem);
            var elem = OpenBlockElem(pb, i);
            chain.Add(withIds || elem.Id is null ? elem : new CssElem { Tag = elem.Tag, Classes = elem.Classes });
        }
        for (; s < pb.sectionStack.Count; s++) chain.Add(pb.sectionStack[s].Elem);
        return chain;
    }

    /// <summary>The open block at stack depth <paramref name="i"/> as a CSS element, parsed once while it is open.</summary>
    private static CssElem OpenBlockElem(ParseBlocksState pb, int i)
    {
        var cache = pb.divElemCache;
        if (cache.Count > pb.divClassStack.Count) cache.RemoveRange(pb.divClassStack.Count, cache.Count - pb.divClassStack.Count);
        for (var k = cache.Count; k <= i; k++)
            cache.Add(new CssElem
            {
                Tag = k < pb.divTagStack.Count ? pb.divTagStack[k] : "div",
                Id = k < pb.divIdStack.Count && pb.divIdStack[k].Length > 0 ? pb.divIdStack[k] : null,
                Classes = pb.divClassStack[k].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
            });
        return cache[i];
    }

    /// <summary>The document's own html and body elements as CSS elements (read once per conversion from the
    /// first of each tag in the markup); none for a fragment parsed without its document.</summary>
    private static List<CssElem> RootElements(ParseBlocksState pb)
    {
        if (pb.rootElems is not null) return pb.rootElems;
        if (pb.cv is not { } cv) return pb.rootElems = new List<CssElem>();
        return pb.rootElems = cv.rootElems ??= ReadRootElements(cv.html);
    }

    private static List<CssElem> ReadRootElements(string? html)
    {
        var roots = new List<CssElem>(2);
        if (html is null) return roots;
        foreach (var tag in new[] { "html", "body" })
        {
            var open = SafeRegex.Match(html, @"<" + tag + @"\b([^>]*)>", RegexOptions.IgnoreCase);
            if (open.Success) roots.Add(CssElemOf(tag, ParseAttributes(open.Groups[1].Value)));
        }
        return roots;
    }

    /// <summary>An element's tag, id and classes as the chain matcher reads them.</summary>
    private static CssElem CssElemOf(string lowerTag, Dictionary<string, string>? attrs)
    {
        string? id = null;
        attrs?.TryGetValue("id", out id);
        return new CssElem
        {
            Tag = lowerTag,
            Id = id is { Length: > 0 } ? id.Trim() : null,
            Classes = attrs is not null && attrs.TryGetValue("class", out var cls) && cls is not null
                ? cls.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : null,
        };
    }

    /// <summary>The element as a chain of CSS elements: every element open above it (tag and
    /// classes, as the stacks recorded them) and then itself.</summary>
    private static List<CssElem> OpenElementChain(ParseBlocksState pb, Token tok, string lowerTag)
    {
        var chain = OpenChain(pb, withIds: _quirksChainSheet);
        string? id = null;
        tok.Attributes?.TryGetValue("id", out id);
        chain.Add(new CssElem
        {
            Tag = lowerTag,
            Id = id,
            Classes = tok.Attributes is { } a && a.TryGetValue("class", out var cls) && cls is not null
                ? cls.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : null,
        });
        return chain;
    }

    /// <summary>A sheet rule's line-height on a calibrated-flow block (see the caller).</summary>
    private static void ApplySheetLineHeight(BlockStyle style, string value)
    {
        var lower = value.ToLowerInvariant();
        if (lower == "normal" || lower == "inherit") { if (lower == "normal") { style.SheetLineFactor = 0; style.LineBoxPt = 0; } return; }
        // A PERCENT line-height on the UA flow is a factor the block's descendants inherit as a
        // factor, each line resolving it against its own size (MEASURED, the evaluation form: the
        // `H1 { line-height: 125% }` heading lines 17.875 at 14.3 and its .8em span's line 14.3 at
        // 11.44; the body's inline `line-height: 100%` paces its 11 pt breaks 11 and the 12.65 h2
        // 12.65). A length or em stays the box it names.
        if (style.UaSerif && SafeRegex.Match(lower, @"^([\d.]+)\s*%$") is { Success: true } pct
            && double.TryParse(pct.Groups[1].Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var pctFactor) && pctFactor > 0)
        { style.UaLineFactor = pctFactor / 100.0; style.LineBoxPt = 0; return; }
        if (SafeRegex.IsMatch(lower, @"^[\d.]+$") && double.TryParse(lower,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var factor) && factor > 0)
        { style.SheetLineFactor = factor; style.LineBoxPt = 0; return; }
        if (lower.EndsWith("em") && !lower.EndsWith("rem") && double.TryParse(lower[..^2],
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var ems) && ems > 0)
        { style.LineBoxPt = ems * style.FontSize; style.SheetLineFactor = 0; return; }
        if (TryParseLength(lower) is { } pt && pt > 0) { style.LineBoxPt = pt; style.SheetLineFactor = 0; }
    }

    /// <summary>The rule's typography rides the block: a PERCENT font-size resolves against the
    /// inherited size (h1 { font-size: 120% } = 14.4 on the UA base), a length replaces it, a
    /// RESOLVABLE family rides the block's runs (h6 { font-family: Verdana }), a bold weight
    /// takes the bold resource, and text-align centres or justifies.</summary>
    private static void ApplySheetRuleTypography(ParseBlocksState pb, Dictionary<string, string> bmRule)
    {
        if (pb.browserUa && bmRule.TryGetValue("font", out var shorthand)) ApplySheetFontShorthand(pb, bmRule, shorthand);
        if (bmRule.TryGetValue("font-size", out var bmFsV))
        {
            var bmFs = bmFsV.Trim();
            // A relative size resolves against the INHERITED size. The UA flow reads that off
            // the style as it stands; the calibrated flow has already seated the tag's own
            // default there, so it resolves against the parent block instead (probed: an
            // h2 { font-size: 1.46em } under a 13 px body draws 14.235, not 1.46 x the
            // h2 default nor 1.46 x a fixed 11).
            var inherited = pb.sheetElementTypography && pb.parent is { FontSize: > 0 } par
                ? par.FontSize : pb.style.FontSize;
            if (bmFs.EndsWith("%", StringComparison.Ordinal)
                && double.TryParse(bmFs.TrimEnd('%'),
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var bmPct) && bmPct > 0)
                pb.style.FontSize = inherited * bmPct / 100.0;
            else if (pb.sheetElementTypography && bmFs.EndsWith("em", StringComparison.OrdinalIgnoreCase)
                && !bmFs.EndsWith("rem", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(bmFs[..^2],
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var bmEm) && bmEm > 0)
                pb.style.FontSize = inherited * bmEm;
            else if (TryParseCssFontSize(bmFs) is { } bmPt && bmPt > 0)
                pb.style.FontSize = bmPt;
        }
        // The sheet-typography flow takes the stack's first RESOLVABLE face (a "Segoe UI
        // Semilight", Segoe UI, … stack draws Segoe UI); the UA flow keeps its first-face reading.
        if (bmRule.TryGetValue("font-family", out var bmFamV))
        {
            if (pb.sheetElementTypography)
            {
                if (ResolvableFamily(bmFamV) is { } sheetFam) pb.style.FontFamily = sheetFam;
            }
            else if ((UaGenericFace(pb, bmFamV) ?? FirstFontFamily(bmFamV)) is { Length: > 0 } bmFam && WinMetricsFor(bmFam) is not null)
                pb.style.FontFamily = bmFam;
        }
        // The rule's line-height paces the block (calibrated flow): a unitless value is
        // a factor of the block's own size, a length is the line box itself, an em
        // length that box at the block's size, and `normal` returns to the flow's pitch
        // (probed: a 21 px body line-height paces every 10.5 pt heading line at 15.75; a
        // `p { line-height: 1.6 }` paces 9.75 pt text at 15.6).
        // (…and the UA flow reads the same box: its lines seat half-leading inside it)
        if ((pb.sheetElementTypography || pb.browserUa) && bmRule.TryGetValue("line-height", out var bmLhV))
            ApplySheetLineHeight(pb.style, bmLhV.Trim());
        if (bmRule.TryGetValue("font-weight", out var bmFwV)
            && (bmFwV.Trim() is "bold" or "bolder"
                || (int.TryParse(bmFwV.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var bmFwN) && bmFwN >= 600)))
            pb.style.FontRes = "F2";
        // …and a NORMAL weight undoes the tag's legacy bold (the sheet-typography flow:
        // probed, `h2 { font-weight: normal }` draws the title in the regular face).
        else if (pb.sheetElementTypography && bmFwV is not null
            && (bmFwV.Trim() is "normal" or "lighter"
                || (int.TryParse(bmFwV.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var bmFwLight) && bmFwLight < 600))
            && pb.style.FontRes == "F2")
        { pb.style.FontRes = "F1"; pb.style.EmBold = false; }
        // …and an italic style slants the block as a class rule's does (`blockquote { font-style: italic }`
        // draws the quotation in the italic face; Chrome)
        if (bmRule.TryGetValue("font-style", out var bmFstV) && StripImportant(bmFstV).Trim().ToLowerInvariant() is "italic" or "oblique")
            ApplyDeclaration("font-style", "italic", pb.style);
        if (bmRule.TryGetValue("text-align", out var bmTaV))
        {
            var bmTa = bmTaV.Trim().ToLowerInvariant();
            if (bmTa == "center") pb.style.AlignCenterAttr = true;
            else if (bmTa == "justify") pb.style.AlignJustify = true;
        }
        if (_quirksChainSheet || (pb.uaGridBlocks && pb.sheetElementTypography)) ApplySheetRuleBox(pb, bmRule);
    }

    /// <summary>The face the styled flow draws a generic family in; null for a named family and on any other flow.</summary>
    private static string? UaGenericFace(ParseBlocksState pb, string family)
        => pb.cv is not { uaNoFontDoc: true } ? null : GenericFace(family);

    /// <summary>The face a generic family stands for (Chrome's defaults on this platform: `sans-serif` Arial,
    /// `monospace` Courier New, `serif` the flow's own Times New Roman); null for a named family.</summary>
    private static string? GenericFace(string family) => family.Trim().ToLowerInvariant() switch
    {
        "sans-serif" => "Arial",
        "monospace" => "Courier New",
        "serif" => "Times New Roman",
        _ => null,
    };

    /// <summary>The face a block draws in when the first family of its declared stack cannot draw (a web font out of
    /// reach) and the first entry of the stack that can is a generic family: the face it stands for -
    /// `'Open Sans', sans-serif` draws in Arial. Null when a named face of the stack can draw first (the flow already
    /// draws that one), when none can, and for a fully-quoted value, which is one literal name, commas included.</summary>
    private static string? StackFallbackFace(string? stack)
    {
        if (string.IsNullOrEmpty(stack) || FirstFontFamily(stack) is not { } first || first.Contains(',')) return null;
        foreach (var part in stack.Split(','))
        {
            var name = part.Trim().Trim('"', '\'').Trim();
            if (GenericFace(name) is { } generic) return IsDrawableFace(generic) ? generic : null;
            if (IsDrawableFace(name)) return null;
        }
        return null;
    }

    /// <summary>A rule's `font` shorthand on a UA-flow block: the size (an em or percent of the inherited one), the
    /// first family that can draw, a bold weight before the size and the line-height after its
    /// slash - each where the rule's own longhand does not state it (probed: `font: 0.875em/1.4 "Trebuchet MS",
    /// Arial` draws Trebuchet 10.5 on a 12 pt page).</summary>
    private static void ApplySheetFontShorthand(ParseBlocksState pb, Dictionary<string, string> bmRule, string shorthand)
    {
        var m = SafeRegex.Match(FontShorthandSizeRx, shorthand);
        if (!m.Success) return;
        var size = m.Groups["size"].Value.Trim();
        if (!bmRule.ContainsKey("font-size"))
        {
            var relative = SafeRegex.Match(size, @"^(\d*\.?\d+)(em|%)$", RegexOptions.IgnoreCase);
            if (relative.Success && double.TryParse(relative.Groups[1].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var factor) && factor > 0)
                pb.style.FontSize *= relative.Groups[2].Value == "%" ? factor / 100.0 : factor;
            else if (TryParseCssFontSize(size) is > 0 and var sizePt) pb.style.FontSize = sizePt;
        }
        if (!bmRule.ContainsKey("font-family"))
            foreach (var name in m.Groups["family"].Value.Split(','))
                if ((UaGenericFace(pb, name) ?? FirstFontFamily(name)) is { Length: > 0 } family && WinMetricsFor(family) is not null)
                { pb.style.FontFamily = family; break; }
        var words = shorthand[..m.Groups["size"].Index];
        var bold = !bmRule.ContainsKey("font-weight") && SafeRegex.IsMatch(words, @"\b(?:bold(?:er)?|[6-9]00)\b", RegexOptions.IgnoreCase);
        if (bold) pb.style.FontRes = "F2";
        var lineHeight = SafeRegex.Match(shorthand[m.Groups["size"].Index..], @"^\S+?\s*/\s*([^\s,]+)");
        if (lineHeight.Success && !bmRule.ContainsKey("line-height")) ApplySheetLineHeight(pb.style, lineHeight.Groups[1].Value.Trim());
    }

    /// <summary>The sheet rule's BOX on a block of the sheet-typography flow: a background fills the
    /// block's line box, padding-left insets its text, and border-top / border-bottom are rules of
    /// their own width above and below the box - box space the flow steps over (measured on the
    /// section heading: a `#right_column H2 { BORDER-TOP: 3px solid; BACKGROUND; LINE-HEIGHT: 32px;
    /// BORDER-BOTTOM: 1px solid; PADDING-LEFT: 10px }` band is 27 pt tall, its title centred in the
    /// box 7.5 pt narrower than the line).</summary>
    private static void ApplySheetRuleBox(ParseBlocksState pb, Dictionary<string, string> bmRule)
    {
        var boxed = false;
        if ((bmRule.TryGetValue("background-color", out var bg) || bmRule.TryGetValue("background", out bg))
            && ParseCssColor(bg) is { } bgCol)
        {
            pb.style.BackgroundColor = bgCol;
            boxed = true;
        }
        if (bmRule.TryGetValue("border-top", out var bt)
            && TryParseBorderShorthand("border-top:" + bt, "border-top") is (var btW, var btCol) && btW > 0
            && !SafeRegex.IsMatch(bt, @"\bnone\b", RegexOptions.IgnoreCase))
        {
            pb.style.BorderTopOnly = true;
            pb.style.BorderWidth = btW;
            pb.style.BorderColor = btCol ?? Color.Black;
            if (pb.uaGridBlocks) { pb.style.UaBoxTopPt += btW; pb.style.UaRuleTopPt = btW; pb.style.UaRuleTopColor = btCol ?? Color.Black; }
            else pb.style.MarginTop += btW;
            boxed = true;
        }
        if (bmRule.TryGetValue("border-bottom", out var bb)
            && TryParseBorderShorthand("border-bottom:" + bb, "border-bottom") is (var bbW, var bbCol) && bbW > 0
            && !SafeRegex.IsMatch(bb, @"\bnone\b", RegexOptions.IgnoreCase))
        {
            pb.style.BorderBottomWidth = bbW;
            pb.style.BorderBottomColor = bbCol ?? Color.Black;
            if (pb.uaGridBlocks) pb.style.UaBoxBottomPt += bbW; else pb.style.MarginBottom += bbW;
            boxed = true;
        }
        if (boxed && bmRule.TryGetValue("padding-left", out var pl)
            && ChainLenPt(pl, pb.style.FontSize) is > 0 and var plPt)
            pb.style.BgPadLeftPt = plPt;
        // A UA-grid document's heading box: the rule's padding-top is space under its top rule and its
        // height a floor on the content box (measured on the quotation: `h4 { border-top: 2px; padding-top:
        // 10px; height: 30px; border-bottom: 1px }` stands 32.25 tall).
        if (pb.uaGridBlocks && pb.sheetElementTypography)
        {
            if (bmRule.TryGetValue("padding-top", out var ptV) && ChainLenPt(ptV, pb.style.FontSize) is > 0 and var ptPt)
                pb.style.UaPadTopPt += ptPt;
            if (bmRule.TryGetValue("padding-bottom", out var pbV) && ChainLenPt(pbV, pb.style.FontSize) is > 0 and var pbPt)
                pb.style.UaBoxBottomPt += pbPt;
            if (bmRule.TryGetValue("height", out var hV) && ChainLenPt(hV, pb.style.FontSize) is > 0 and var hPt)
                pb.style.ExplicitHeight = Math.Max(pb.style.ExplicitHeight, hPt);
            if (bmRule.TryGetValue("width", out var wV) && ChainLenPt(wV, pb.style.FontSize) is > 0 and var wPt)
                pb.style.WidthPx = wPt / 0.75;
        }
        if (boxed) pb.style.SheetBox = true;
    }
}
