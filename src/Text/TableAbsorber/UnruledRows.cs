namespace Aspose.Pdf.Text;

public sealed partial class TableAbsorber
{
    // Rows of a ruled table that draw no column rule of their own - a goods list
    // under a form's header block, ruled by its row lines alone - still carry the
    // column positions the rules elsewhere in the table set. Where the text of such
    // rows runs across one of those positions, the position is not a column of
    // theirs: the cells either side of it are one, and the columns the text keeps
    // apart are left to the text column pass.

    /// <summary>A copy of a piece of text drawn this close to the first, as a share of
    /// the piece's width across and of its height up, is its shadow.</summary>
    private const double ShadowOffsetShare = 0.2;

    /// <summary>In each run of rows that draw no column rule of their own, join the
    /// cells either side of a column position the text of those rows runs across.
    /// Returns the cells of the rows so opened.</summary>
    private static HashSet<AbsorbedCell> JoinColumnsTextRunsAcross(List<AbsorbedTable> tables, List<VEdge> vEdges,
        List<TextFragment> fragments)
    {
        var opened = new HashSet<AbsorbedCell>();
        var rules = vEdges.Where(v => !v.Hidden && !v.PaperStroke).ToList();
        for (var t = 0; t < tables.Count; t++)
        {
            var table = tables[t];
            if (table.Rect is not { } tr) continue;
            var rows = table.Rows.ToList();
            var changed = false;
            var r = 0;
            while (r < rows.Count)
            {
                if (DrawsColumnRule(rows[r], tr, rules)) { r++; continue; }
                var end = r;
                while (end + 1 < rows.Count && !DrawsColumnRule(rows[end + 1], tr, rules)) end++;
                changed |= JoinCrossedColumns(rows, r, end, fragments, opened);
                r = end + 1;
            }
            if (changed) tables[t] = new AbsorbedTable { Rows = rows, Rect = table.Rect, PageNum = table.PageNum };
        }
        return opened;
    }

    /// <summary>Whether a column rule inside the table runs through most of the row's band,
    /// in one stroke or in pieces drawn one above another.</summary>
    private static bool DrawsColumnRule(AbsorbedRow row, Rectangle table, List<VEdge> rules)
    {
        if (row.Rectangle is not { } rr) return true;
        var height = rr.URY - rr.LLY;
        var inside = rules.Where(v => v.X > table.LLX + EdgeTol && v.X < table.URX - EdgeTol
            && v.Y2 > rr.LLY && v.Y1 < rr.URY).ToList();
        return inside.Any(v => inside.Where(w => Math.Abs(w.X - v.X) <= CollinearToleranceX)
            .Sum(w => Math.Min(w.Y2, rr.URY) - Math.Max(w.Y1, rr.LLY)) >= height * SideCoverShare);
    }

    /// <summary>Join the cells of rows <paramref name="from"/> to <paramref name="to"/>
    /// either side of each column position a line of their text runs across.</summary>
    private static bool JoinCrossedColumns(List<AbsorbedRow> rows, int from, int to, List<TextFragment> fragments,
        HashSet<AbsorbedCell> opened)
    {
        var top = rows[from].Rectangle?.URY ?? double.MaxValue;
        var bottom = rows[to].Rectangle?.LLY ?? double.MinValue;
        var block = fragments.Where(f => !string.IsNullOrWhiteSpace(f.Text)
            && (f.Rectangle!.LLY + f.Rectangle.URY) / 2 is var cy && cy >= bottom && cy <= top).ToList();
        var spans = new List<TextSpan>();
        var line = 0;
        for (var r = from; r <= to; r++)
            if (rows[r].Rectangle is { } rr)
                AddLineSpans(block.Where(f => CentreInside(f.Rectangle!, rr)), r, ref line, spans);
        var crossed = new List<double>();
        for (var r = from; r <= to; r++)
            foreach (var x in rows[r].Cells.Skip(1).Select(c => c.Rect?.LLX ?? double.NaN))
                if (!double.IsNaN(x) && !crossed.Any(c => Math.Abs(c - x) <= SameColumnTolerance)
                    && RunsAcross(spans, x))
                    crossed.Add(x);
        if (crossed.Count == 0) return false;

        for (var r = from; r <= to; r++)
        {
            var cells = new List<AbsorbedCell>();
            foreach (var cell in rows[r].Cells)
            {
                if (cells.Count > 0 && cells[^1].Rect is { } prev && cell.Rect is { } cr
                    && crossed.Any(x => Math.Abs(x - cr.LLX) <= SameColumnTolerance)
                    && Math.Abs(prev.URX - cr.LLX) <= SameColumnTolerance
                    && Math.Abs(prev.LLY - cr.LLY) <= SameColumnTolerance
                    && Math.Abs(prev.URY - cr.URY) <= SameColumnTolerance)
                {
                    cells[^1] = new AbsorbedCell
                    {
                        Rect = new Rectangle(prev.LLX, prev.LLY, cr.URX, prev.URY),
                        ColSpan = cells[^1].ColSpan + cell.ColSpan,
                        BorderInfo = cells[^1].BorderInfo,
                    };
                }
                else cells.Add(cell);
            }
            rows[r] = new AbsorbedRow { Cells = cells };
            opened.UnionWith(cells);
        }
        return true;
    }

    /// <summary>Whether a line's text runs across <paramref name="x"/>.</summary>
    private static bool RunsAcross(List<TextSpan> spans, double x) =>
        spans.Any(s => s.X1 < x - TextClearance && s.X2 > x + TextClearance);

    /// <summary>The page's fragments without the shadow copies: a fragment repeating
    /// the text of one kept before it, drawn within a fifth of its width across and of
    /// its height up (a bold label drawn twice a quarter point apart), is left out.</summary>
    private static List<TextFragment> DropShadowCopies(List<TextFragment> fragments)
    {
        var kept = new List<TextFragment>(fragments.Count);
        var seen = new Dictionary<string, List<Rectangle>>(StringComparer.Ordinal);
        foreach (var f in fragments)
        {
            var r = f.Rectangle!;
            var text = f.Text ?? string.Empty;
            var width = r.URX - r.LLX;
            var height = r.URY - r.LLY;
            if (!string.IsNullOrWhiteSpace(text) && seen.TryGetValue(text, out var copies)
                && copies.Any(k => Math.Abs(k.LLX - r.LLX) < width * ShadowOffsetShare
                    && Math.Abs(k.LLY - r.LLY) < height * ShadowOffsetShare
                    && Math.Abs(k.URX - k.LLX - width) < width * ShadowOffsetShare))
                continue;
            if (!seen.TryGetValue(text, out var list)) seen[text] = list = [];
            list.Add(r);
            kept.Add(f);
        }
        return kept;
    }
}
