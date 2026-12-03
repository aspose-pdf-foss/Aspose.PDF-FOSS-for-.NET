using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A cell holds entries when at least this many stand one under another in it.
    private const int MinEntries = 3;
    // The channel between an entry's two parts is clear over all of them, at least this share of their smallest text's
    // size across and this many points.
    private const double EntryChannelEms = 0.5;
    private const double EntryChannelMin = 2.0;
    // Each part of an entry holds at least this many lines.
    private const int MinEntryPartLines = 2;
    // An entry's first part ends, and the next entry's starts, where its lines stand further apart than this many of a
    // line's size.
    private const double EntryGapEms = 1.0;

    /// <summary>A cell of a ruled table holding entries one under another, each in two parts side by side - a short
    /// part (a code and a line under it) and, across a clear channel, a longer one going on beside the space under the
    /// short part (a chart of characters, each with its code before it and its notes under it) - is a column of each part
    /// and a row of each entry: read line by line the cell's lines are neither, an entry's parts standing level with
    /// each other. The channel is ruled down the entries and each entry's top across the cell's column (added to
    /// <paramref name="rules"/>, undrawn), so text over the entries - a paragraph opening the column - spans both
    /// parts, and a column whose entries stand at other heights than its neighbours' has rows of its own. The channels
    /// found are added to <paramref name="channels"/>.</summary>
    private static (Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) SplitEntries(
        (Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) t,
        (int Row, int Col)[,] cells, List<Line> lines, List<PageContentScan.Rule> rules, List<double> channels)
    {
        if (t.rowY.Count != t.rows + 1) return t;
        var colX = new List<double>(t.colX);
        var rowY = new List<double>(t.rowY);
        for (var r = 0; r < t.rows; r++)
            for (var c = 0; c < t.cols; c++)
            {
                if (cells[r, c] != (r, c) || CellSpan(cells, r, c) != (1, 1)) continue;
                double bottom = t.rowY[t.rows - 1 - r], top = t.rowY[t.rows - r];
                var frags = lines.Where(l => InRegion(l, t.region)).SelectMany(l => l.Frags)
                    .Where(f => !string.IsNullOrWhiteSpace(f.Text) && (f.X + f.R) / 2 is var cx && cx >= t.colX[c] && cx < t.colX[c + 1]
                                && f.Base + CentreEms * f.Size is var cy && cy >= bottom && cy < top)
                    .Select(f => (f.X, f.R, Bottom: f.Y, Top: f.Y + f.Size, Centre: f.Base + CentreEms * f.Size, f.Size)).ToList();
                if (EntriesOf(frags) is not { } found) continue;
                // The second part's column starts as far before its text as the cell does before its own.
                var inset = Math.Max(0, frags.Min(f => f.X) - t.colX[c]);
                var at = inset < found.Right - found.Left ? found.Right - inset : (found.Left + found.Right) / 2;
                colX.Add(at);
                channels.Add(at);
                rules.Add(new PageContentScan.Rule(false, at, bottom, found.Above ? found.Tops[0] : top, Drawn: false));
                foreach (var y in found.Above ? found.Tops : found.Tops.Skip(1))
                {
                    var edge = rowY.Where(e => Math.Abs(e - y) <= GridLineTolerance).Select(e => (double?)e).FirstOrDefault();
                    if (edge is null) rowY.Add(y);
                    rules.Add(new PageContentScan.Rule(true, edge ?? y, t.colX[c], t.colX[c + 1], Drawn: false));
                }
            }
        if (colX.Count == t.colX.Count) return t;
        colX.Sort();
        rowY.Sort();
        return (t.region, rowY.Count - 1, colX.Count - 1, colX, rowY);
    }

    // Where a piece of text is taken to stand down its page: this many of its size over its baseline.
    private const double CentreEms = 0.3;

    /// <summary>The entries a cell's text stands in, if it does: the channel between their parts, the top of each entry
    /// from the first down, and whether text of the cell stands over the first. The entries are looked for from the
    /// cell's top, then from under each of its lines in turn - a paragraph may open the column over them.</summary>
    private static (double Left, double Right, List<double> Tops, bool Above)? EntriesOf(
        List<(double X, double R, double Bottom, double Top, double Centre, double Size)> frags)
    {
        foreach (var from in frags.Select(f => f.Top).Distinct().OrderByDescending(y => y))
        {
            var zone = frags.Where(f => f.Top <= from).ToList();
            if (zone.Count < 2 * MinEntries) return null;
            var clear = Math.Max(EntryChannelMin, EntryChannelEms * zone.Min(f => f.Size));
            var reach = double.NegativeInfinity;
            foreach (var f in zone.OrderBy(f => f.X))
            {
                if (f.X - reach >= clear && EntryTops(zone, reach, f.X) is { } tops)
                    return (reach, f.X, tops, zone.Count < frags.Count);
                reach = Math.Max(reach, f.R);
            }
        }
        return null;
    }

    /// <summary>The tops of the entries of a run of text parted by a channel: the text before the channel stands in
    /// blocks of two lines or more, a gap under each but the last that text past the channel stands beside - each block
    /// opens an entry. Null where it does not: fewer blocks than <see cref="MinEntries"/>, a block of one line (a list's
    /// marks, a form's labels), or a gap nothing stands beside.</summary>
    private static List<double>? EntryTops(List<(double X, double R, double Bottom, double Top, double Centre, double Size)> zone,
        double left, double right)
    {
        var after = zone.Where(f => f.X >= right).ToList();
        // (each block with the lines it holds: a piece standing wholly under the block's pieces so far starts a line)
        var blocks = new List<(double Top, double Bottom, int Lines)>();
        foreach (var f in zone.Where(f => f.R <= left).OrderByDescending(f => f.Centre))
        {
            if (blocks.Count > 0 && blocks[^1].Bottom - f.Top <= EntryGapEms * f.Size)
                blocks[^1] = (blocks[^1].Top, Math.Min(blocks[^1].Bottom, f.Bottom), blocks[^1].Lines + (f.Centre < blocks[^1].Bottom ? 1 : 0));
            else blocks.Add((f.Top, f.Bottom, 1));
        }
        // (a mark or a number opening each item of a list, a label before its text, is a line: no part of an entry)
        if (blocks.Count < MinEntries || after.Count == 0 || blocks.Any(b => b.Lines < MinEntryPartLines)) return null;
        for (var k = 0; k + 1 < blocks.Count; k++)
            if (!after.Any(f => f.Centre < blocks[k].Bottom && f.Centre > blocks[k + 1].Top))
                return null;
        var tops = blocks.Select(b => b.Top).ToList();
        // (the run's own top opens the first entry: its second part may start a little over its first)
        tops[0] = zone.Max(f => f.Top);
        return tops;
    }
}
