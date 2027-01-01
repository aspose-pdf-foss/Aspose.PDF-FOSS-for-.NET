using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // Rows that leave columns empty are a table's from this many columns and this many rows on.
    private const int MinRaggedColumns = 3;
    private const int MinRaggedRows = 3;

    /// <summary>A table without ruling lines whose rows leave columns empty: under a line of three cells or more, the
    /// lines following at a row's pitch whose every cell starts where a column starts - one of the lines' before it,
    /// or a new one in a gap they all leave clear - and ends before the next column, no two cells in one column. One
    /// of them at least goes on with a row over it: two cells or more, none in the first column (a list of positions,
    /// its action and what it places named on its first line only). Columns one of which is running text - filled most of
    /// the way to the next, line after line - or with the page's gutter between them are none. Returns the table and the line after
    /// its last row.</summary>
    private static ((Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) Table, int End)? RaggedTextTable(
        List<Line> lines, List<List<(double X, double R)>> cells, int from, List<(double y, double x, double w, double h, int op)> figures)
    {
        if (cells[from].Count < MinRaggedColumns || ListBodyX(lines[from]) is not null || OpensWithRaisedMark(lines[from])) return null;
        var columns = cells[from].Select(c => (c.X, c.R, Fills: new List<double> { c.R - c.X })).ToList();
        var to = from + 1;
        for (; to < lines.Count; to++)
        {
            // (a line opening with a list's label is a row where a row before it set the label's column)
            if ((ListBodyX(lines[to]) is not null && columns.FindIndex(c => Math.Abs(c.X - cells[to][0].X) <= AlignTolerance) < 1) || OpensWithRaisedMark(lines[to])
                || RowGap(lines, to) >= ParagraphPitchFactor * Math.Max(lines[to].Size, lines[to - 1].Size)
                || Seated(columns, cells[to]) is not { } seated)
                break;
            columns = seated;
        }
        if (to - from < MinRaggedRows || !GoesOn(lines, cells, from, to, columns.Select(c => c.X).ToList()) || NumberedHeadings(lines, from, to) || RunningColumns(columns)) return null;
        var gutters = PageGutters(lines.Take(from).Concat(lines.Skip(to)).ToList());
        var (top, bottom) = (lines[from].Y + lines[from].Size, lines[to - 1].Y);
        var colX = new List<double> { columns[0].X - 1 };
        for (var c = 0; c + 1 < columns.Count; c++)
        {
            var (right, left) = (columns[c].R, columns[c + 1].X);
            if (gutters.Any(g => (g.L + g.R) / 2 > right && (g.L + g.R) / 2 < left && Math.Abs(left - g.R) <= ColumnStartTolerance)
                || figures.Any(f => f.x < left && f.x + f.w > right && f.y < top && f.y + f.h > bottom))
                return null;
            colX.Add((right + left) / 2);
        }
        colX.Add(columns[^1].R + 1);
        var rowY = RowEdges(lines, from, to, lines[from].Size);
        var region = new Aspose.Pdf.Rectangle(colX[0], LastLineY(lines[to - 1]) - 1, colX[^1], TopEdge(lines, from, top));
        return ((region, to - from, columns.Count, colX, rowY), to);
    }

    /// <summary>The <paramref name="columns"/> with a row's cells seated in them - each in the column starting where
    /// it starts, or in a new one where no column stands - or null where two of its cells share a column or a column
    /// would then reach the next.</summary>
    private static List<(double X, double R, List<double> Fills)>? Seated(List<(double X, double R, List<double> Fills)> columns, List<(double X, double R)> row)
    {
        var seated = columns.Select(c => (c.X, c.R, Fills: new List<double>(c.Fills))).ToList();
        var last = -1;
        foreach (var cell in row)
        {
            var k = seated.FindIndex(c => Math.Abs(c.X - cell.X) <= AlignTolerance);
            if (k < 0)
            {
                k = seated.FindIndex(c => c.X > cell.X) is var next && next >= 0 ? next : seated.Count;
                seated.Insert(k, (cell.X, cell.R, new List<double>()));
            }
            if (k <= last) return null;
            last = k;
            seated[k].Fills.Add(cell.R - cell.X);
            seated[k] = (Math.Min(seated[k].X, cell.X), Math.Max(seated[k].R, cell.R), seated[k].Fills);
        }
        return seated.Zip(seated.Skip(1), (a, b) => a.R < b.X).All(apart => apart) ? seated : null;
    }

    /// <summary>Whether rows of the lines go on with the row over them: two lines or more, one under another at one
    /// pitch, each opening with a list's label and holding the same columns - two or more, the first not among them -
    /// and the line over them holding those columns too (the first of a list of lettered positions, on the line that
    /// names what is placed at them). Lines a cell's text wraps over open with no label.</summary>
    private static bool GoesOn(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to, List<double> starts)
    {
        var held = Enumerable.Range(from, to - from)
            .Select(r => cells[r].Select(c => starts.FindIndex(x => Math.Abs(x - c.X) <= AlignTolerance)).ToList()).ToList();
        for (var r = 2; r < held.Count; r++)
            if (held[r].Count >= 2 && held[r][0] > 0 && held[r].SequenceEqual(held[r - 1]) && held[r].All(held[r - 2].Contains)
                && ListBodyX(lines[from + r]) is not null && ListBodyX(lines[from + r - 1]) is not null
                && Math.Abs(RowGap(lines, from + r) - RowGap(lines, from + r - 1)) <= EvenPitchTolerance * lines[from + r].Size)
                return true;
        return false;
    }

    /// <summary>Whether one of the columns is a column of running text: its typical cell runs most of the way to the
    /// next column - the first column's whatever it holds (the rows of such a table open with a word or two: a line of
    /// a page's column beside a list's items fills its side), another's where it holds lines enough to tell.</summary>
    private static bool RunningColumns(List<(double X, double R, List<double> Fills)> columns)
        => Enumerable.Range(0, columns.Count - 1).Any(c => (c == 0 || columns[c].Fills.Count >= MinRaggedRows)
            && columns[c].Fills.OrderBy(w => w).ElementAt(columns[c].Fills.Count / 2) >= ProseFill * (columns[c + 1].X - columns[c].X));
}
