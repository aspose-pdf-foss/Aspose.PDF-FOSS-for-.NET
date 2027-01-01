using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A table ruled between its rows only by whole rules has at least this many of them: its top, the one under its head
    // and its foot.
    private const int MinWholeRules = 3;
    // The headings of such a table's head stand at least this many of their size apart.
    private const double HeadGapEms = 1.0;
    // A rule runs through a line's letters when it stands this far (points) inside the line, from its foot and from its top.
    private const double RuleThroughText = 0.5;
    // A column of such a table starts this far (points) before its heading.
    private const double ColumnLead = 2.0;
    // The words of a heading stand at most this many of their size apart (a word space; headings stand HeadGapEms apart).
    private const double WordGapEms = 0.5;

    /// <summary>Tables ruled between their rows only, each rule drawn whole from the table's left edge to its right: three
    /// rules or more of one extent are a table's row edges when what stands between the top two - its head - is headings
    /// in bold for two columns or more, a heading wrapped over lines or not, set apart, the first at the rules' start (a
    /// line set as the rows are is a row of a table ruled under every row, no head), and every line between the rules
    /// stands within the columns starting at the headings (see <see cref="PieceRuled"/>), each row holding text in the
    /// first. Nothing is drawn down the table, so the columns' edges are rules not drawn (added to
    /// <paramref name="rules"/>).</summary>
    private static List<(Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)> WholeRuledTables(
        List<PageContentScan.Rule> rules, List<Line> lines, List<(Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)> known, double pageFoot)
    {
        var tables = new List<(Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)>();
        var drawn = rules.Where(r => r.Horizontal && r.Drawn && r.To - r.From >= MinRuleLength).ToList();
        foreach (var extent in drawn.GroupBy(r => (From: Math.Round(r.From / GridLineTolerance), To: Math.Round(r.To / GridLineTolerance))))
        {
            // (the rules from the page's top down: a table starts at a rule over a head and takes the rules under it as far
            // as the rows between them are its rows)
            var ys = ClusterValues(extent.Select(r => r.At), PieceJoin).OrderByDescending(y => y).ToList();
            var (left, right) = (extent.Min(r => r.From), extent.Max(r => r.To));
            List<List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)>> Band(int under)
                => lines.Where(l => l.Running == 0 && l.Y >= ys[under] && l.Y < ys[under - 1])
                    .Select(l => l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text) && f.R > left && f.X < right).ToList()).Where(p => p.Count > 0).ToList();
            for (var top = 0; top + MinWholeRules <= ys.Count; top++)
            {
                // (the head: a line or more of headings in bold - a heading may wrap - each starting a column, the first at the
                // rules' start, each ending clear of the column after it)
                // (a heading's words may be written each for itself, the space between them a move: they are one piece)
                var head = Band(top + 1).Select(InWords).ToList();
                var headings = head.SelectMany(p => p).ToList();
                var over = Headings(headings);
                var starts = over.Select(h => h.Min(f => f.X)).ToList();
                if (starts.Count < 2 || Math.Abs(starts[0] - left) > GridLineTolerance || !headings.All(f => IsBold(f.Font) || IsItalic(f.Font))
                    || !head.All(SetApart)) continue;
                var colX = CentredEdges(over, left, right) ?? starts.Skip(1).Select(x => x - ColumnLead).Prepend(left).Append(right).ToList();
                // (a row names what it is about in its first column, and its text stands within the columns)
                bool Row(int under) => Band(under) is { Count: > 0 } row && row.Any(p => p.Any(f => f.X < colX[1]))
                    && row.All(p => p.All(f => Enumerable.Range(0, colX.Count - 1).Any(c => f.X >= colX[c] - 1 && f.R <= colX[c + 1] + 1)));
                var foot = top + 1;
                while (foot + 1 < ys.Count && Row(foot + 1)) foot++;
                if (foot - top + 1 < MinWholeRules) continue;
                // (three rules - over the head, under it and under the last row - rule no row apart from the next: what stands
                // between the lower two is one row where a line of it holds nothing in the first column, the row's name
                // ending before its other cells do; lines each with a name are rows read from their text)
                if (foot - top + 1 == MinWholeRules && Band(foot).All(p => p.Any(f => f.X < colX[1]))) continue;
                var rowY = ys.Skip(top).Take(foot - top + 1).Reverse().ToList();
                // (a rule drawn through a line's letters - under a row, through its descenders - is no edge the rows stand
                // between: such a table's rows are read from its text)
                if (rowY.Any(y => lines.Any(l => l.Running == 0 && l.Y < y - RuleThroughText && l.Y + l.Size > y + RuleThroughText
                                                  && l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text) && f.R > left && f.X < right)))) continue;
                if (known.Concat(tables).Any(t => t.region.LLX < right && t.region.URX > left && t.region.LLY < rowY[^1] && t.region.URY > rowY[0])
                    || PieceRuled(colX, rowY, lines, closedAbove: true, closedBelow: true, pageFoot) is not { } table) continue;
                for (var c = 1; c < table.colX.Count - 1; c++)
                    rules.Add(new PageContentScan.Rule(false, table.colX[c], table.rowY[0], table.rowY[^1], Drawn: false));
                tables.Add(table);
                top = foot;
            }
        }
        return tables;
    }

    /// <summary>The pieces of a line with those a word's space apart joined: the words of one heading, written each for
    /// itself, as one piece from the first's start to the last's end.</summary>
    private static List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)> InWords(
        List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)> line)
    {
        var joined = new List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)>();
        foreach (var piece in line.OrderBy(f => f.X))
        {
            if (joined.Count > 0 && joined[^1] is var last && piece.X - last.R <= WordGapEms * last.Size && IsBold(piece.Font) == IsBold(last.Font) && IsItalic(piece.Font) == IsItalic(last.Font))
                joined[^1] = last with { R = Math.Max(last.R, piece.R), Text = last.Text + " " + piece.Text };
            else joined.Add(piece);
        }
        return joined;
    }

    /// <summary>Whether the pieces of a line of a head stand apart, as the headings of columns do and the words of a
    /// sentence do not (two headings on different lines may reach nearer one another: each is centred over its column).</summary>
    private static bool SetApart(List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)> line)
    {
        var pieces = line.OrderBy(f => f.X).ToList();
        return !pieces.Zip(pieces.Skip(1), (a, b) => a.R + HeadGapEms * a.Size > b.X).Any(near => near);
    }

    /// <summary>The headings of a head, from the left, each with its pieces: the lines of a heading wrapped over lines
    /// stand one over another - flush left, or each centred over its column - so the pieces sharing a part of the head's
    /// width are one heading.</summary>
    private static List<List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)>> Headings(
        List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)> pieces)
    {
        var headings = new List<List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)>>();
        var end = double.MinValue;
        foreach (var piece in pieces.OrderBy(f => f.X))
        {
            if (piece.X >= end) headings.Add([]);
            headings[^1].Add(piece);
            end = Math.Max(end, piece.R);
        }
        return headings;
    }

    /// <summary>The column edges of a table whose headings after the first are centred over their columns - a heading
    /// wrapped over lines of different widths, each about one axis, shows it; a heading of one line goes with them: a
    /// column reaches as far left of its heading's axis as right of it, so the edges follow from the table's right edge
    /// leftwards, each between the heading it starts and the one before it. Null for a head that shows no centring, or
    /// whose headings do not stand so.</summary>
    private static List<double>? CentredEdges(List<List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)>> headings, double left, double right)
    {
        static double Axis((double X, double R, string Text, double Y, double Base, double Size, string? Font) f) => (f.X + f.R) / 2;
        static bool About(List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)> h) => h.Max(Axis) - h.Min(Axis) <= GridLineTolerance;
        var centred = headings.Skip(1).ToList();
        if (!centred.All(About) || !centred.Any(h => h.Max(f => f.X) - h.Min(f => f.X) > GridLineTolerance)) return null;
        var edges = new List<double> { right };
        for (var k = headings.Count - 1; k >= 1; k--)
        {
            var edge = 2 * headings[k].Average(Axis) - edges[0];
            if (edge > headings[k].Min(f => f.X) + 1 || edge < headings[k - 1].Max(f => f.R) - 1) return null;
            edges.Insert(0, edge);
        }
        edges.Insert(0, left);
        return edges;
    }
}
