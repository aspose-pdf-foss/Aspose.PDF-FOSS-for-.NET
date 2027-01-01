namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    private static readonly string[] RuledCellSides = { "border-left", "border-right", "border-top", "border-bottom" };

    /// <summary>On the metric flow a grid takes its own class's frame and cell rules when that class states both: a border
    /// round the table and one on a side of its cells (`.options { border: 1px solid } .options td { border-right: 1px
    /// solid }`). Under a sheet that closes the cell spacing up the rules run unbroken from row to row.</summary>
    private static void ReadClassRuledGrid(MetricTableState mt)
    {
        if (mt.stdSerif || mt.mps.collapsedGrid || mt.mps.bordered) return;
        foreach (var name in mt.mps.tableClassNames)
        {
            if (!mt.css.TryGetValue("." + name, out var own) || !own.TryGetValue("border", out var border)
                || TryParseBorderShorthand("border:" + StripImportant(border), "border") is not (> 0 and var width, var colour)
                || BorderStyleKeywordOf(border) is null or "none" or "hidden"
                || ScopedRule(mt.css, name, "td") is not { } cellRule || !RuledCellSides.Any(cellRule.ContainsKey)) continue;
            mt.ruledClass = name;
            mt.ruledFrameW = width;
            mt.ruledFrameColor = colour ?? Color.Black;
            if (mt.tableWpt <= 0 && mt.tablePct <= 0 && own.TryGetValue("width", out var share))
                mt.tablePct = PercentFraction(StripImportant(share)) * 100;
            if (mt.css.TryGetValue("table", out var sheetTable)
                && (sheetTable.TryGetValue("border-spacing", out var spacing) && IsZeroLength(spacing.Trim())
                    || sheetTable.TryGetValue("border-collapse", out var collapse) && collapse.Trim().Equals("collapse", StringComparison.OrdinalIgnoreCase)))
                mt.s = 0;
            return;
        }
    }

    /// <summary>A cell of a class-ruled grid takes the borders, the fill and the ink its class's cell rule states.</summary>
    private static void ApplyClassRuledCell(MetricTableState mt, MetricCell cell, string tag)
    {
        if (mt.ruledClass is not { } name || ScopedRule(mt.css, name, tag) is not { } rule) return;
        ApplyCellClassBag(mt.mps, mt.stdSerif, cell, rule
            .Where(d => d.Key.ToLowerInvariant() is "background" or "background-color" or "color" || RuledCellSides.Contains(d.Key.ToLowerInvariant()))
            .ToDictionary(d => d.Key, d => d.Value, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The frame of a class-ruled grid is drawn by the cells on its edges, so that it follows the rows over a
    /// page break.</summary>
    private static void FrameClassRuledGrid(MetricTableState mt)
    {
        if (mt.ruledClass is null || mt.rows.Count == 0) return;
        foreach (var row in mt.rows.Where(row => row.Count > 0))
        {
            row[0].BorderLeftW = mt.ruledFrameW; row[0].BorderLeftCol = mt.ruledFrameColor;
            row[^1].BorderRightW = mt.ruledFrameW; row[^1].BorderRightCol = mt.ruledFrameColor;
        }
        foreach (var cell in mt.rows[0]) { cell.BorderTopW = mt.ruledFrameW; cell.BorderTopCol = mt.ruledFrameColor; }
        foreach (var cell in mt.rows[^1]) { cell.BorderBottomW = mt.ruledFrameW; cell.BorderBottomCol = mt.ruledFrameColor; }
    }
}
