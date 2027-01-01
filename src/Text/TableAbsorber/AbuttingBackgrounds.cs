namespace Aspose.Pdf.Text;

public sealed partial class TableAbsorber
{
    /// <summary>Two cell edges lie on one line when they are this close, in points.</summary>
    private const double SharedEdgePt = 0.5;

    /// <summary>Two backgrounds stand side by side in one row when they share this much of the lower one's height.</summary>
    private const double SameRowOverlapShare = 0.8;

    /// <summary>A row the grid draws without rules - its cells shaded side by side, touching (a styled table's
    /// header) - is divided where its shaded cells meet on a line the grid's ruled rows are divided on too: that
    /// line runs through the shaded row as well. A band shaded in pieces that meet where no rule of the grid
    /// stands stays one cell.</summary>
    private static void DivideShadedRows(List<PendingRect> backgrounds, List<VEdge> vEdges)
    {
        if (backgrounds.Count < 2 || vEdges.Count == 0) return;
        var byLeft = new Dictionary<long, List<PendingRect>>();
        foreach (var b in backgrounds)
        {
            var key = (long)Math.Round(b.X / SharedEdgePt);
            if (!byLeft.TryGetValue(key, out var list)) byLeft[key] = list = new List<PendingRect>();
            list.Add(b);
        }
        var added = new List<VEdge>();
        foreach (var a in backgrounds)
        {
            var right = a.X + a.W;
            var key = (long)Math.Round(right / SharedEdgePt);
            for (var k = key - 1; k <= key + 1; k++)
            {
                if (!byLeft.TryGetValue(k, out var neighbours)) continue;
                foreach (var b in neighbours)
                {
                    if (Math.Abs(b.X - right) >= SharedEdgePt) continue;
                    double y1 = Math.Max(a.Y, b.Y), y2 = Math.Min(a.Y + a.H, b.Y + b.H);
                    if (y2 - y1 < SameRowOverlapShare * Math.Min(a.H, b.H)) continue;
                    if (RuledElsewhereOn(vEdges, right, y1, y2) && !added.Exists(e => Math.Abs(e.X - right) < SharedEdgePt && e.Y1 <= y1 && e.Y2 >= y2))
                        added.Add(new VEdge(right, y1, y2));
                }
            }
        }
        vEdges.AddRange(added);
    }

    /// <summary>Whether a rule of the grid stands on the line x outside the span y1..y2, and none within it.</summary>
    private static bool RuledElsewhereOn(List<VEdge> vEdges, double x, double y1, double y2)
    {
        var elsewhere = false;
        foreach (var e in vEdges)
        {
            if (Math.Abs(e.X - x) >= SharedEdgePt) continue;
            if (e.Y2 > y1 + SharedEdgePt && e.Y1 < y2 - SharedEdgePt) return false;
            elsewhere = true;
        }
        return elsewhere;
    }
}
