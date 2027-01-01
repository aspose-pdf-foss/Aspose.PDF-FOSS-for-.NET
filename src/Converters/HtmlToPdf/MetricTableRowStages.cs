using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The row's own style attribute sets its height, background and rules.</summary>
    private static void ApplyMetricRowStyleAttribute(MetricTableState mt, Token tok)
    {
        if (tok.Attributes is { } tra && tra.TryGetValue("style", out var trst))
        {
            // per-row inline styles (the official-letter dialect
            // sizes and paces every row this way)
            var fsm = SafeRegex.Match(trst, @"font-size\s*:\s*([^;]+)", RegexOptions.IgnoreCase);
            if (fsm.Success && TryParseCssFontSize(fsm.Groups[1].Value.Trim()) is { } trfs)
                mt.mps.rowFs = trfs;
            // …and its face and weight, which its cells inherit the same way its size does
            // (measured: a row declaring Arial 10 draws its cells in Arial 10 and pitches them
            // on that face's line box, where the flow default gave the serif at 13.5).
            var ffm = SafeRegex.Match(trst, @"(?<![-\w])font-family\s*:\s*([^;]+)", RegexOptions.IgnoreCase);
            // (a face the HTML engine does not resolve draws the UA serif in a UA row - not the
            // table's own face: the cheque's `MICR Plain` row draws Times inside its Arial table)
            if (ffm.Success && FirstFontFamily(ffm.Groups[1].Value) is { Length: > 0 } trFam)
                mt.mps.rowFace = !mt.stdSerif || SourceEngineFaces.Contains(trFam) ? CanonicalStandardFaceName(trFam) : UaSerifFaceName;
            if (SafeRegex.IsMatch(trst, @"(?<![-\w])font-weight\s*:\s*bold", RegexOptions.IgnoreCase))
                mt.mps.rowBold = true;
            // A declared FACE is what re-pitches the row: it changes the line box the cells
            // measure on. A size alone rides the table's own base line, as it always has.
            // (…and in the UA grid a size alone re-pitches it too - measured: the 14 px returns
            // rows band 12 + 6 = 18, where the table's 12 pt strut gave 19.5)
            mt.mps.rowInlineTypo = ffm.Success || (mt.stdSerif && fsm.Success);
            var ham = SafeRegex.Match(trst, @"text-align\s*:\s*(left|center|right)", RegexOptions.IgnoreCase);
            if (ham.Success)
                mt.mps.rowAlign = ham.Groups[1].Value.ToLowerInvariant() switch
                {
                    "right" => HorizontalAlignment.Right,
                    "center" => HorizontalAlignment.Center,
                    _ => HorizontalAlignment.Left,
                };
            var hm2 = SafeRegex.Match(trst, @"height\s*:\s*([\d.]+)\s*px", RegexOptions.IgnoreCase);
            if (hm2.Success) mt.mps.pendingRowH = DtpNum(hm2.Groups[1].Value) * PxPt;
            // (…and a UA row's height in POINTS - the Words export's `height:112.5pt` - bands it the
            // same way: probed on the Words letter, the address grid's second row stands 112.5)
            else if (mt.stdSerif
                && SafeRegex.Match(trst, @"(?<![-\w])height\s*:\s*([\d.]+\s*(?:pt|in|cm|mm))", RegexOptions.IgnoreCase) is { Success: true } hmPt
                && TryParseLength(hmPt.Groups[1].Value.Replace(" ", "")) is { } trPt && trPt > mt.mps.pendingRowH)
                mt.mps.pendingRowH = trPt;
            // …and a row's inline colour is its cells' ink, as its class's would be (the
            // worksheet's `color: rgb(46, 0, 0)` section rows).
            var trFore = SafeRegex.Match(trst, @"(?<![-\w])color\s*:\s*([^;]+)", RegexOptions.IgnoreCase);
            if (trFore.Success && ParseCssColor(trFore.Groups[1].Value.Trim()) is { } trFc) mt.mps.rowFore = trFc;
            // …and a row's inline background tints it like its class's would.
            var bgm = SafeRegex.Match(trst, @"background(?:-color)?\s*:\s*([^;]+)", RegexOptions.IgnoreCase);
            if (bgm.Success && ParseCssColor(bgm.Groups[1].Value.Trim()) is { } trBg) mt.mps.rowBg = trBg;
        }
    }

    /// <summary>A sheet rule that addresses the open row by its position (`tr:nth-child(odd) { background-color }`)
    /// tints it and aligns its cells, as the row's own class would.</summary>
    private static void ApplyMetricRowPositionRules(MetricTableState mt)
    {
        if (!mt.stdSerif && mt.ruledClass is null) return;
        foreach (var rule in PositionRules(mt, "tr", mt.mps.rowOrdinal))
        {
            var probe = new MetricCell();
            ApplyCellClassBag(mt.mps, mt.stdSerif, probe, rule);
            if (probe.Bg is { } bg) mt.mps.rowBg = bg;
            if (rule.ContainsKey("text-align")) mt.mps.rowAlign = probe.Align;
        }
    }

    /// <summary>The sheet's bare `table` rule sizes and places a grid that states no width of its own: a percent
    /// width is its share of the body's width, and `auto` side margins centre the box.</summary>
    private static void ReadMetricTableSheetBox(MetricTableState mt)
    {
        // (the sheet's cell rule pads a bare grid's cells as it pads a grid with attributes: Chrome, `td { padding: 4px }`)
        if (mt.stdSerif && SheetCellPaddingPt(mt.css) is > 0 and var sheetPad 
            && !(SheetTdPaddingAlone(mt.css) && SafeRegex.IsMatch(mt.tableHtml, @"<th\b", RegexOptions.IgnoreCase)))
        {
            mt.p = sheetPad;
            mt.mps.cellPadFromSheet = !CellsStateInlineHeights(mt.tableHtml);
        }
        if (!mt.stdSerif || !mt.css.TryGetValue("table", out var rule)) return;
        // (…and its font-family faces every cell no closer rule faces, as the table's inline face does: Chrome draws a
        //  `table { font-family: Arial, Helvetica, sans-serif }` grid under a Georgia body in Arial)
        if (mt.mps.tableClassFace is null && rule.TryGetValue("font-family", out var family)
            && FirstFontFamily(StripImportant(family)) is { Length: > 0 } face && SourceEngineFaces.Contains(face))
            mt.mps.tableClassFace = face;
        if (mt.tableWpt <= 0 && mt.tablePct <= 0 && rule.TryGetValue("width", out var width)
            && SafeRegex.Match(width, @"^\s*(\d+(?:\.\d+)?)\s*%\s*$") is { Success: true } pct
            && DtpNum(pct.Groups[1].Value) is > 0 and <= 100)
            mt.tablePct = DtpNum(pct.Groups[1].Value);
        var left = rule.TryGetValue("margin-left", out var ml) ? ml.Trim() : null;
        var right = rule.TryGetValue("margin-right", out var mr) ? mr.Trim() : null;
        if (rule.TryGetValue("margin", out var margin) && CssSideValues(margin.Trim()) is { } sides)
        {
            left ??= sides[3];
            right ??= sides[1];
        }
        mt.sheetCentred = string.Equals(left, "auto", StringComparison.OrdinalIgnoreCase)
            && string.Equals(right, "auto", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A collapsed sheet grid's row rule (`table tr { height: 20pt }`, `table tbody tr { border-bottom-width:
    /// 1pt; border-bottom-style: solid }`): the height floors the row's band, and the bottom border - a row's own
    /// border is drawn only where the borders collapse - rules every cell of the row.</summary>
    private static void ApplyMetricRowSheetRule(MetricTableState mt)
    {
        mt.mps.rowRuleBottomW = 0;
        mt.mps.rowRuleBottomCol = null;
        if (!mt.stdSerif || !mt.mps.sheetSpacingZero) return;
        var (heightPt, bottomW, bottomCol) = mt.mps.sheetRowRules[mt.mps.curSection] ??= ReadSheetRowRule(mt.css, SectionTags[mt.mps.curSection]);
        if (heightPt > mt.mps.pendingRowH)
        {
            mt.mps.pendingRowH = heightPt;
            mt.mps.sheetRowHeightBand = true;
        }
        mt.mps.rowRuleBottomW = bottomW;
        mt.mps.rowRuleBottomCol = bottomCol;
    }

    private static readonly string[] SectionTags = { "thead", "tbody", "tfoot" };

    /// <summary>The height and the bottom border the sheet's row rule states (`tr`, `table tr` over it, then the rules of the
    /// row's own section, `thead tr` and `table thead tr`); zeros where it states none.</summary>
    private static (double HeightPt, double BottomW, Color? BottomCol) ReadSheetRowRule(IReadOnlyDictionary<string, Dictionary<string, string>> css, string section)
    {
        var rule = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { "tr", "table tr", section + " tr", "table " + section + " tr" })
            if (css.TryGetValue(key, out var found))
                foreach (var kv in found) rule[kv.Key] = kv.Value;
        var heightPt = rule.TryGetValue("height", out var height) && TryParseLength(height.Trim()) is { } h && h > 0 ? h : 0;
        var borders = new StringBuilder();
        foreach (var kv in rule.Where(kv => kv.Key.StartsWith("border-bottom", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("border", StringComparison.OrdinalIgnoreCase)))
            borders.Append(kv.Key).Append(':').Append(kv.Value).Append(';');
        if (borders.Length == 0) return (heightPt, 0, null);
        var bottom = CssBorderSides(borders.ToString())[2];
        return bottom.W > 0 ? (heightPt, bottom.W, bottom.Col) : (heightPt, 0, null);
    }

    /// <summary>The sheet takes the last row's bottom rule away (`tr:last-child { border-bottom: none }`).</summary>
    private static void DropLastRowRule(MetricTableState mt)
    {
        if (!mt.stdSerif || mt.rows.Count == 0 || !mt.css.TryGetValue("tr:last-child", out var rule)) return;
        if (!(rule.TryGetValue("border-bottom", out var v) || rule.TryGetValue("border-bottom-style", out v) || rule.TryGetValue("border", out v))) return;
        if (!SafeRegex.IsMatch(v, @"^\s*(none|hidden|0\w*)\b", RegexOptions.IgnoreCase)) return;
        foreach (var cell in mt.rows[^1]) cell.BorderBottomW = 0;
    }
}
