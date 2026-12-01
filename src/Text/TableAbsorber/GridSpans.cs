namespace Aspose.Pdf.Text;

public sealed partial class TableAbsorber
{
    // The cells drawn across several columns of the grid, and the grids nested in a grid.

    /// <summary>A column rule missing from an unruled row's band marks a cell drawn
    /// across the columns when the rule runs through at least this share of the
    /// grid's height; a rule drawn only here and there (a header's separators, axis
    /// ticks) leaves the unruled rows it misses as they are.</summary>
    private const double SpanRuleShare = 0.5;

    /// <summary>A rule is drawn along a cell's side when it covers this share of it.</summary>
    private const double SideCoverShare = 0.5;

    /// <summary>The cells of one grid row as column ranges: neighbouring positions
    /// with no column rule through the row's band between them are one cell when
    /// the row draws column rules of its own, or when that rule runs through most
    /// of the grid elsewhere.</summary>
    private static List<(int cFrom, int cTo)> RowCellSpans(TableComponentBuildState bt, int r)
    {
        var spans = new List<(int cFrom, int cTo)>();
        foreach (var c in bt.colsInRow)
        {
            if (spans.Count > 0 && spans[^1].cTo == c - 1
                && !bt.consumed.Contains((r, c)) && !bt.consumed.Contains((r, c - 1))
                && SpansColumnRule(bt, bt.colBounds[c]))
                spans[^1] = (spans[^1].cFrom, c);
            else
                spans.Add((c, c));
        }
        return spans;
    }

    /// <summary>Whether the column rule at <paramref name="x"/> is absent from the
    /// current row band, which then joins the columns either side of it: a row that
    /// draws column rules of its own is divided by those alone (the rows of a form
    /// ruled under one set of columns, a header block ruled under another), and an
    /// unruled row only where the rule is drawn through most of the grid's height.</summary>
    private static bool SpansColumnRule(TableComponentBuildState bt, double x)
    {
        if (bt.vEdges is null) return false;
        var gridBot = bt.rowBounds[bt.rowIndices[0]];
        var gridTop = bt.rowBounds[bt.rowIndices[^1] + 1];
        double drawn = 0;
        foreach (var ve in bt.vEdges)
        {
            if (Math.Abs(ve.X - x) > EdgeTol) continue;
            if (Math.Min(ve.Y2, bt.yTop) - Math.Max(ve.Y1, bt.yBot) >= (bt.yTop - bt.yBot) * SideCoverShare) return false;
            drawn += Math.Max(0, Math.Min(ve.Y2, gridTop) - Math.Max(ve.Y1, gridBot));
        }
        return bt.rowRuled || drawn >= (gridTop - gridBot) * SpanRuleShare;
    }

    // A grid of its own rules standing inside a bigger lattice.

    /// <summary>The box a table's rules enclose: left, bottom, right, top.</summary>
    private readonly record struct RuleBox(double Left, double Bottom, double Right, double Top)
    {
        /// <summary>Whether the box stands between the two heights of a row band.</summary>
        public bool InBand(double yBot, double yTop) => Bottom >= yBot - EdgeTol && Top <= yTop + EdgeTol;
    }

