using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>Flow blocks: one segment of a table-bearing fragment parsed into blocks.</summary>
    private static bool BuildOneTableSegment(FlowBlocksState fbk, List<(bool isTable, string html)> segs, HashSet<int>? breakAfterSegs, int segIdx)
    {
        var (isTable, seg) = segs[segIdx];
        // HTML parsing: text sitting directly inside a table or a row belongs to no cell at
        // all, and a parser FOSTER-PARENTS it out of the table, immediately in front of it
        // (measured: the request form's `Telephone Reference Number: 199130`, authored
        // between a `<tr>` and its first `<td>` half way down the grid, is the reference's
        // FIRST line on the page). Ours dropped it on the floor.
        if (isTable && TakeFosterParentedText(ref seg) is { Length: > 0 } fostered)
            BuildNonTableSegment(fbk, fostered, segs, segIdx);
        if (UnwrapSingleColumnTable(fbk, seg, isTable)) return true;
        // (a stylesheet form's text-box table grids with its fields in their cells)
        var fieldGrid = isTable && fbk.cv.profile.fieldCellGrids && FieldGridTable(seg);
        // The escaped-attr dialect grids EVERY table — form controls
        // draw INSIDE grid cells rather than flattening the table.
        // A radio-only table grids too: its options ride the cells inline.
        // A UA form document grids its tables too: the metric grid seats their text
        // inputs and checkboxes as replaced boxes in the cells.
        var gridsControls = fbk.cv.profile.escapedAttrDoc || fbk.cv.profile.dwFormDoc || fbk.cv.profile.uaFormCells || fieldGrid;
        var flatForControls = isTable && !gridsControls
            && (fbk.perTableFormGate || fbk.cv.profile.fieldCellGrids) && HasVisibleFormControl(seg)
            && !RadioGridableControls(seg, fbk.cv.profile.uaStdSerif)
            && !ButtonFamilyControlsOnly(seg);
        // (a section wrapper flattened for a control it holds flows row by row instead)
        if (flatForControls && UnwrapSectionWrapperTable(fbk, seg)) return true;
        if (isTable && !flatForControls)
        {
            // The sheet-typography box flow: the table's own sheet margins (its tag and
            // class rules) are the box space above and below it (probed: `table
            // { margin-top: 5px }` seats a grid 3.75 under the box above).
            // (…and so are a UA-flow table's: `table.head { margin-bottom: 20px }` stands the item grid 15 under the
            //  invoice's head, where it stood flush)
            var (tableMt, tableMb) = fbk.cv.profile.sheetBoxFlow || fbk.cv.profile.uaStdSerif ? SheetTableMargins(fbk.cv.css, seg) : (0.0, 0.0);
            // (…a grid the sheet's element rules collapse spends its table rule's margin below itself - see the metric
            //  close - so the flow leaves that one alone)
            if (!fbk.cv.profile.sheetBoxFlow && SheetCollapsesElementGrid(fbk.cv.css)) tableMb = 0;
            // A UA-flow table opened by a bare <p> (the quirks idiom `<p> <table>`: the grid sits
            // inside the paragraph) stands the paragraph's block margin above it (measured: the
            // surgery-lights' second grid opens 13.5 under the first, the bare <p> between them).
            // (quirks documents only: a standards parser closes the paragraph before the table,
            // and the empty paragraph's margins collapse away - the statement's grid keeps its seat)
            if (fbk.cv.profile.uaStdSerif && _quirksRowStrut && segIdx > 0 && !segs[segIdx - 1].isTable
                && SafeRegex.IsMatch(segs[segIdx - 1].html, @"<p\b(?![^>]*/\s*>)[^>]*>\s*$", RegexOptions.IgnoreCase))
                tableMt = Math.Max(tableMt, UaParagraphMarginPt);
            // A UA-flow table's OWN inline margin-top is box space above it (measured: the
            // dunning letter's address grid opens 3.6 cm below the page top).
            if ((fbk.cv.profile.uaStdSerif || fbk.cv.profile.ptFormDoc)
                && SafeRegex.Match(seg, @"^\s*<table\b[^>]*>", RegexOptions.IgnoreCase) is { Success: true } tagM
                && InlineMarginSide(DivStyleOf(tagM.Value), MarginSideTop) is { } mtDecl
                && UaTableMarginPt(fbk.cv.css, mtDecl) is { } mtPt && mtPt > 0)
                tableMt = Math.Max(tableMt, mtPt);
            // …and the margin-top the innermost wrapper's id/class rule declares over a grid it
            // opens with (`#divTable { margin-top: 20px }` seats the grid 15 under the image).
            if (fbk.cv.profile.uaStdSerif && HostChainMarginTop(fbk.cv.css, fbk.hostChain) is { } hostMt && hostMt > 0)
                tableMt = Math.Max(tableMt, hostMt);
            fbk.list.Add(new Block
            {
                IsTable = true,
                WrapperFill = OpenWrapperBackground(segs, segIdx, fbk.cv.css),
                // (every table is told the scopes it stands in: the sheet pads its cells through them on any page)
                TableHtml = WithHostScopes(RestoreRowMarks(seg, fbk.rowBlocks), fbk.hostChain),
                FloatFirst = SafeRegex.IsMatch(seg, @"^<table\b[^>]*\balign\s*=\s*[""']?left",
                    RegexOptions.IgnoreCase),
                FieldGrid = fieldGrid,
                PageBreakAfterTable = breakAfterSegs?.Contains(segIdx) ?? false,
                MarginTop = tableMt,
                MarginBottom = tableMb,
                CssAncestors = fbk.openChain,
                HostChain = fbk.hostChain,
                HostFace = HostChainTypography(fbk.cv.css, fbk.hostChain).face,
                HostFontPt = HostChainTypography(fbk.cv.css, fbk.hostChain).pt,
                HostWidthPt = HostChainWidth(fbk.cv.css, fbk.hostChain),
            });
        }
        else
        {
            BuildNonTableSegment(fbk, seg, segs, segIdx);
        }
        return true;
    }

    /// <summary>The grid builder lays out a cell's own markup and knows no prebuilt rows: a row
    /// placeholder a nested grid carries gets its markup back, or the cell would lose that line.</summary>
    private static string RestoreRowMarks(string tableHtml, List<Block> rowBlocks)
    {
        if (rowBlocks.Count == 0 || tableHtml.IndexOf("<rowmark", StringComparison.Ordinal) < 0) return tableHtml;
        return SafeRegex.Replace(RowMarkRx, tableHtml, m =>
            int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var i) && i >= 0 && i < rowBlocks.Count
                && rowBlocks[i].RowSourceHtml is { } source ? source : m.Value);
    }

    private static readonly Regex RowMarkRx = new Regex(@"<rowmark i=""(\d+)""></rowmark>", RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>The face and size the nearest wrapper's id or class rule declares over a table (the
    /// inherited typography its cells draw in); null / 0 where no wrapper states one.</summary>
    private static (string? face, double pt) HostChainTypography(IReadOnlyDictionary<string, Dictionary<string, string>> css, List<CssElem>? chain)
    {
        string? face = null; double pt = 0;
        if (chain is null) return (face, pt);
        foreach (var el in chain)
        {
            // (a face the wrapper's own style names is inherited as its rule's is - probed: a grid in
            //  `<div style="font-family: tahoma,arial">` draws its cells in Tahoma)
            if (el.OwnFamily is { Length: > 0 } own && FirstFontFamily(own) is { Length: > 0 } ownFam
                && WinMetricsFor(ownFam) is not null) face = ownFam;
            // (the wrapper's ID rule alone - a class-typed wrapper keeps the calibrated grid its greens were measured on)
            var keys = new List<string>();
            if (el.Id is { Length: > 0 } id) { keys.Add("#" + id); keys.Add(el.Tag + "#" + id); }
            foreach (var key in keys)
            {
                if (!css.TryGetValue(key, out var rule)) continue;
                if (rule.TryGetValue("font-family", out var ff) && FirstFontFamily(ff) is { Length: > 0 } fam
                    && WinMetricsFor(fam) is not null) face = fam;
                if (rule.TryGetValue("font-size", out var fs) && TryParseCssFontSize(fs.Trim()) is { } fsPt && fsPt > 0) pt = fsPt;
            }
        }
        return (face, pt);
    }

    /// <summary>The box the innermost wrapper's id or class rule declares over a table (`#divTable {
    /// width: 2000px }`): the grid lays out in it, however narrow the page (probed: the 20-column grid
    /// shares the 1500 pt box equally and the sheet grows to it); 0 where no wrapper states one.</summary>
    private static double HostChainWidth(IReadOnlyDictionary<string, Dictionary<string, string>> css, List<CssElem>? chain)
    {
        if (chain is null) return 0;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var el = chain[i];
            var keys = new List<string>();
            if (el.Id is { Length: > 0 } id) { keys.Add("#" + id); keys.Add(el.Tag + "#" + id); }
            foreach (var key in keys)
                if (css.TryGetValue(key, out var rule) && rule.TryGetValue("width", out var w)
                    && !w.Contains('%') && TryParseLength(w.Trim()) is { } wPt && wPt > 0)
                    return wPt;
        }
        return 0;
    }

    /// <summary>The margin-top the innermost wrapper's id or class rule declares (pt); null where none.</summary>
    private static double? HostChainMarginTop(IReadOnlyDictionary<string, Dictionary<string, string>> css, List<CssElem>? chain)
    {
        if (chain is null || chain.Count == 0) return null;
        var el = chain[^1];
        var keys = new List<string>();
        if (el.Id is { Length: > 0 } id) { keys.Add("#" + id); keys.Add(el.Tag + "#" + id); }
        foreach (var key in keys)
            if (css.TryGetValue(key, out var rule) && rule.TryGetValue("margin-top", out var m)
                && TryParseLength(m.Trim()) is { } mPt && mPt > 0)
                return mPt;
        return null;
    }

    /// <summary>A `margin-top:` declaration in a style attribute, up to its terminator.</summary>
    private const string MarginTopDeclRx = @"(?<![-\w])margin-top\s*:\s*([^;""']+)";

    private const int MarginSideTop = 0;
    private const int MarginSideRight = 1;
    private const int MarginSideLeft = 3;

    private static readonly string[] MarginSideNames = { "top", "right", "bottom", "left" };

    /// <summary>What an inline style states for one side of its margin (0 top, 1 right, 2 bottom, 3 left): the side's
    /// own longhand, else that side of the `margin` shorthand in its one to four value grammar; null for neither.</summary>
    private static string? InlineMarginSide(string style, int side)
    {
        if (SafeRegex.Match(style, @"(?<![-\w])margin-" + MarginSideNames[side] + @"\s*:\s*([^;""']+)", RegexOptions.IgnoreCase) is { Success: true } own)
            return own.Groups[1].Value.Trim();
        if (SafeRegex.Match(style, @"(?<![-\w])margin\s*:\s*([^;""']+)", RegexOptions.IgnoreCase) is not { Success: true } all) return null;
        var parts = all.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var at = side switch { 0 => 0, 1 => parts.Length > 1 ? 1 : 0, 2 => parts.Length > 2 ? 2 : 0, _ => parts.Length > 3 ? 3 : parts.Length > 1 ? 1 : 0 };
        return parts[at];
    }

    /// <summary>A table's own margin in points, its `em` resolved against the size THE TABLE
    /// carries - the sheet's own `table { font-size }` when it states one, and the UA flow's
    /// base otherwise. The shared length parser assumes the flow's 11 pt default, which spends
    /// half a point too little above a 12 pt grid and moves everything under it.</summary>
    private static double? UaTableMarginPt(IReadOnlyDictionary<string, Dictionary<string, string>> css, string decl)
    {
        var em = SafeRegex.Match(decl, @"^(-?(?:\d+(?:\.\d+)?|\.\d+))\s*r?em$", RegexOptions.IgnoreCase);
        if (!em.Success) return TryParseLength(decl);
        if (!double.TryParse(em.Groups[1].Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var n)) return null;
        var basePt = css.TryGetValue("table", out var tRule)
            && tRule.TryGetValue("font-size", out var fsV)
            && TryParseCssFontSize(fsV.Trim()) is { } fsPt && fsPt > 0
            ? fsPt : DefaultBodyFontPt;
        return n * basePt;
    }

    /// <summary>The margins the sheet's `table` rule and the table's class rules declare, in points.</summary>
    /// <summary>The sheet's td rule strokes a solid border and its table or td rule collapses borders: the element
    /// rules' collapsed grid, whose metric close spends the table rule's bottom margin itself.</summary>
    private static bool SheetCollapsesElementGrid(Dictionary<string, Dictionary<string, string>> css)
    {
        static bool Collapses(Dictionary<string, string>? rule)
            => rule is not null && rule.TryGetValue("border-collapse", out var bc) && bc.Contains("collapse", StringComparison.OrdinalIgnoreCase);
        var td = ElementRule(css, "td");
        return td is not null && td.TryGetValue("border", out var b) && b.Contains("solid", StringComparison.OrdinalIgnoreCase)
            && (Collapses(td) || Collapses(css.TryGetValue("table", out var t) ? t : null));
    }

    private static (double top, double bottom) SheetTableMargins(Dictionary<string, Dictionary<string, string>> css, string tableHtml)
    {
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Overlay(string key)
        {
            if (css.TryGetValue(key, out var rule))
                foreach (var kv in rule) merged[kv.Key] = kv.Value;
        }
        Overlay("table");
        var clsM = SafeRegex.Match(tableHtml, @"^<table\b[^>]*\bclass\s*=\s*[""']([^""']+)", RegexOptions.IgnoreCase);
        if (clsM.Success)
            foreach (var c in clsM.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                Overlay("." + c);
                Overlay("table." + c);
            }
        if (!merged.ContainsKey("margin") && !merged.ContainsKey("margin-top") && !merged.ContainsKey("margin-bottom"))
            return (0, 0);
        var sb = new StringBuilder();
        foreach (var kv in merged) sb.Append(kv.Key).Append(':').Append(kv.Value).Append(';');
        var box = ParseInlineMarginBox(sb.ToString(), DefaultBodyFontPt);
        return (Math.Max(0, box.top), Math.Max(0, box.bottom));
    }

    /// <summary>Text authored directly inside a ROW, in no cell: removed from
    /// <paramref name="tableHtml"/> and returned as the markup a parser foster-parents in front
    /// of the table. Whitespace and comments return empty and leave the table untouched.</summary>
    private static string TakeFosterParentedText(ref string tableHtml)
    {
        var inRow = false;
        var inCell = false;
        var last = 0;
        // A tag inside a COMMENT is not markup: scan a same-length copy with the comment
        // regions blanked and slice the original by index (a commented-out `<td>` otherwise
        // reads as a real cell open and the stray `-->` after it as authored text).
        var scan = SafeRegex.Replace(HtmlCommentRx, tableHtml, cm => new string(' ', cm.Length));
        var rowStyle = "";
        // Every stray stretch is fostered, in source order, onto ONE line in front of the
        // table (measured: two rows each opening with text put both on the line above the
        // grid); the cuts are applied after the scan so the indices stay valid.
        var fostered = new StringBuilder();
        var cuts = new List<(int start, int end)>();
        foreach (Match m in SafeRegex.Matches(FosterScanRx, scan))
        {
            var tag = m.Groups["tag"].Value.ToLowerInvariant();
            var close = m.Groups["close"].Length > 0;
            if (inRow && !inCell && m.Index > last
                && FosterVisibleText(scan[last..m.Index]).Trim().Length > 0)
            {
                var between = tableHtml[last..m.Index];
                cuts.Add((last, m.Index));
                // The text draws in the typography it inherits where the parser puts it,
                // which the row it was authored in states (measured: the request form's
                // line is Arial 10, its row's own declaration, not the flow's UA serif).
                // the cell markup that separated two stretches is a word boundary
                if (fostered.Length > 0) fostered.Append(' ');
                fostered.Append(rowStyle.Length > 0
                    ? "<span style=\"" + rowStyle + "\">" + between + "</span>"
                    : between);
            }
            switch (tag)
            {
                case "table": inRow = false; inCell = false; break;
                case "tr":
                    inRow = !close;
                    inCell = false;
                    rowStyle = close ? "" : DivStyleOf(tableHtml[m.Index..(m.Index + m.Length)]);
                    break;
                case "td":
                case "th": inCell = !close; break;
                default: inCell = false; break;
            }
            last = m.Index + m.Length;
        }
        for (var i = cuts.Count - 1; i >= 0; i--)
            tableHtml = tableHtml[..cuts[i].start] + tableHtml[cuts[i].end..];
        return fostered.ToString();
    }

    /// <summary>An HTML comment, whose content is never markup.</summary>
    private static readonly Regex HtmlCommentRx = new Regex(@"<!--[\s\S]*?-->", RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>The tags the foster scan walks: table structure only.</summary>
    private static readonly Regex FosterScanRx = new Regex(
        @"<(?<close>/?)(?<tag>table|thead|tbody|tfoot|tr|td|th)\b[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>The text a stretch of markup would DRAW: tags removed, entities resolved.</summary>
    private static string FosterVisibleText(string html)
        => DecodeEntities(SafeRegex.Replace(html, "<[^>]*>", " ")).Replace(' ', ' ');
}
