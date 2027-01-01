using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The sheet rules the rows of its tables (`thead tr { border-bottom }`): only the styled flow's grid draws
    /// such a rule, across the row under its cells.</summary>
    private static bool SheetRulesTableRows(ConvertState cv)
        => cv.css.Any(kv => SafeRegex.IsMatch(kv.Key.Trim(), @"^(?:table\s+)?(?:thead|tbody)\s+tr$", RegexOptions.IgnoreCase)
            && (kv.Value.TryGetValue("border-bottom-style", out var line) || kv.Value.TryGetValue("border-bottom", out line))
            && line.Contains("solid", StringComparison.OrdinalIgnoreCase));

    /// <summary>On a page whose sheet rules its table rows, the pagination hints, a side with no border and the float
    /// of a cell's own text (a currency sign at the start of its cell) end nothing.</summary>
    private static bool RuledRowsPageKeepsFlow(ConvertState cv, KeyValuePair<string, Dictionary<string, string>> kv, string prop)
        => (prop is "orphans" or "widows" or "break-after" or "break-before"
                || prop is "border-top-style" or "border-right-style" or "border-bottom-style" or "border-left-style"
                    && StripImportant(kv.Value[prop]).Trim().Equals("none", StringComparison.OrdinalIgnoreCase)
                || prop == "float" && SafeRegex.Match(kv.Key.Trim(), @"^(?:span)?(\.[\w-]+)$", RegexOptions.IgnoreCase) is { Success: true } floated
                    && ClassStandsInsideTablesOnly(MarkupSansScripts(cv), floated.Groups[1].Value))
            && SheetRulesTableRows(cv);

    /// <summary>The declarations of a page of dressed tables that the styled flow reads itself and that end nothing.</summary>
    private static bool DressedPageRuleStaysInFlow(ConvertState cv, KeyValuePair<string, Dictionary<string, string>> kv, string prop)
    {
        // A text-transform changes the case its element's text is drawn in and lays nothing out: the styled flow
        // reads it off the cascade before it lays the page out (see WithTextTransformsApplied).
        if (prop == "text-transform") return true;
        // ...and so does a text-overflow: it decides how a clipped line ends, not where anything stands.
        if (prop == "text-overflow") return true;
        // A block rule's width of a plain length is the width of the box its block wraps in (the styled flow reads it
        // off the rule: see ApplyUaRuleBox).
        // (a class's that sets type in its box: a bare tag's width is a calibrated heading box, a sizing wrapper's is the
        //  sheet geometry the page is laid out on, and an element the rule makes inline is no block)
        if (prop == "width" && kv.Key.Trim().StartsWith('.') && IsBlockBoxSelector(kv.Key)
            && (kv.Value.ContainsKey("font-size") || kv.Value.ContainsKey("font-family") || kv.Value.ContainsKey("font"))
            && !(kv.Value.TryGetValue("display", out var display) && display.Contains("inline", StringComparison.OrdinalIgnoreCase))
            && TryParseLength(kv.Value[prop]) is > 0) return true;
        // A two-part descendant rule that paints the blocks it reaches (`.chart div { background-color: green;
        // margin: 8px }`) states those boxes: the styled flow reads its margin shorthand of lengths off the rule
        // (see UaDescendantRule).
        var paints = kv.Value.ContainsKey("background-color") || kv.Value.ContainsKey("background");
        if (prop == "margin" && paints && IsDescendantBlockSelector(kv.Key) && MarginShorthandOfLengths(kv.Value[prop])) return true;
        // ...and a width a block rule states beside its own background is the width of the box that rule paints.
        if (prop == "width" && paints && IsBlockBoxSelector(kv.Key) && TryParseLength(kv.Value[prop]) is > 0) return true;
        // ...or beside its own frame: the width of the box that rule frames.
        if (prop == "width" && kv.Value.Keys.Any(IsFrameProperty) && IsFramedBlockSelector(kv.Key)
            && SelectorNamesAFramedBlock(MarkupSansScripts(cv), kv.Key) && TryParseLength(kv.Value[prop]) is > 0) return true;
        // ...and so is the frame it states: the box is filled under it and framed round its padding.
        if (prop == "border" && paints && IsBlockBoxSelector(kv.Key) && !kv.Key.Trim().Equals("body", StringComparison.OrdinalIgnoreCase)) return true;
        // ...and a block rule's frame with no fill under it frames that block alone (Chrome: `.s { border: 1px solid }`,
        // `p { border-bottom }`, `section { border; padding }` rule round the block's padding box, the flow around unchanged).
        if (IsFrameProperty(prop) && IsFramedBlockSelector(kv.Key) && SelectorNamesAFramedBlock(MarkupSansScripts(cv), kv.Key)) return true;
        // ...and so does a two-part descendant rule's frame on such a block of a class (`#form .title { border-bottom }`): the cascade
        // reaches the block through its open ancestors (see SheetRuleFor).
        // (a block tag of a class reaches as narrowly as the class alone: `#fattura-elettronica div.page { border }`)
        if (IsFrameProperty(prop) && RuleFramesDescendantBlock(cv, kv.Key)) return true;
        // A shadow round a block the rule frames paints outside that frame and moves nothing.
        if (prop == "box-shadow" && kv.Value.Keys.Any(IsFrameProperty)
            && (IsFramedBlockSelector(kv.Key) && SelectorNamesAFramedBlock(MarkupSansScripts(cv), kv.Key) || RuleFramesDescendantBlock(cv, kv.Key)))
            return true;
        // A list without markers is a list the flows draw: every flow reads the marker style off the cascade (see ListStyleTypeFor)
        // - none, or a bullet or a count it names (`li.listing1 { list-style-type: disc }`), its marker standing outside.
        if (prop is "list-style-type" or "list-style" && DrawnListStyle(StripImportant(kv.Value[prop])))
            return true;
        // A label a class floats right - every element carrying the class holds its text alone (`.versione { float: right }`
        // round "Versione FPR12") - stands at the right edge of its box, and the flow beside it is unchanged.
        if (prop == "float" && StripImportant(kv.Value[prop]).Trim().Equals("right", StringComparison.OrdinalIgnoreCase)
            && FloatsATextLabel(MarkupSansScripts(cv), kv.Key)) return true;
        // A floor under a box centred between auto side margins (`#fattura { margin: auto; max-width: 1280px; min-width: 930px }`)
        // widens nothing the page's content box does not hold: the box takes the content box.
        if (prop == "min-width" && kv.Value.TryGetValue("margin-left", out var minMl) && kv.Value.TryGetValue("margin-right", out var minMr)
            && minMl.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase) && minMr.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase))
            return true;
        // ...and the frame and the size of an empty inline-block span a class draws (a form's check box, `.checkbox_box {
        // display: inline-block; border: 2px solid; width: 20px; height: 20px }`): the styled flow draws it as its box
        // (see EmptyInlineBoxesAsDivs).
        if ((IsFrameProperty(prop) || prop is "width" or "height") && EmptyInlineBoxClass(MarkupSansScripts(cv), kv) is not null) return true;
        // The one wrapper the body holds, stating its width between auto side margins, is the box the page's content
        // lays out in (see SeatCentredWrapperBox): its width, margin and padding seat the flow and end nothing.
        if (prop is "width" or "margin" or "margin-left" or "margin-right" or "padding" && CentredWrapperBox(cv) is { } wrapper
            && string.Equals(wrapper.Selector, kv.Key.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        // A rule for the pictures under a scope (`#overview img { width: 64px; margin-bottom: 13px }`) sizes and
        // seats its picture alone: the cell that holds it reads the box off the rule.
        if (SafeRegex.IsMatch(kv.Key.Trim(), @"^[#.][\w-]+\s+img$", RegexOptions.IgnoreCase) && prop is "width" or "height" or "margin-bottom" or "margin-top") return true;
        // A framework sheet's shadows paint outside their boxes and move nothing, and its least lines either side of a break
        // are pagination hints (Bootstrap's print block: `* { text-shadow: none !important; box-shadow: none !important }`,
        // `p, h2, h3 { orphans: 3; widows: 3 }`); a page's own sheet keeps the calibrated reading.
        if (prop is "text-shadow" or "box-shadow" or "orphans" or "widows" && IsFrameworkSheet(cv)) return true;
        // A framework sheet's max-width of the whole containing block (or none) clamps nothing (Bootstrap's `label {
        // max-width: 100% }`); a page's own sheet keeps the calibrated reading.
        if (prop == "max-width" && IsFrameworkSheet(cv) && StripImportant(kv.Value[prop]).Trim().ToLowerInvariant() is "100%" or "none") return true;
        // ...and so is a class rule's plain length width when another rule paints that class's blocks - a descendant
        // rule scoped under the form (`.page { width: 1024px }` beside `#form .page { background-color: #fff }`): the
        // width of the box that rule paints (the styled flow reads it: see ApplyUaRuleBox).
        if (prop == "width" && kv.Key.Trim().StartsWith('.') && IsFramedBlockSelector(kv.Key)
            && SelectorNamesAFramedBlock(MarkupSansScripts(cv), kv.Key) && TryParseLength(StripImportant(kv.Value[prop]).Trim()) is > 0
            && ClassIsPaintedByARule(cv, kv.Key.Trim())) return true;
        // A width that shrinks its element to its content (`fit-content`) sizes that box alone.
        if (prop == "width" && SafeRegex.IsMatch(kv.Value[prop], @"^\s*(?:fit|max|min)-content\s*$", RegexOptions.IgnoreCase)) return true;
        // ...and one edge of a class the markup carries inside tables alone rules a cell's own content, which the grid draws.
        return prop is "border-top" or "border-bottom" && ClassStandsInsideTablesOnly(MarkupSansScripts(cv), kv.Key);
    }

    /// <summary>The class of a one-class rule that makes its element an inline-block box of a stated width and height,
    /// when every element of the markup carrying that class is a span holding no more than a mark (a drawn check box, ticked or not); null otherwise.</summary>
    private static string? EmptyInlineBoxClass(string markup, KeyValuePair<string, Dictionary<string, string>> kv)
    {
        var m = SafeRegex.Match(kv.Key.Trim(), @"^\.([\w-]+)$");
        if (!m.Success || !kv.Value.TryGetValue("display", out var display)
            || !StripImportant(display).Trim().Equals("inline-block", StringComparison.OrdinalIgnoreCase)
            || !kv.Value.TryGetValue("width", out var w) || TryParseLength(StripImportant(w).Trim()) is not > 0
            || !kv.Value.TryGetValue("height", out var h) || TryParseLength(StripImportant(h).Trim()) is not > 0) return null;
        var cls = Regex.Escape(m.Groups[1].Value);
        var carriers = SafeRegex.Matches(markup, @"<(\w+)\b[^>]*\bclass\s*=\s*[""'][^""']*(?<![\w-])" + cls + @"(?![\w-])[^""']*[""'][^>]*>([^<]{0,3}</\1\s*>)?", RegexOptions.IgnoreCase);
        if (carriers.Count == 0) return null;
        foreach (Match c in carriers)
            if (!c.Groups[1].Value.Equals("span", StringComparison.OrdinalIgnoreCase) || !c.Groups[2].Success) return null;
        return m.Groups[1].Value;
    }

    /// <summary>The styled flow draws an empty inline-block span a class frames and sizes as the box it is: the span is
    /// spelt as a div keeping its own tag and its mark (Chrome: a form's `<p><span class="checkbox_box"></span></p>` is a 20 px
    /// square framed 2 px on a line of its own).</summary>
    private static string EmptyInlineBoxesAsDivs(ConvertState cv)
    {
        var html = cv.html;
        foreach (var kv in cv.css)
        {
            if (EmptyInlineBoxClass(MarkupSansScripts(cv), kv) is not { } cls) continue;
            html = SafeRegex.Replace(html, @"<span\b([^>]*\bclass\s*=\s*[""'][^""']*(?<![\w-])" + Regex.Escape(cls) + @"(?![\w-])[^>]*)>([^<]{0,3})</span\s*>",
                m => "<div" + m.Groups[1].Value + " " + UaSectionTagAttr + "=\"span\">" + m.Groups[2].Value + "</div>", RegexOptions.IgnoreCase);
        }
        return html;
    }

    /// <summary>A div that a one-class rule makes inline or inline-block, without a stated width, stands in its line
    /// like a span when it holds inline content alone: it is spelt as a span keeping its own tag (Chrome: a form's
    /// `<div class="radio-inline"><label><input type="radio"> Yes</label></div>` pair stands "o Yes o No" on one line).</summary>
    private static string InlineDivsAsSpans(ConvertState cv)
    {
        var html = cv.html;
        foreach (var kv in cv.css)
        {
            var m = SafeRegex.Match(kv.Key.Trim(), @"^\.([\w-]+)$");
            if (!m.Success || !kv.Value.TryGetValue("display", out var display)
                || StripImportant(display).Trim().ToLowerInvariant() is not ("inline-block" or "inline")
                || kv.Value.ContainsKey("width") || kv.Value.ContainsKey("height") || kv.Value.ContainsKey("float")) continue;
            var cls = Regex.Escape(m.Groups[1].Value);
            html = SafeRegex.Replace(html,
                @"<div\b([^>]*\bclass\s*=\s*[""'][^""']*(?<![\w-])" + cls + @"(?![\w-])[^>]*)>((?:(?!<(?:/?div|p|table|ul|ol|dl|h[1-6]|form|section|article|blockquote|pre|hr)\b)[\s\S])*?)</div\s*>",
                d => "<span" + d.Groups[1].Value + " " + UaSectionTagAttr + "=\"div\">" + d.Groups[2].Value + "</span>", RegexOptions.IgnoreCase);
        }
        return html;
    }

    /// <summary>A label or a span that a one-class rule makes a block (`.control-label { display: block !important }`)
    /// stands on lines of its own with its own box when it holds inline content alone: it is spelt as a div keeping its
    /// own tag, so its rules - the tag's and the class's - give it its margins and paddings (Chrome: a form's field label
    /// stands 5 px over its value, its column's 15 px padding in).</summary>
    private static string BlockLabelsAsDivs(ConvertState cv)
    {
        var html = cv.html;
        foreach (var kv in cv.css)
        {
            var m = SafeRegex.Match(kv.Key.Trim(), @"^\.([\w-]+)$");
            if (!m.Success || !kv.Value.TryGetValue("display", out var display)
                || !StripImportant(display).Trim().Equals("block", StringComparison.OrdinalIgnoreCase)
                || kv.Value.ContainsKey("float") || kv.Value.ContainsKey("position")) continue;
            var cls = Regex.Escape(m.Groups[1].Value);
            html = SafeRegex.Replace(html,
                @"<(label|span)\b([^>]*\bclass\s*=\s*[""'][^""']*(?<![\w-])" + cls + @"(?![\w-])[^>]*)>((?:(?!<(?:/?(?:label|span|div)|p|table|ul|ol|dl|h[1-6]|form|section|article|blockquote|pre|hr)\b)[\s\S])*?)</\1\s*>",
                d => "<div" + d.Groups[2].Value + " " + UaSectionTagAttr + "=\"" + d.Groups[1].Value.ToLowerInvariant() + "\">" + d.Groups[3].Value + "</div>",
                RegexOptions.IgnoreCase);
        }
        return html;
    }

    /// <summary>Whether a rule of the sheet whose selector ends in the class (`.page`, `#form .page`) paints a background.</summary>
    private static bool ClassIsPaintedByARule(ConvertState cv, string classSelector)
    {
        foreach (var rule in cv.css)
        {
            var key = rule.Key.Trim();
            if (!(key.Equals(classSelector, StringComparison.OrdinalIgnoreCase) || key.EndsWith(" " + classSelector, StringComparison.OrdinalIgnoreCase))) continue;
            if ((rule.Value.TryGetValue("background-color", out var fill) || rule.Value.TryGetValue("background", out fill)) && ParseCssColor(fill) is not null)
                return true;
        }
        return false;
    }

    /// <summary>The tail of a two-part descendant selector headed by an id, a class or a tag (`#form .title` -> `.title`);
    /// null for any other selector.</summary>
    private static string? DescendantTail(string selector)
    {
        var m = SafeRegex.Match(selector.Trim(), @"^(?:[a-zA-Z][\w-]*)?(?:[.#][\w-]+)?\s+([^\s>+~]+)$");
        return m.Success && m.Value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0].Length > 0 ? m.Groups[1].Value : null;
    }

    /// <summary>A two-part descendant rule framing a block of a class (`#form .title`, `#form div.page`) the markup holds.</summary>
    private static bool RuleFramesDescendantBlock(ConvertState cv, string selector)
        => DescendantTail(selector) is { } tail && tail.Contains('.') && IsFramedBlockSelector(tail)
            && SelectorNamesAFramedBlock(MarkupSansScripts(cv), tail);

    /// <summary>The rule's class (alone, or a descendant rule's class tail) is carried only by divs, spans or paragraphs that
    /// hold their text alone - a short label, no element inside.</summary>
    private const int LabelScanChars = 120;   // a label's text (80) and its close tag

    private static bool FloatsATextLabel(string markup, string selector)
    {
        var sel = selector.Trim();
        var cls = SafeRegex.Match(DescendantTail(sel) ?? sel, @"^(?:[a-zA-Z]+)?\.([\w-]+)$") is { Success: true } cm ? cm.Groups[1].Value : null;
        if (cls is null) return false;
        var carriers = SafeRegex.Matches(markup, @"<([a-zA-Z][\w-]*)\b[^>]*\bclass\s*=\s*""[^""]*(?<![\w-])" + Regex.Escape(cls) + @"(?![\w-])[^""]*""[^>]*>",
            RegexOptions.IgnoreCase);
        if (carriers.Count == 0) return false;
        foreach (Match c in carriers)
        {
            var tag = c.Groups[1].Value.ToLowerInvariant();
            if (tag is not ("div" or "span" or "p")) return false;
            var at = c.Index + c.Length;
            var label = SafeRegex.Match(markup.Substring(at, Math.Min(LabelScanChars, markup.Length - at)),
                @"^([^<]{0,80})</" + tag + @"\s*>", RegexOptions.IgnoreCase);
            if (!label.Success || label.Groups[1].Value.Trim().Length == 0) return false;
        }
        return true;
    }

    /// <summary>A border declaration: the shorthand, one side's, or the width, style or colour of all four.</summary>
    private static bool IsFrameProperty(string prop)
        => prop is "border" or "border-top" or "border-right" or "border-bottom" or "border-left"
            or "border-width" or "border-style" or "border-color";

    /// <summary>A block the styled flow opens itself and frames from its rule: a block tag (sectioning ones too), with a
    /// class or not, a class, or an id - never the body, whose frame is the page's.</summary>
    private static bool IsFramedBlockSelector(string selector)
        => SafeRegex.IsMatch(selector.Trim(), @"^(?:(?:p|div|h[1-6]|blockquote|pre|address|center|section|article|aside|nav|header|footer|main)(?:\.[\w-]+)?|\.[\w-]+|#[\w-]+)$", RegexOptions.IgnoreCase);

    /// <summary>The block the frame rule names is one the markup holds: a block tag, or a class or id some block
    /// tag carries (a form is one: see FormsOutsideTablesAsDivs) - a class only tables carry (`.Form-table { border-color }`)
    /// is the grid's skin, not a block's frame.</summary>
    private static bool SelectorNamesAFramedBlock(string markup, string selector)
    {
        var sel = selector.Trim();
        var at = sel.IndexOfAny(new[] { '.', '#' });
        if (at < 0) return true;
        var tag = at > 0 ? sel[..at] : @"p|div|h[1-6]|blockquote|pre|address|center|section|article|aside|nav|header|footer|main|form";
        var attr = sel[at] == '.' ? "class" : "id";
        return SafeRegex.IsMatch(markup, @"<(?:" + tag + @")\b[^>]*\b" + attr + @"\s*=\s*(?:""[^""]*|'[^']*|[^\s>""']*)(?<![\w-])"
            + Regex.Escape(sel[(at + 1)..]) + @"(?![\w-])", RegexOptions.IgnoreCase);
    }

    private static bool ScanRulePropertyForLayout(ConvertState cv, KeyValuePair<string, Dictionary<string, string>> kv, string prop)
    {
        if (PropertyCannotPullFlowOntoGeometry(kv, prop)) return true;
        // `margin: 0 auto` (any mix of zeros and autos) authors no flow
        // geometry — auto centres a box no wider than the content band,
        // zero is the reset (`!important` is its rank in the cascade, not part of the value).
        if (prop == "margin"
            && SafeRegex.IsMatch(StripImportant(kv.Value[prop]).Trim(), @"^(?:(?:0(?:px|pt|em|in|cm|mm)?|auto)\s+)*(?:0(?:px|pt|em|in|cm|mm)?|auto)$",
                RegexOptions.IgnoreCase)) return true;
        // …and a PULL-UP shorthand - a negative top value with a zero or auto left - states a
        // stated margin the flow reads off the shorthand itself (the e-mail cards' `.header_sub
        // h2 { margin: -15px 3px 0 0 }` pulls the heading up inside its card; the reference
        // renders the document in the flow with it). A positive vertical shorthand keeps the
        // calibrated disqualification.
        if (prop == "margin" && MarginShorthandPullsUp(kv.Value[prop])) return true;
        // …and on a sheet scoped under the body's own class, a shorthand whose SIDES are zero
        // states the vertical margins the UA flow reads off the rule (the change-control print
        // sheet's `h1 { margin: 0.75em 0 }` and `pre { margin: 0.25em 0 0 0 }`)
        if (prop == "margin" && cv.bodyClassSheet && MarginShorthandSidesZero(kv.Value[prop])) return true;
        // ...and a shorthand of plain lengths on a rule the flow's blocks read whole - a bare tag, a class, a
        // tag with a class, the body's own box - states the four margins the flow lays out (probed:
        // `h1 { margin: 25px }` opens the heading max(body margin, 18.75) down and 18.75 in, `p { margin: 30px
        // 40px }` steps its paragraphs 22.5 apart, 30 in).
        if (prop == "margin" && IsBlockBoxSelector(kv.Key) && MarginShorthandOfLengths(kv.Value[prop])) return true;
        // A letter-spacing dresses its own element's glyphs and lays nothing else out (probed:
        // `h1 { letter-spacing: 1px }` leaves the reference's page in the UA flow, its heading the UA
        // serif 33.75 centred and its grid's cells apart).
        if (prop == "letter-spacing") return true;
        // A multi-column rule this flow does not lay out leaves the rest of the sheet standing: the flow sets the
        // container's blocks in one column, where leaving it lost every rule of the sheet (a report's `.columns
        // { column-count: 2 }` cost it its body size, its table rules and its quotation's rule; Chrome). A container of
        // paragraphs alone is the multi-column dialect's, which takes the page before this scan (CssColumns.cs).
        if (prop is "column-count" or "column-gap" or "columns") return true;
        if (DressedPageRuleStaysInFlow(cv, kv, prop) || RuledRowsPageKeepsFlow(cv, kv, prop)) return true;
        // Vertical margins on a rule the block-margin override applies
        // (the h1/p margin resets of the order-ticket family) render in
        // the flow — they do not disqualify it. A class margin-left
        // indents its block in the flow the same way.
        if (prop is "margin-top" or "margin-bottom" or "margin-left") return true;
        // …as do a margin-right, which insets the block from the right edge, and a text-indent, which moves the
        // block's first line (a hanging block's back over its margin-left): both render in the flow.
        if (prop is "margin-right" or "text-indent") return true;
        // A line-height rule is typography the UA flow paces its lines by, not a layout it
        // leaves the flow for (probed: `p { line-height: 3.9em }` paces the UA serif paragraph at
        // 46.8 pt under the UA h1; `p { line-height: 1.5em }` at 18; a bold 14 pt span's 16 pt
        // box rides its UA line).
        if (prop == "line-height") return true;
        // A visibility rule hides or shows its element in place - a hidden box keeps its space - and lays
        // nothing else out (probed: a `.Invisible { visibility: hidden }` span in a grid cell leaves the
        // reference's table, rows and cells in the flow, the span's space kept).
        // (…a one-part class, tag or id rule - `#btnAddNew { visibility: hidden }` hides the one control a script
        // toggles; a descendant rule - `a.tip span`, a tooltip - hides through the table walker's chains)
        if (prop == "visibility" && SafeRegex.IsMatch(kv.Key.Trim(), @"^(?:[a-zA-Z]*(?:\.[\w-]+)?|#[\w-]+)$")) return true;
        // …and an AUTO width is the box the flow gives the element anyway (`body { width: auto }`, under
        // `@media print` too: the reference keeps the UA serif and the cells' class rules).
        if (prop is "width" or "min-width" && kv.Value[prop].Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)) return true;
        // ...and so is a FULL width on the body (the e-mail reset's `body { width: 100% !important }`): the body already
        // spans the page's content box.
        if (prop == "width" && kv.Key.Trim().Equals("body", StringComparison.OrdinalIgnoreCase)
            && StripImportant(kv.Value[prop]).Trim() == "100%") return true;
        // ...and an absolute width the body is pinned to (a statement's `body { width: 648pt }`): every flow lays its
        // blocks out on that box and the sheet grows round it (see bodyPinnedW).
        if (prop == "width" && kv.Key.Trim().Equals("body", StringComparison.OrdinalIgnoreCase)
            && PinnedBodyWidthPt("width:" + StripImportant(kv.Value[prop])) is > 0) return true;
        // …and a class PADDING longhand likewise. PROBED (against the reference): a typography
        // class carrying `font-weight; font-size; padding-top:15px` leaves the paragraphs
        // around it at the UA pitch, so the reference renders such a rule without leaving
        // its flow for it.
        if (prop is "padding" or "padding-top" or "padding-bottom" or "padding-left" or "padding-right")
            return true;
        // An inline-block class rule with a PERCENT width is a column the
        // flow renders (the title-column dialect): the label/input form's
        // 32 % label beside its 63 % control keeps the UA flow.
        if (prop is "width" or "min-width" && IsInlineBlockColumnRule(kv.Value)) return true;
        // A wrapper that opens directly with a table is the grid's HOST: its declared width is
        // the box the grid lays out in (Block.HostWidthPt), which the flow renders (probed:
        // `#divTable { width: 2000px }` round a 20-column grid pages 96 + 1500 - 1.5 + 90).
        if (prop == "width" && IsGridHostSelector(cv.html, kv.Key)) return true;
        // A max-width at or beyond the UA content band cannot clamp
        // anything on this sheet — it is inert for the flow.
        if (prop == "max-width" && TryParseLength(kv.Value[prop].Trim()) is { } mwInert
            && mwInert >= cv.pageWidth - 96.0 - 72.0) return true;
        // A form control's rule (`textarea { width: 950px }`, its border, padding, font)
        // dresses the control alone - the sheet-box lookup already sizes the box - and
        // says nothing about the flow around it (probed: the reference keeps its flow and
        // draws the 712.5 x 27 pt control at the cell's content corner).
        if (IsControlSelector(kv.Key)) return true;
        // A horizontal rule's border declarations (`hr { border-width: 1px }`, its style or colour)
        // dress the rule's own stroke and lay nothing else out: the flow around the rule is the
        // one the reference keeps (its breaks after a table each a line box, its text under the grid).
        if (IsRuleSelector(kv.Key) && prop.StartsWith("border", StringComparison.Ordinal)) return true;
        // …and one edge of a class the markup carries on table cells alone is that cell's own rule, which
        // the grid draws (probed: a title cell's `.header { border-bottom: #cb3100 3px solid }` ahead of
        // the page leaves its seven-column grid below it in the flow).
        if (prop is "border-top" or "border-right" or "border-bottom" or "border-left"
            && ClassStandsOnCellsOnly(MarkupSansScripts(cv), kv.Key)) return true;
        // A DEAD-SHEET document's residual head rules: a text-direction or scripting property
        // lays nothing out (`unicode-bidi: isolate` on a wiki's edit links, an IE `behavior:`
        // url) - the flow keeps its box model. (A live-sheet document keeps the full test: the
        // PDF-export's `.ie .stl_N` letter-spacing hacks name no element either, yet that
        // document is no UA page - it lost a page as one.)
        if (IsDeadExternalCssDoc(cv) && prop is "unicode-bidi" or "behavior") return true;
        // ...and a rule whose selector names a class the markup never carries (a script
        // widget's `.suggestions`, a tooltip's `.referencetooltip li`) styles no element on the
        // sheet, so it cannot take the document out of the flow either.
        if (IsDeadExternalCssDoc(cv) && !SelectorNamesMarkup(MarkupSansScripts(cv), kv.Key)) return true;
        cv.cssLayoutFreeBrokenBy ??= kv.Key.Trim() + " { " + prop + ": " + kv.Value[prop] + " }";
        cv.cssLayoutFree = false;
        // the trace wants EVERY breaker, not the first: keep scanning under it
        if (Environment.GetEnvironmentVariable("ASPOSE_TRACE_PROFILE") == "1")
        { (cv.cssLayoutFreeBreakers ??= new List<string>()).Add(kv.Key.Trim() + " { " + prop + ": " + kv.Value[prop] + " }"); return true; }
        return false;
    }

    /// <summary>True for a list-style value every flow draws: a type keyword it knows, its marker outside the box
    /// (no `inside` position, no marker picture).</summary>
    private static bool DrawnListStyle(string value)
    {
        var words = value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 0 && ListStyleKeyword(value) is not null
            && words.All(w => w.Equals("outside", StringComparison.OrdinalIgnoreCase) || Array.IndexOf(ListStyleTypeWords, w.ToLowerInvariant()) >= 0);
    }
}
