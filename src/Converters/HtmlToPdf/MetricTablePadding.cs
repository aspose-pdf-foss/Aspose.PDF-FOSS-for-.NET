using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The padding a STYLESHEET rule gives the cells themselves (`th, td { padding:
    /// 15px }`), in points, or −1 when no such rule exists. A declaration outranks a
    /// presentational hint, so this beats the table's own <c>cellpadding</c> attribute
    /// (probed: a `cellpadding="30"` table whose sheet pads its cells 15px lays its first
    /// column at the 15px inset, not the 30px one).</summary>
    private static double SheetCellPaddingPt(IReadOnlyDictionary<string, Dictionary<string, string>> css)
    {
        // (the td rule: a rule for the head cells alone pads the head cells, each by the cascade)
        foreach (var cell in new[] { "td" })
            if (css.TryGetValue(cell, out var rule)
                && rule.TryGetValue("padding", out var pad)
                && SafeRegex.Match(pad, @"^\s*([\d.]+)\s*(px|pt|(?<=^\s*0))\s*$", RegexOptions.IgnoreCase) is { Success: true } m
                && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var v))
                return m.Groups[2].Value.Equals("px", StringComparison.OrdinalIgnoreCase) ? v * PxPt : v;
        return -1;
    }

    /// <summary>Metric table open: the cells' own per-side padding read from the CSS 1-4 value grammar.</summary>
    private static void ReadMetricCellPadding(MetricTableState mt)
    {
        // Per-side cell padding on the cells: the CSS 1-4
        // value grammar in px/pt/cm (top and left matter here).
        var wtp = SafeRegex.Match(mt.tableHtml,
            @"<td[^>]*style\s*=\s*[""'][^""']*padding:\s*((?:[\d.]+(?:px|pt|cm)\s*){1,4})",
            RegexOptions.IgnoreCase);
        if (wtp.Success)
        {
            double PadLen(string v)
            {
                var pm2 = SafeRegex.Match(v, @"([\d.]+)(px|pt|cm)",
                    RegexOptions.IgnoreCase);
                var n = double.Parse(pm2.Groups[1].Value,
                    System.Globalization.CultureInfo.InvariantCulture);
                return pm2.Groups[2].Value.ToLowerInvariant() switch
                {
                    "px" => n * PxPt,
                    "cm" => n * 72.0 / 2.54,
                    _ => n,
                };
            }
            var padVals = SafeRegex.Matches(wtp.Groups[1].Value,
                @"[\d.]+(?:px|pt|cm)", RegexOptions.IgnoreCase);
            if (padVals.Count > 0)
            {
                mt.mps.wtPadV = PadLen(padVals[0].Value);
                // CSS: 1 value = all; 2/3 = [T, LR(,B)]; 4 = T R B L
                // (kept aside: the cellpadding ATTRIBUTE parse
                // below must not override the cells' own style)
                mt.mps.wtPadH = PadLen(padVals[Math.Min(
                    padVals.Count switch { 4 => 3, 1 => 0, _ => 1 },
                    padVals.Count - 1)].Value);
                // …and the BOTTOM value: the email grid's
                // `0.75pt 4.55pt 0cm` pads the top only.
                mt.mps.wtPadB = PadLen(padVals[
                    padVals.Count >= 3 ? 2 : 0].Value);
            }
        }
    }

    private static readonly string[] PaddingSideNames = { "padding-top", "padding-right", "padding-bottom", "padding-left" };
    private const int PaddingTop = 0, PaddingRight = 1, PaddingBottom = 2, PaddingLeft = 3;
    private const double PaddingSamePt = 0.005;

    /// <summary>Gives a cell the padding the sheet's cascade states for it: every rule whose selector reaches the
    /// cell - by its tag, its classes or id, its row's or its table's, or a scope the table stands in - is read, the
    /// most specific and then the latest deciding each side, the shorthand in any of its one to four values and the
    /// longhands, in any CSS length. A side the cell already holds at that value is left as it is.</summary>
    private static void ApplySheetCellPadding(MetricTableState mt, MetricCell cell, string tag, Token tok)
    {
        if (!mt.paddingRulesRead)
        {
            mt.paddingRulesRead = true;
            mt.paddingRules = SheetPaddingRules(mt.sheet);
        }
        if (mt.paddingRules is null) return;
        if (SheetPaddingSidesPt(mt.paddingRules.Value, mt.mps.hostTableClassNames.Concat(mt.mps.hostBlockClasses ?? Array.Empty<string>()),
                mt.mps.tableElem ?? new CssElem { Tag = "table" }, mt.mps.rowElem, ChainTokElem(tag, tok.Attributes), cell.FontSize ?? mt.mps.fontSize) is not { } sides) return;
        var p = mt.p;
        if (sides[PaddingLeft] is { } left && Math.Abs(left - (cell.PadLeft >= 0 ? cell.PadLeft : p)) > PaddingSamePt) cell.PadLeft = left;
        if (sides[PaddingRight] is { } right && Math.Abs(right - (cell.PadRight >= 0 ? cell.PadRight : p)) > PaddingSamePt) cell.PadRight = right;
        // (the block sides are held as what they add to the table's own cell padding)
        // (a top or bottom the cell's own readers already took from this declaration stands as they took it: the
        // line box those rows are paced on was measured together with it)
        // (…but a grid on the browser's box model - its cells inheriting their line - pads each side by the sheet's
        //  padding alone, which replaces the table's own: `td { padding: 4px 8px }` rows stand 4px over and under
        //  their text, where they stood 5)
        var boxModel = mt.mps.cellLineInherited;
        if (sides[PaddingTop] is { } top && (boxModel || (Math.Abs(top - cell.PadTopPt) > PaddingSamePt && Math.Abs(top - (p + cell.PadTopPt)) > PaddingSamePt)))
            cell.PadTopPt = Math.Max(0, top - p);
        if (sides[PaddingBottom] is { } bottom && (boxModel || (Math.Abs(bottom - cell.PadBottomPt) > PaddingSamePt && Math.Abs(bottom - (p + cell.PadBottomPt)) > PaddingSamePt)))
            cell.PadBottomPt = Math.Max(0, bottom - p);
    }

    /// <summary>The padding rules of a parsed sheet as it was written (see <see cref="KeptSheetRules"/>) and the
    /// page's body element, the first element every chain hangs from; null when the sheet states no padding.</summary>
    private static (List<CssChainRule> Rules, CssElem Body)? SheetPaddingRules(IReadOnlyDictionary<string, Dictionary<string, string>>? css)
        => css is Dictionary<string, Dictionary<string, string>> sheet && KeptRulesTable.TryGetValue(sheet, out var kept) && kept.Paddings.Count > 0
            ? (kept.Paddings, kept.Body) : null;

    /// <summary>The four sides (top, right, bottom, left) the matching rules give a cell, in points; a side no rule
    /// states, or states in a unit of no fixed length, is null. Null when no rule reaches the cell. The cell stands
    /// under its row, its table and the scopes the table stands in (a class name, or an id written `#id`).</summary>
    private static double?[]? SheetPaddingSidesPt((List<CssChainRule> Rules, CssElem Body) sheet, IEnumerable<string> scopes, CssElem table, CssElem? row, CssElem cell, double emPt)
    {
        var rules = sheet.Rules;
        var chain = new List<CssElem> { sheet.Body };
        foreach (var scope in scopes)
            chain.Add(scope.StartsWith('#') ? new CssElem { Tag = "div", Id = scope[1..] } : new CssElem { Tag = "div", Classes = new[] { scope } });
        chain.Add(table);
        // (a selector's plain rows and sections are folded away, so the cell is tried under its table too)
        var underTable = new List<CssElem>(chain) { cell };
        chain.Add(row ?? new CssElem { Tag = "tr" });
        chain.Add(cell);
        var hit = rules.Where(r => MatchChainAt(r.Segs, r.Segs.Count - 1, chain, chain.Count - 1)
            || MatchChainAt(r.Segs, r.Segs.Count - 1, underTable, underTable.Count - 1)).ToList();
        if (hit.Count == 0) return null;
        hit.Sort((a, b) => a.Spec != b.Spec ? a.Spec.CompareTo(b.Spec) : a.Order.CompareTo(b.Order));
        var sides = new double?[PaddingSideNames.Length];
        foreach (var rule in hit)
        {
            if (rule.Decls.TryGetValue("padding", out var shorthand) && PaddingShorthandPt(shorthand, emPt) is { } all)
                all.CopyTo(sides, 0);
            for (var side = 0; side < PaddingSideNames.Length; side++)
                if (rule.Decls.TryGetValue(PaddingSideNames[side], out var longhand) && PaddingLengthPt(longhand, emPt) is { } own)
                    sides[side] = own;
        }
        return sides;
    }

    /// <summary>A table tag as the sheet's selectors see it - its id and classes - and the scopes handed down to it.</summary>
    private static (CssElem Table, string[] Scopes) TableTagElem(string tagText)
    {
        string? Attr(string name)
            => SafeRegex.Match(tagText, @"\s" + name + @"\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase) is { Success: true } m
                ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) : null;
        var table = new CssElem { Tag = "table" };
        if (Attr("id") is { } id && id.Trim().Length > 0) table.Id = id.Trim();
        if (Attr("class") is { } classes && classes.Trim().Length > 0) table.Classes = classes.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return (table, Attr(HostTableClassesAttr) is { } scopes ? DecodeHostScopes(scopes) : Array.Empty<string>());
    }

    /// <summary>The padding the sheet's cascade states for a cell of the laid-out table (see the metric grid's
    /// <see cref="ApplySheetCellPadding"/>): its side paddings where the cell has none yet, and its block paddings
    /// where they are larger than what it holds.</summary>
    private static void ApplySheetCellPadding(CellOpenState co)
    {
        var ps = co.ps;
        if (!ps.paddingRulesRead)
        {
            ps.paddingRulesRead = true;
            ps.paddingRules = SheetPaddingRules(co.docCss ?? co.css);
        }
        if (ps.paddingRules is null || ps.padTableElem is null) return;
        var emPt = ps.cellClassPt > 0 ? ps.cellClassPt : co.cellFontSize;
        if (SheetPaddingSidesPt(ps.paddingRules.Value, ps.padHostScopes, ps.padTableElem, ps.padRowElem, ChainTokElem(co.tag.ToLowerInvariant(), co.tok.Attributes), emPt) is not { } sides) return;
        // The table's own padding already stands on each side of the cell (it is read off the same sheet), so the
        // cell is charged what its rule states beyond it - beside a chain's base the cell's padding replaces it.
        var stated = (Left: sides[PaddingLeft] ?? co.padSide, Right: sides[PaddingRight] ?? co.padSide);
        var given = co.chainBase is null ? co.padSide : 0;
        var left = Math.Max(0, stated.Left - given);
        var right = Math.Max(0, stated.Right - given);
        var asTheTable = Math.Abs(stated.Left - co.padSide) + Math.Abs(stated.Right - co.padSide) <= PaddingSamePt;
        if (ps.cellCssPadPt <= 0 && !asTheTable && left + right > 0) { ps.cellCssPadPt = left + right; ps.cellPadLeftPt = left; }
        if (sides[PaddingTop] is { } top) ps.cellChainPadTopPt = Math.Max(ps.cellChainPadTopPt, top);
        if (sides[PaddingBottom] is { } bottom) ps.cellChainPadBotPt = Math.Max(ps.cellChainPadBotPt, bottom);
    }

    /// <summary>A padding shorthand's four sides (top, right, bottom, left) by CSS's one to four value grammar; null
    /// when a value is no fixed length.</summary>
    private static double?[]? PaddingShorthandPt(string value, double emPt)
    {
        var parts = StripImportant(value).Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 4) return null;
        var lengths = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (PaddingLengthPt(parts[i], emPt) is not { } pt) return null;
            lengths[i] = pt;
        }
        var right = lengths.Length >= 2 ? lengths[1] : lengths[0];
        return new double?[] { lengths[0], right, lengths.Length >= 3 ? lengths[2] : lengths[0], lengths.Length == 4 ? lengths[3] : right };
    }

    /// <summary>A padding length in points: a bare zero, or a number in px, pt, em, rem, in, cm or mm; null for a
    /// percentage, a negative or anything else.</summary>
    private static double? PaddingLengthPt(string value, double emPt)
    {
        var m = SafeRegex.Match(StripImportant(value).Trim(), @"^(\d+(?:\.\d+)?|\.\d+)\s*(px|pt|em|rem|in|cm|mm)?$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var n = DtpNum(m.Groups[1].Value);
        if (m.Groups[2].Length == 0) return n == 0 ? 0 : null;
        return m.Groups[2].Value.ToLowerInvariant() switch
        {
            "em" => n * emPt,
            "rem" => n * CssRootFontPt,
            "px" => n * PxPt,
            "pt" => n,
            _ => TryParseLength(m.Value),
        };
    }
}
