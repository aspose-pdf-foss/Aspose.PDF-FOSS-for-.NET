namespace Aspose.Pdf.Tagged;

/// <summary>Vertical writing - a table's label set upright down its first column, one glyph under another - is read
/// by the page's text as a run as long as its column is tall, starting at the pen: a piece reaching far to the right of
/// where its glyphs stand, across the cells beside it. The table's rows then held text running over their column
/// edges, and were taken for bands of running text outside the table. Each column the content scan finds (see
/// <see cref="ContentOp.ColumnTop"/>) gives its piece the box its glyphs stand in - half a size to either side of the pen,
/// from the pen's start down to its end - and a line of its own at the column's foot, its text the column's from the top
/// down; the column's shows are set there with it. A column whose every glyph is a show of its own is left as it is read.</summary>
internal static partial class AutoTagger
{
    private static void SetUprightColumns(PageWork pw, List<Line> rows)
    {
        foreach (var column in pw.Ops.Where(o => o.Kind == ContentOpKind.TextShow && o.ColumnTop > o.ColumnFoot).GroupBy(o => (o.X0, o.ColumnTop, o.ColumnFoot)).ToList())
        {
            var (pen, top, size) = (column.Key.X0, column.Key.ColumnTop, column.First().Size);
            // (a column set glyph by glyph, each a show of its own, is read glyph by glyph where its glyphs stand: lines of
            // one character under one another, which cross no edge)
            if (!column.Any(o => o.Fall > SeveralGlyphs * size)) continue;
            var (left, right, fall) = (pen - size / 2, pen + size / 2, top - column.Key.ColumnFoot);
            var foot = column.Key.ColumnFoot + UprightBaseEms * size;
            // The pieces the text reads for the column, from its top down: on each line level with it the piece starting
            // at the pen and those going on where it ends - a show of several glyphs is read along its line, as long as
            // its glyphs stand tall - together no longer than the column.
            var pieces = new List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)>();
            foreach (var line in rows.Where(l => l.Y <= top + size && l.Y >= column.Key.ColumnFoot - size).OrderByDescending(l => l.Y).ToList())
            {
                var first = line.Frags.FindIndex(f => Math.Abs(f.X - pen) <= UprightMatch);
                if (first < 0) continue;
                var count = 1;
                while (first + count < line.Frags.Count && Math.Abs(line.Frags[first + count].X - line.Frags[first + count - 1].R) <= UprightMatch
                       && line.Frags[first + count].R <= pen + fall + size) count++;
                if (line.Frags[first + count - 1].R > pen + fall + size) continue;
                pieces.AddRange(line.Frags.GetRange(first, count));
                line.Frags.RemoveRange(first, count);
                if (line.Frags.Count == 0) rows.Remove(line);
                else line.MinX = line.Frags.Min(f => f.X);
            }
            if (pieces.Count == 0) continue;
            var at = rows.FindIndex(l => l.Y < foot - UprightBaseEms * size);
            rows.Insert(at < 0 ? rows.Count : at, new Line
            {
                Y = foot - UprightBaseEms * size, Baseline = foot, Size = size, MinX = left, Upright = true,
                Frags = [(left, right, string.Concat(pieces.Select(f => f.Text)), foot - UprightBaseEms * size, foot, size, pieces[0].Font)],
            });
            // (the shows stand where their column's line does)
            pw.UprightColumns.Add((pen, top, column.Key.ColumnFoot, left, right, foot));
        }
        PlaceUprightShows(pw);
    }

    /// <summary>Sets the shows of the page's columns of vertical writing where their columns' lines stand (see
    /// <see cref="SetUprightColumns"/>): when the columns are found, and again whenever the page's operations are read
    /// anew - its content rewritten for shows cut at a table's column edges - which reads each show at its pen again,
    /// on no line of the page.</summary>
    private static void PlaceUprightShows(PageWork pw)
    {
        foreach (var (pen, top, bottom, left, right, foot) in pw.UprightColumns)
#pragma warning disable S1244 // the keys are the scan's own values, read the same way each time
            foreach (var show in pw.Ops.Where(o => o.Kind == ContentOpKind.TextShow && o.X0 == pen && o.ColumnTop == top && o.ColumnFoot == bottom))
#pragma warning restore S1244
                (show.X0, show.X1, show.Y) = (left, right, foot);
    }

    /// <summary>Whether the text standing in a cell's box is vertical writing: every line of it a column's (see
    /// <see cref="Line.Upright"/>), and at least one.</summary>
    private static bool WrittenDown(List<Line> lines, double left, double right, double bottom, double top)
    {
        var within = lines.Where(l => l.Running != ContentMarker.LayoutArtifact && l.Baseline > bottom && l.Baseline <= top
                                      && l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text) && (f.X + f.R) / 2 >= left && (f.X + f.R) / 2 <= right)).ToList();
        return within.Count > 0 && within.All(l => l.Upright);
    }

    /// <summary>States on <paramref name="cell"/> that its text is written from the top down (Layout /WritingMode /TbRl).</summary>
    private static void StateWrittenDown(LogicalStructure.StructureElement cell)
    {
        var a = new LogicalStructure.StructureAttribute(LogicalStructure.AttributeKey.WritingMode);
        a.SetNameValue(LogicalStructure.AttributeName.WritingMode_TbRl);
        cell.Attributes.GetAttributes(LogicalStructure.AttributeOwnerStandard.Layout).SetAttribute(a);
    }

    // A show falling further than this many of its size holds several glyphs.
    private const double SeveralGlyphs = 1.5;
    // A column's piece starts within this of its pen (points).
    private const double UprightMatch = 0.5;
    // A glyph of vertical writing stands this share of its size over the foot of its box.
    private const double UprightBaseEms = PageContentScan.UprightBaseEms;
}
