using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A table ruled at its head and foot only has this many rules: over its head, under it and at its foot.
    private const int HeadRuledRules = 3;
    // Its head holds at most this many lines of headings.
    private const int MaxHeadLines = 3;
    // Its columns stand at least this many of its type's size apart.
    private const double ColumnChannelEms = 1.0;
    // Lines of its text closer than this share of the type's size are no lines one under another: cells of one row,
    // each centred on the row.
    private const double RowLineShare = 0.9;
    // Text of the table stands within its rules' ends, give or take this (points).
    private const double RuleEndSlack = 1.0;

    /// <summary>Tables ruled at their head and foot only: three rules of one extent - over the head, under it and at the
    /// foot - nothing else drawn between them, with headings between the upper two, one over each column but the first
    /// at least, and text under them that stands in columns, a clear channel down the table between each two (a column's cells may be centred, none starting where
    /// the next does). The channels' middles are the columns' edges; the head is one row, and under it the lines too
    /// close to be lines one under another are one row (a cell of one line centred beside a cell of two).</summary>
    private static List<(Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)> HeadRuledTables(
        List<PageContentScan.Rule> rules, List<Line> lines, List<(Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)> known)
    {
        var tables = new List<(Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)>();
        var drawn = rules.Where(r => r.Drawn).ToList();
        var whole = drawn.Where(r => r.Horizontal && r.To - r.From >= MinRuleLength).ToList();
        foreach (var extent in whole.GroupBy(r => (From: Math.Round(r.From / GridLineTolerance), To: Math.Round(r.To / GridLineTolerance))))
        {
            var ys = ClusterValues(extent.Select(r => r.At), PieceJoin).OrderByDescending(y => y).ToList();
            var (left, right) = (extent.Min(r => r.From), extent.Max(r => r.To));
            for (var top = 0; top + HeadRuledRules <= ys.Count; top++)
            {
                var (head, foot) = (ys[top + 1], ys[top + 2]);
                // (the head is shallower than what stands under it: rules at one pitch - a chart's gridlines, the rows of
                // a table ruled under each - bound no head)
                if (ys[top] - head >= head - foot - PieceJoin) continue;
                if (known.Concat(tables).Any(t => t.region.LLX < right && t.region.URX > left && t.region.LLY < ys[top] && t.region.URY > foot)
                    || drawn.Any(r => Within(r, left, right, foot, ys[top]) && !(r.Horizontal && Math.Abs(r.At - head) <= PieceJoin))
                    || HeadRuled(left, right, [foot, head, ys[top]], lines) is not { } table) continue;
                // (three of the rules of a table ruled under every row - the band under them, or over them, down to the
                // next rule a row in the same columns - are no table of their own)
                if (top + HeadRuledRules < ys.Count && RowBetween(table.colX, ys[top + HeadRuledRules], foot, lines)
                    || top > 0 && RowBetween(table.colX, ys[top], ys[top - 1], lines)) continue;
                tables.Add(table);
                top += HeadRuledRules - 1;
            }
        }
        return tables;
    }

    /// <summary>The tables ruled at their head and foot only that stand clear of the tables read already join them.
    /// Nothing is drawn down such a table or between its rows, so those edges are rules not drawn (added to
    /// <paramref name="rules"/>).</summary>
    private static void AdoptHeadRuled(List<(Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)> tables,
        List<(Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)> found, List<PageContentScan.Rule> rules)
    {
        foreach (var table in found.Where(f => !tables.Any(t => Overlap(t.region, f.region) > 0)).ToList())
        {
            for (var c = 1; c < table.colX.Count - 1; c++)
                rules.Add(new PageContentScan.Rule(false, table.colX[c], table.rowY[0], table.rowY[^1], Drawn: false));
            for (var r = 1; r < table.rowY.Count - 2; r++)
                rules.Add(new PageContentScan.Rule(true, table.rowY[r], table.colX[0], table.colX[^1], Drawn: false));
            tables.Add(table);
        }
    }

    /// <summary>Whether text stands between the heights <paramref name="foot"/> and <paramref name="top"/> across the
    /// columns, each piece of it within one of them: a row of theirs.</summary>
    private static bool RowBetween(List<double> colX, double foot, double top, List<Line> lines)
    {
        var text = lines.Where(l => l.Running == 0).SelectMany(l => l.Frags)
            .Where(f => !string.IsNullOrWhiteSpace(f.Text) && f.Base > foot && f.Base < top && f.R > colX[0] && f.X < colX[^1]).ToList();
        return text.Count > 0 && text.All(f => Enumerable.Range(0, colX.Count - 1)
            .Any(c => f.X >= colX[c] - RuleEndSlack && f.R <= colX[c + 1] + RuleEndSlack));
    }

    /// <summary>Whether a rule is drawn inside the box, clear of its edges: across it between its foot and top, or down
    /// it between its sides.</summary>
    private static bool Within(PageContentScan.Rule rule, double left, double right, double foot, double top)
        => rule.Horizontal
            ? rule.At > foot + PieceJoin && rule.At < top - PieceJoin && rule.To > left && rule.From < right
            : rule.At > left - PieceJoin && rule.At < right + PieceJoin && rule.To > foot + PieceJoin && rule.From < top - PieceJoin;

    /// <summary>The table three rules bound from <paramref name="left"/> to <paramref name="right"/> - at the heights
    /// <paramref name="edges"/>: its foot, under its head, its top - or null where the text between them is no head over
    /// rows in columns.</summary>
    private static (Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)? HeadRuled(
        double left, double right, double[] edges, List<Line> lines)
    {
        var (foot, head, top) = (edges[0], edges[1], edges[2]);
        var text = lines.Where(l => l.Running == 0).SelectMany(l => l.Frags)
            .Where(f => !string.IsNullOrWhiteSpace(f.Text) && f.Base > foot && f.Base < top && f.R > left && f.X < right).ToList();
        if (text.Any(f => f.X < left - RuleEndSlack || f.R > right + RuleEndSlack)) return null;
        var (headings, body) = (text.Where(f => f.Base > head).ToList(), text.Where(f => f.Base <= head).ToList());
        if (headings.Count == 0 || body.Count == 0) return null;
        var size = body.GroupBy(f => Math.Round(f.Size, 1)).OrderByDescending(g => g.Count()).First().Key;
        if (RowsOf(headings, size).Count > MaxHeadLines) return null;
        // (the columns: the stretches the text covers, those less than a channel apart one column)
        var columns = new List<(double L, double R)>();
        foreach (var span in Union(text.Select(f => (f.X, f.R))))
        {
            if (columns.Count > 0 && span.L - columns[^1].R < ColumnChannelEms * size) columns[^1] = (columns[^1].L, span.R);
            else columns.Add(span);
        }
        // (every column holds text under the head, and every column after the first - the rows' names may have none - a
        // heading in it: a title between two rules over text set in columns heads none of them)
        if (columns.Count < 2 || columns.Any(c => !body.Any(f => f.X >= c.L && f.R <= c.R))
            || columns.Skip(1).Any(c => !headings.Any(f => f.X >= c.L && f.R <= c.R))) return null;
        var colX = Enumerable.Range(1, columns.Count - 1).Select(c => (columns[c - 1].R + columns[c].L) / 2).Prepend(left).Append(right).ToList();
        // (the rows under the head, from the foot up: each edge midway between the text of the rows it parts)
        var rows = RowsOf(body, size);
        var rowY = new List<double> { foot };
        for (var r = rows.Count - 1; r > 0; r--)
            rowY.Add((rows[r].Max(f => f.Y + f.Size) + rows[r - 1].Min(f => f.Y)) / 2);
        rowY.Add(head);
        rowY.Add(top);
        if (Enumerable.Range(1, rowY.Count - 1).Any(r => rowY[r] <= rowY[r - 1])) return null;
        return (new Aspose.Pdf.Rectangle(left, foot, right, UnderLineOn(top, colX, lines)), rowY.Count - 1, colX.Count - 1, colX, rowY);
    }

    /// <summary>The pieces in rows, from the top down: a piece whose baseline stands less than a line of the type under
    /// the piece before it is of that piece's row.</summary>
    private static List<List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)>> RowsOf(
        List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)> pieces, double size)
    {
        var rows = new List<List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)>>();
        foreach (var piece in pieces.OrderByDescending(f => f.Base))
        {
            if (rows.Count > 0 && rows[^1][^1].Base - piece.Base < RowLineShare * size) rows[^1].Add(piece);
            else rows.Add([piece]);
        }
        return rows;
    }
}