    /// <summary>A rectangular sub-lattice nested in a component - row rules of one span shorter than the
    /// component's, column rules covering them, the whole standing inside the component's box and sharing
    /// at most its border rules, nothing else of the component crossing it (a parts table drawn in the
    /// corner of a sheet frame, on the frame's own bottom and right lines) - is a table of its own.
    /// Returns the nested grids' rules, clipped to their boxes, and withholds the rules that are theirs
    /// alone from the component.</summary>
    private static List<(List<HEdge> H, List<VEdge> V, RuleBox Box)> SplitNestedGrids(List<HEdge> compH, List<VEdge> compV)
    {
        var nested = new List<(List<HEdge> H, List<VEdge> V, RuleBox Box)>();
        if (compH.Count < 3 || compV.Count < 3) return nested;
        var compLeft = Math.Min(compH.Min(e => e.X1), compV.Min(e => e.X));
        var compRight = Math.Max(compH.Max(e => e.X2), compV.Max(e => e.X));
        var compBottom = Math.Min(compV.Min(e => e.Y1), compH.Min(e => e.Y));
        var compTop = Math.Max(compV.Max(e => e.Y2), compH.Max(e => e.Y));
        var compWidth = compRight - compLeft;
        var compHeight = compTop - compBottom;
        // the row rules by their span, shorter than the component's own
        foreach (var group in compH.Where(e => e.X2 - e.X1 < compWidth - 2 * EdgeTol)
                     .GroupBy(e => (Math.Round(e.X1 / EdgeTol), Math.Round(e.X2 / EdgeTol))))
        {
            var rows = group.OrderBy(e => e.Y).ToList();
            if (rows.Count < 2) continue;
            var left = rows.Average(e => e.X1);
            var right = rows.Average(e => e.X2);
            var rowsBottom = rows[0].Y;
            var rowsTop = rows[^1].Y;
            // the column rules covering the row rules: the grid's own (short) ones and the component's
            // border rules they stand on
            var columns = compV.Where(e => e.X >= left - EdgeTol && e.X <= right + EdgeTol
                                           && e.Y1 <= rowsBottom + EdgeTol && e.Y2 >= rowsTop - EdgeTol).ToList();
            var own = columns.Where(e => e.Y2 - e.Y1 < compHeight - 2 * EdgeTol).ToList();
            if (own.Count == 0 || columns.Count < 3) continue;
            if (!columns.Any(e => Math.Abs(e.X - left) <= EdgeTol) || !columns.Any(e => Math.Abs(e.X - right) <= EdgeTol)) continue;
            var bottom = own.Min(e => e.Y1);
            var top = own.Max(e => e.Y2);
            var box = new RuleBox(left, bottom, right, top);
            // inside the component in both directions - not the component's own grid
            if (box.Right - box.Left >= compWidth - 2 * EdgeTol || box.Top - box.Bottom >= compHeight - 2 * EdgeTol) continue;
            // the row rules closing the box: the group's, and a border rule of the component along its bottom or top
            var hRules = compH.Where(e => (rows.Contains(e) || Math.Abs(e.Y - box.Bottom) <= EdgeTol || Math.Abs(e.Y - box.Top) <= EdgeTol)
                                          && Math.Min(e.X2, box.Right) - Math.Max(e.X1, box.Left) >= (box.Right - box.Left) * SideCoverShare)
                .Select(e => e with { X1 = Math.Max(e.X1, box.Left), X2 = Math.Min(e.X2, box.Right) }).ToList();
            if (hRules.Select(e => e.Y).Distinct().Count() < 3) continue;
            if (!CleanInside(compH, compV, hRules, columns, box)) continue;
            var vRules = columns.Select(e => e with { Y1 = Math.Max(e.Y1, box.Bottom), Y2 = Math.Min(e.Y2, box.Top) }).ToList();
            nested.Add((hRules, vRules, box));
            // the grid's own rules leave the component; the border rules it shares stay
            compH.RemoveAll(e => rows.Contains(e));
            compV.RemoveAll(e => own.Contains(e));
        }
        return nested;
    }

    /// <summary>Whether nothing of the component but the grid's own rules runs through the box: a rule
    /// crossing the interior for half the box's extent belongs to a grid the box is part of, not to one
    /// nested in it (a crop mark's stub does not count).</summary>
    private static bool CleanInside(List<HEdge> compH, List<VEdge> compV, List<HEdge> gridH, List<VEdge> gridV, RuleBox box)
    {
        var crossingRow = compH.Any(e => !gridH.Any(g => Math.Abs(g.Y - e.Y) <= EdgeTol)
            && e.Y > box.Bottom + EdgeTol && e.Y < box.Top - EdgeTol
            && Math.Min(e.X2, box.Right) - Math.Max(e.X1, box.Left) >= (box.Right - box.Left) * SideCoverShare);
        var crossingColumn = compV.Any(e => !gridV.Any(g => Math.Abs(g.X - e.X) <= EdgeTol)
            && e.X > box.Left + EdgeTol && e.X < box.Right - EdgeTol
            && Math.Min(e.Y2, box.Top) - Math.Max(e.Y1, box.Bottom) >= (box.Top - box.Bottom) * SideCoverShare);
        return !crossingRow && !crossingColumn;
    }
}
