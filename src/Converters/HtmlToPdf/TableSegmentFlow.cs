using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>Flow blocks: the flow stretch between tables parsed, its dangling p tags kept inert.</summary>
    private static void BuildNonTableSegment(FlowBlocksState fbk, string seg, List<(bool isTable, string html)> segs, int segIdx)
    {
        var before = fbk.list.Count;
        // UA flow: a table splits its wrapping <p> across segments, so the
        // stretch between two tables reaches here as "</p> <p><br/></p> <p>" -
        // the dangling close/open tags make the p-with-br parse as an inert
        // hard break instead of the full paragraph pitch the plain flow gives
        // it (probed: <p><br/></p> costs one whole paragraph pitch, exactly
        // like a text paragraph). Trim the orphan edges - ONLY on a
        // text-free spacer stretch, so a segment that carries real
        // paragraph text keeps its calibrated continuation parse.
        var uaSpacerSeg = false;
        if (fbk.cv.profile.uaBareDoc
            && HtmlFragment.StripHtmlTags(seg).Trim().Length == 0
            && SafeRegex.IsMatch(seg, @"<p\b[^>]*>\s*<br\b", RegexOptions.IgnoreCase))
        {
            var segTrim = SafeRegex.Replace(seg, @"^\s*</p\s*>", "", RegexOptions.IgnoreCase);
            segTrim = SafeRegex.Replace(segTrim, @"<p\b[^>]*>\s*$", "", RegexOptions.IgnoreCase);
            seg = segTrim;
            uaSpacerSeg = true;
        }
        // A table splits its enclosing containers across segments: the stretch AFTER one still
        // sits inside the div/font/span boxes that were open before it and keeps their
        // typography (measured: the dunning letter's closing notice stays 10 pt past its grid).
        if (fbk.cv.profile.uaStdSerif && segIdx > 0)
            seg = ReopenSplitContainers(segs, segIdx, seg, fbk.cv.profile.fieldsClass);
        fbk.list.AddRange(ParseBlocks(seg, fbk.cv.css, fbk.beforeMarkers, fbk.rowBlocks, fbk.cv.profile.metricFlow,
            fbk.cv.uaFlow || fbk.cv.profile.printGrid, fbk.cv.profile.uaStdSerif || fbk.cv.profile.printGrid,
            FlowRootFontPt(fbk.cv),
            bandDialect: fbk.cv.profile.floatBandDoc, formDialect: fbk.cv.profile.formHorizontalDoc,
            brBlankLines: fbk.cv.profile.formDialectTables || fbk.cv.profile.elementGridDoc || (fbk.cv.profile.uaGridSheet), uaGridBlocks: fbk.cv.profile.uaGridSheet, uaBlockRhythm: fbk.cv.profile.sectionedReport, html5UaHeadings: fbk.cv.html5BareUa || (fbk.cv.html5Doctype && fbk.cv.profile.uaStdSerif),
            controlBoxes: fbk.cv.profile.escapedAttrDoc, articleRhythm: fbk.cv.articleFlow,
            bodyBoxRhythm: fbk.cv.profile.bodyBoxGridDoc,
            containerBoxIndents: fbk.cv.profile.chartCardDoc, coverStyles: fbk.cv.printCoverDoc,
            inlineBlockCols: fbk.inlineBlockColRules,
            cv: fbk.cv,
            absSpanLedger: fbk.absSpanLedger,
            spanClassTypography: fbk.cv.profile.ptReportDoc,
            fieldsetBoxes: fbk.cv.fieldsetDoc || fbk.cv.uaFieldsetBoxes, uaFieldset: fbk.cv.uaFieldsetBoxes,
            uaPMargins: fbk.cv.profile.emailNewsletterDoc,
            msoParagraphs: fbk.cv.profile.msoFilteredDoc,
            wordMail: fbk.cv.profile.wordMailDoc, wordExport: fbk.cv.profile.wordExportDoc,
                    // (the UA closing gaps of the whole-document parse - a list's or heading's box margin
                    // before a margin-less follower - reach the segments of a BARE UA document that carries
                    // tables; a styled document keeps the calibrated segments its greens were measured on)
                    uaClosingGaps: fbk.cv.profile.uaBareDoc && !fbk.cv.profile.sectionedReport && !fbk.cv.articleFlow
                        && !fbk.cv.profile.bodyBoxGridDoc && !fbk.cv.profile.redlineDiffDoc && !fbk.cv.profile.msoFilteredDoc,
            spanPtTypography: fbk.cv.profile.ptStyledFragment || fbk.cv.profile.redlineDiffDoc || fbk.cv.profile.wordMailDoc,
            dwFlow: fbk.cv.profile.dwFormDoc,
            floatFlow: fbk.cv.profile.floatBothSidesDoc,
            inlineEmphasisRuns: fbk.cv.profile.redlineDiffDoc,
            divBandBg: fbk.cv.profile.bodyPinnedW > 0,
            sheetElementTypography: fbk.cv.profile.sheetTypographyDoc,
                        chainRules: fbk.cv.profile.docChainRules, bodyLineBoxPt: fbk.cv.profile.bodyLineBoxPt,
                        contentWidthPt: fbk.cv.pageWidth - fbk.cv.marginLeft - fbk.cv.marginRight,
                        uaBoxes: fbk.cv.uaFlow && !fbk.cv.profile.printGrid));
        // A stretch between tables that is nothing but <br>s carries no text,
        // so the block parser yields nothing for it — yet each of those
        // breaks is a line box the next table starts below. The element-grid
        // dialect's body rule names a face but no size: its breaks ride the
        // UA base size in that face.
        if (uaSpacerSeg)
            for (var sb2 = before; sb2 < fbk.list.Count; sb2++)
                if (fbk.list[sb2].IsHardBreak) fbk.list[sb2].UaSpacerPara = true;
        // A text-carrying segment that FOLLOWS a table still opens
        // with the table's break tail (`</table><br/></p><p><br/></p>
        // <p>text`): its LEADING real line breaks are the same spacer
        // paragraphs (empty-<p> breaks are not - they cost nothing).
        // …but only where those breaks REALLY are that tail, which the shape says: the
        // breaks sit between PARAGRAPH boundaries. A leading break that is plain inline flow
        // (`</table><br><span><br>text`) is an ordinary line box and costs one line, not a
        // paragraph — marking it too put a whole extra empty line under every such table.
        if (fbk.cv.profile.uaBareDoc && segIdx > 0 && segs[segIdx - 1].isTable
            && SafeRegex.IsMatch(seg, @"^\s*(?:<br\b[^>]*>\s*)*</?p\b", RegexOptions.IgnoreCase))
            for (var sb3 = before; sb3 < fbk.list.Count; sb3++)
            {
                if (!fbk.list[sb3].IsHardBreak) break;
                if (fbk.list[sb3].IsLineBreak) fbk.list[sb3].UaSpacerPara = true;
            }
        if (fbk.list.Count == before && (fbk.cv.bodyCssFace ?? fbk.elementGridFace
                // (a UA-grid document's bare breaks between its tables are line boxes of the UA base font)
                ?? (fbk.cv.profile.uaBareDoc || (fbk.cv.profile.uaGridSheet) ? "Times New Roman" : null)) is { } segBrFace
            && WinMetricsFor(segBrFace) is { } segBr)
            foreach (Match _ in SafeRegex.Matches(seg, @"<br\b[^>]*>", RegexOptions.IgnoreCase))
                fbk.list.Add(new Block
                {
                    Text = "", IsHardBreak = true, IsLineBreak = true,
                    // (...of the size the sheet's body rule states, where the styled flow reads one)
                    ExplicitHeight = MetricLineHeight(
                        fbk.cv.profile.bodyCssFontPt > 0 ? fbk.cv.profile.bodyCssFontPt
                        : fbk.cv.bodyRuleOwnSize && fbk.cv.uaBodyFontPt > 0 ? fbk.cv.uaBodyFontPt : DefaultBodyFontPt, segBr.sum),
                });
    }

    /// <summary>The inline containers still open where the flow segments before
    /// <paramref name="segIdx"/> end, as their opening tags outermost-first: the segment after a
    /// table re-enters the boxes the table split it out of. A paragraph is never re-opened - an
    /// HTML parser closes one before a table.</summary>
    /// <summary>The container tags still open where segment <paramref name="segIdx"/> starts (their open
    /// tag text), outermost first, each list with the count of items opened in it so far.</summary>
    private static List<(string tag, string text, int items)> OpenContainerTags(List<(bool isTable, string html)> segs, int segIdx)
    {
        var open = new List<(string tag, string text, int items)>();
        foreach (var (isTable, html) in segs.Take(segIdx))
        {
            if (isTable) continue;
            foreach (Match m in SafeRegex.Matches(SplitContainerTagRx, html))
            {
                var tag = m.Groups["tag"].Value.ToLowerInvariant();
                if (m.Groups["close"].Length > 0)
                {
                    for (var i = open.Count - 1; i >= 0; i--)
                        if (open[i].tag == tag) { open.RemoveRange(i, open.Count - i); break; }
                }
                else if (!m.Groups["attrs"].Value.TrimEnd().EndsWith("/", StringComparison.Ordinal))
                {
                    // (an item counts on the innermost open list)
                    if (tag == "li")
                        for (var i = open.Count - 1; i >= 0; i--)
                            if (open[i].tag is "ol" or "ul") { open[i] = (open[i].tag, open[i].text, open[i].items + 1); break; }
                    open.Add((tag, m.Value, 0));
                }
            }
        }
        return open;
    }

    /// <summary>The background colour of the innermost block container a table segment stands in - a div
    /// open before the table and closed after it - from its own style, else its class rules; null when
    /// none declares one. The table paints that fill under itself: the box's background reaches it only so.</summary>
    private static Color? OpenWrapperBackground(List<(bool isTable, string html)> segs, int segIdx,
        IReadOnlyDictionary<string, Dictionary<string, string>>? css)
    {
        var open = OpenContainerTags(segs, segIdx);
        for (var i = open.Count - 1; i >= 0; i--)
            if (open[i].tag is "div" or "center" && DeclaredBackground(open[i].text, css) is { } fill) return fill;
        return null;
    }

    /// <summary>A container's declared background colour: its style attribute's, else the first of its
    /// classes whose rule declares one; null for none or a transparent one.</summary>
    private static Color? DeclaredBackground(string openTag, IReadOnlyDictionary<string, Dictionary<string, string>>? css)
    {
        // (a `background` shorthand names its colour first: "#fcaf17 linear-gradient(...)")
        static Color? Of(string value)
        {
            var v = value.Trim();
            if (v.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return null;
            return ParseCssColor(v) ?? (v.IndexOf(' ') > 0 ? ParseCssColor(v[..v.IndexOf(' ')]) : null);
        }
        var own = SafeRegex.Match(DivStyleOf(openTag), @"(?<![-\w])background(?:-color)?\s*:\s*([^;]+)", RegexOptions.IgnoreCase);
        if (own.Success && Of(own.Groups[1].Value) is { } ownFill) return ownFill;
        if (css is null) return null;
        var classes = SafeRegex.Match(openTag, @"\bclass\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase);
        if (!classes.Success) return null;
        var names = classes.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // (a compound two-class selector - ".Bg-color.cover_page" - before the single classes)
        var keys = new List<string>();
        foreach (var a in names)
            foreach (var b in names)
                if (!ReferenceEquals(a, b)) keys.Add("." + a + "." + b);
        foreach (var cls in names) keys.Add("." + cls);
        foreach (var key in keys)
            if (css.TryGetValue(key, out var rule)
                && (rule.TryGetValue("background-color", out var value) || rule.TryGetValue("background", out value))
                && Of(value) is { } fill)
                return fill;
        return null;
    }

    private static string ReopenSplitContainers(List<(bool isTable, string html)> segs, int segIdx, string seg, string? fieldsClass = null)
    {
        var open = OpenContainerTags(segs, segIdx);
        // Only a container that STYLES TYPOGRAPHY is worth re-opening: an unstyled wrapper
        // would add a block box the flow never had, and the tail draws the same without it.
        // (…and the field-list dialect's fields box: its inset and its rows' label columns reach the
        //  stretch after a grid only through it)
        // A list is re-opened whatever it styles, with its count carried on, and so is the item
        // the table split, marker-less: the items after the table keep their numbers. The close
        // tags of the block containers left out are dropped from the stretch: with nothing of
        // theirs open, each would pop a re-opened element off the style stack instead.
        var sb = new StringBuilder();
        var leftOut = new List<string>();
        for (var k = 0; k < open.Count; k++)
        {
            var (tag, text, items) = open[k];
            if (tag is "ol" or "ul")
                sb.Append(ReopenedList(tag, text, items, itemOpen: k + 1 < open.Count && open[k + 1].tag == "li"));
            else if (tag == "li")
                sb.Append("<li style=\"list-style-type:none\">");
            else if (SafeRegex.IsMatch(ReopenTypographyRx, text)
                || (fieldsClass is not null && SafeRegex.IsMatch(text, @"class\s*=\s*[""']?(?:[^""'>]*\s)?" + Regex.Escape(fieldsClass) + @"(?:[\s""'>]|$)", RegexOptions.IgnoreCase)))
                sb.Append(text);
            else if (tag is "div" or "center")
                leftOut.Add(tag);
        }
        if (sb.Length == 0) return seg;
        leftOut.Reverse();
        foreach (var tag in leftOut) seg = WithoutStrayClose(seg, tag);
        return sb.Append(seg).ToString();
    }

    /// <summary>The stretch without the first close of <paramref name="tag"/> that no open of it in the
    /// stretch matches (the stretch unchanged when there is none).</summary>
    private static string WithoutStrayClose(string seg, string tag)
    {
        var depth = 0;
        foreach (Match m in SafeRegex.Matches(seg, @"<(?<close>/?)" + tag + @"\b(?<attrs>[^>]*)>", RegexOptions.IgnoreCase))
        {
            if (m.Groups["close"].Length == 0)
            {
                if (!m.Groups["attrs"].Value.TrimEnd().EndsWith("/", StringComparison.Ordinal)) depth++;
            }
            else if (depth > 0) depth--;
            else return seg.Remove(m.Index, m.Length);
        }
        return seg;
    }

    /// <summary>A split list's open tag for the stretch after the table: an ordered list restarts at the
    /// number its next item carries (the item re-opened with it, marker-less, takes one count).</summary>
    private static string ReopenedList(string tag, string text, int items, bool itemOpen)
    {
        if (tag == "ul") return text;
        var startAttr = SafeRegex.Match(text, @"\bstart\s*=\s*[""']?(\d+)", RegexOptions.IgnoreCase);
        var start = startAttr.Success ? int.Parse(startAttr.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 1;
        var next = start + items - (itemOpen ? 1 : 0);
        var rest = startAttr.Success ? text.Remove(startAttr.Index, startAttr.Length) : text;
        return "<ol start=\"" + next.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"" + rest["<ol".Length..];
    }

    /// <summary>The typography a re-opened container must carry to be worth re-opening.</summary>
    private static readonly Regex ReopenTypographyRx = new Regex(
        @"(?<![-\w])(font-size|font-family|font-weight)\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>The container tags a table can split: they style, or number, what follows them.</summary>
    private static readonly Regex SplitContainerTagRx = new Regex(
        @"<(?<close>/?)(?<tag>div|span|font|center|b|i|u|strong|em|ol|ul|li)\b(?<attrs>[^>]*)>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);
}
