using System.Text;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The border declarations a cell's sheet rules (tag, class, tag.class, id) and style attribute give
    /// it, in cascade order; empty when none.</summary>
    private static string CellBorderDecls(IReadOnlyDictionary<string, Dictionary<string, string>>? css, string tag,
        Dictionary<string, string>? attrs)
    {
        var decls = new StringBuilder();
        if (css is not null)
            foreach (var sel in ControlSelectors(tag, attrs))
                if (css.TryGetValue(sel, out var rule))
                    foreach (var kv in rule.Where(kv => kv.Key.StartsWith("border", StringComparison.OrdinalIgnoreCase)
                                 && !kv.Key.Equals("border-collapse", StringComparison.OrdinalIgnoreCase)
                                 && !kv.Key.Equals("border-spacing", StringComparison.OrdinalIgnoreCase)))
                        decls.Append(kv.Key).Append(':').Append(kv.Value).Append(';');
        if (attrs is not null && attrs.TryGetValue("style", out var style) && !string.IsNullOrEmpty(style))
            decls.Append(style).Append(';');
        return decls.ToString();
    }

    /// <summary>A grid cell that no dialect gave a border takes its CSS border sides after the cascade, each side in
    /// its own width and colour (a width-less style is CSS medium).</summary>
    private static void ApplyCellCascadeBorders(CellOpenState co)
    {
        if (co.ps.cell is not { Border: null } cell) return;
        var decls = CellBorderDecls(co.css, co.tag, co.tok.Attributes);
        if (decls.Length == 0) return;
        var sides = CssBorderSides(decls);
        if (!sides.Any(sd => sd.W > 0)) return;
        var border = new BorderInfo(BorderSide.None, sides.Max(sd => sd.W), sides.First(sd => sd.W > 0).Col ?? Color.Black);
        GraphInfo Side(CssBorderSide sd) => new() { LineWidth = (float)sd.W, Color = sd.Col ?? Color.Black };
        if (sides[0].W > 0) border.Top = Side(sides[0]);
        if (sides[1].W > 0) border.Right = Side(sides[1]);
        if (sides[2].W > 0) border.Bottom = Side(sides[2]);
        if (sides[3].W > 0) border.Left = Side(sides[3]);
        cell.Border = border;
    }

    /// <summary>The cell's CSS border sides after the cascade - the sheet's tag, class, tag.class and id rules, then
    /// its style attribute, shorthands and longhands alike (a width-less style is CSS medium) - stroke the sides the
    /// per-side readers left bare. An attribute-bordered grid draws its own frame and keeps it.</summary>
    private static void ApplyMetricCellCascadeBorders(MetricTableState mt, MetricCell cell, string tag,
        Dictionary<string, string>? attrs)
    {
        if (mt.mps.bordered) return;
        var decls = PositionCellBorderDecls(mt, tag) + CellBorderDecls(mt.css, tag, attrs);
        if (decls.Length == 0) return;
        var sides = CssBorderSides(decls);
        if (cell.BorderTopW <= 0 && sides[0].W > 0) { cell.BorderTopW = sides[0].W; cell.BorderTopCol = sides[0].Col ?? cell.BorderTopCol; }
        if (cell.BorderRightW <= 0 && sides[1].W > 0) { cell.BorderRightW = sides[1].W; cell.BorderRightCol = sides[1].Col ?? cell.BorderRightCol; }
        if (cell.BorderBottomW <= 0 && sides[2].W > 0) { cell.BorderBottomW = sides[2].W; cell.BorderBottomCol = sides[2].Col ?? cell.BorderBottomCol; }
        if (cell.BorderLeftW <= 0 && sides[3].W > 0) { cell.BorderLeftW = sides[3].W; cell.BorderLeftCol = sides[3].Col ?? cell.BorderLeftCol; }
    }

    /// <summary>The border declarations of the sheet's position rules for the cell about to join the open row:
    /// `td:nth-child(odd) { border-right }`, `th:first-child { ... }` - the rule's tag, at the cell's place.</summary>
    private static string PositionCellBorderDecls(MetricTableState mt, string tag)
    {
        if (!mt.stdSerif || mt.mps.row is null) return "";
        var decls = new StringBuilder();
        foreach (var rule in PositionRules(mt, tag, mt.mps.row.Count + 1))
            foreach (var kv in rule.Where(kv => kv.Key.StartsWith("border", StringComparison.OrdinalIgnoreCase)))
                decls.Append(kv.Key).Append(':').Append(kv.Value).Append(';');
        return decls.ToString();
    }

    /// <summary>The sheet rules that address one tag by its position alone (`tr:nth-child(odd)`,
    /// `td:nth-child(2n+1)`, `th:first-child`) and name the given 1-based place.</summary>
    private static IEnumerable<Dictionary<string, string>> PositionRules(MetricTableState mt, string tag, int ordinal)
    {
        if (mt.mps.positionRules is null)
        {
            // (read once per table: most sheets hold none, and a grid asks at every row and cell)
            mt.mps.positionRules = new List<(string, CssNth, Dictionary<string, string>)>();
            foreach (var kv in mt.css)
            {
                var key = kv.Key.Trim();
                var colon = key.IndexOf(':');
                if (colon != 2 || key[..colon].ToLowerInvariant() is not ("tr" or "td" or "th")) continue;
                if (ParseStructuralPseudo(key[colon..]) is { } nth) mt.mps.positionRules.Add((key[..colon].ToLowerInvariant(), nth, kv.Value));
            }
        }
        foreach (var (ruleTag, nth, rule) in mt.mps.positionRules)
            if (ruleTag == tag && nth.Matches(ordinal)) yield return rule;
    }

    /// <summary>The sheet's bare `table` rule borders the BOX and no rule borders the cells: the border is a frame
    /// round the grid, as the tag's own inline border is. A collapsed grid, an attribute-bordered one and a sheet
    /// that rules its cells keep their own drawings.</summary>
    private static bool SheetFramesTableBox(MetricTableState mt, string tableTag)
    {
        if (!mt.stdSerif || !mt.css.TryGetValue("table", out var rule)) return false;
        if (!rule.ContainsKey("border") && !rule.ContainsKey("border-style")) return false;
        if (rule.TryGetValue("border-collapse", out var collapse) && collapse.Contains("collapse", StringComparison.OrdinalIgnoreCase)) return false;
        if (SafeRegex.IsMatch(tableTag, @"\sborder\s*=", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return false;
        foreach (var cellTag in new[] { "td", "th" })
            if (ElementRule(mt.css, cellTag) is { } cellRule && cellRule.ContainsKey("border"))
                return false;
        return true;
    }

    /// <summary>The table box's width: its frame, the spacings and every column's padded box.</summary>
    private static double MetricTableBoxWidth(MetricTableState mt)
    {
        var width = 2 * mt.frameW + (mt.nCols + 1) * mt.s;
        foreach (var w in mt.colW) width += w + 2 * mt.p;
        return width;
    }

    /// <summary>An `inset` or `outset` frame: four mitred sides, the top and left in one tone and the bottom and
    /// right in the other (an inset box is dark at the top-left). A browser shades the pair off the border colour -
    /// a third of the value range down and up, or two steps up from a colour too dark to darken.</summary>
    private static string BevelFramePath(double x, double y, double w, double h, double bw, Color colour, bool inset, System.Globalization.CultureInfo invc)
    {
        var v = Math.Max(colour.R, Math.Max(colour.G, colour.B)) / 255.0;
        Color Scale(Color c, double m) => Color.FromArgb((int)Math.Min(255, Math.Round(c.R * m)), (int)Math.Min(255, Math.Round(c.G * m)), (int)Math.Min(255, Math.Round(c.B * m)));
        Color Lighter(Color c)
        {
            var cv = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0;
            return cv <= 0 ? Color.FromArgb(BevelLightenedBlack, BevelLightenedBlack, BevelLightenedBlack) : Scale(c, Math.Min(1.0, cv + BevelValueStep) / cv);
        }
        var tooDark = v < BevelValueStep;
        var dark = tooDark ? Lighter(colour) : Scale(colour, (v - BevelValueStep) / v);
        var light = tooDark ? Lighter(Lighter(colour)) : Lighter(colour);
        var (topLeft, bottomRight) = inset ? (dark, light) : (light, dark);
        string Fill(Color c, params double[] p) => Compat.Format(invc,
            $"{c.R / 255.0:0.###} {c.G / 255.0:0.###} {c.B / 255.0:0.###} rg {p[0]:0.##} {p[1]:0.##} m {p[2]:0.##} {p[3]:0.##} l {p[4]:0.##} {p[5]:0.##} l {p[6]:0.##} {p[7]:0.##} l f\n");
        double x1 = x + w, y1 = y + h;
        return "q\n"
            + Fill(topLeft, x, y1, x1, y1, x1 - bw, y1 - bw, x + bw, y1 - bw)
            + Fill(topLeft, x, y, x, y1, x + bw, y1 - bw, x + bw, y + bw)
            + Fill(bottomRight, x, y, x1, y, x1 - bw, y + bw, x + bw, y + bw)
            + Fill(bottomRight, x1, y, x1, y1, x1 - bw, y1 - bw, x1 - bw, y + bw)
            + "Q\n";
    }

    private static readonly System.Text.RegularExpressions.Regex PositionalTablePartRx = new(
        @"^(?:(?:table|tbody|thead|tfoot|tr)\s+)*((?:tr|td|th):(?:nth-child\([^)]*\)|first-child|last-child))$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly System.Text.RegularExpressions.Regex ScopedCellPlaceRx = new(
        @"^([#.][\w-]+)\s+(?:(?:table|tbody|thead|tfoot|tr)\s+)*(td|th):(first-child|first-of-type|nth-child\([^)]*\)|nth-of-type\([^)]*\))$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The key a scoped cell-place rule is kept under: the scope, the cell tag and the place as a child
    /// position (`.info td:nth-child(2)`; a row's cells are of one type in the grids this reads).</summary>
    private static string ScopedCellPlaceKey(System.Text.RegularExpressions.Match place)
    {
        var position = SafeRegex.Replace(place.Groups[3].Value, @"\s+", "").ToLowerInvariant().Replace("first-of-type", "first-child").Replace("nth-of-type(", "nth-child(");
        return place.Groups[1].Value + " " + place.Groups[2].Value.ToLowerInvariant() + ":" + position;
    }

    /// <summary>The scoped rules that answer a cell's place in its row (1-based), in the sheet's order.</summary>
    private static IEnumerable<Dictionary<string, string>> ScopedCellPlaceRules(IReadOnlyDictionary<string, Dictionary<string, string>> css, string scope, string tag, int place)
    {
        var prefix = (scope.StartsWith('#') ? scope : "." + scope) + " " + tag + ":";
        foreach (var kv in css)
            if (kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && ParseStructuralPseudo(kv.Key[(prefix.Length - 1)..]) is { } nth && nth.Matches(place))
                yield return kv.Value;
    }

    // A browser's bevel shades: a third of the value range, and the grey it lightens pure black to.
    private const double BevelValueStep = 0.33;
    private const int BevelLightenedBlack = 84;
}
