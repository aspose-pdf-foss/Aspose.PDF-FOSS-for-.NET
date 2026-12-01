using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TableAbsorber
{
// The stages of building tables from one grid component: the boundary cover test, one row, one cell and the section assembly.
    private static bool BoundaryCovered(TableComponentBuildState bt, double y, double xL, double xR)
    {
        if (bt.hEdges is null) return true;
        var need = Math.Min((xR - xL) * 0.5, (xR - xL) - 2 * EdgeTol);
        foreach (var he in bt.hEdges)
        {
            if (Math.Abs(he.Y - y) > EdgeTol) continue;
            var overlap = Math.Min(he.X2, xR) - Math.Max(he.X1, xL);
            if (overlap >= need) return true;
        }
        return false;
    }

    /// <summary></summary>
    private static void AssembleTableSections(TableComponentBuildState bt)
    {
        foreach (var section in bt.sections)
        {
            if (section.Count < 1) continue;
            // Drop always-empty sandwiched columns
            var cleaned = DropEmptyColumns(section);
            // Single-column bordered grids are real tables
            // (stacked label/value panels, report frames) - requiring >= 2 cells
            // per row would erase them.
            if (cleaned.Count == 0) continue;
            // ...but a lone bordered box holding no text at all is page
            // decoration (a title frame, a signature box), not a table.
            if (cleaned.Count == 1 && cleaned[0].Cells.Count == 1
                && string.IsNullOrWhiteSpace(cleaned[0].Cells[0].Text))
                continue;

            // Compute bounding rect
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var row in cleaned)
                foreach (var cellRect in row.Cells.Select(cell => cell.Rect))
                {
                    if (cellRect is null) continue;
                    if (cellRect.LLX < minX) minX = cellRect.LLX;
                    if (cellRect.LLY < minY) minY = cellRect.LLY;
                    if (cellRect.URX > maxX) maxX = cellRect.URX;
                    if (cellRect.URY > maxY) maxY = cellRect.URY;
                }
            var rect = Compat.IsFinite(minX) ? new Rectangle(minX, minY, maxX, maxY) : null;
            bt.result.Add(new AbsorbedTable { Rows = cleaned, Rect = rect });
        }
    }

    /// <summary></summary>
    private static bool BuildComponentRow(TableComponentBuildState bt, int r)
    {
        bt.yBot = bt.rowBounds[r];
        bt.yTop = bt.rowBounds[r + 1];
        bt.colsInRow = bt.component.Where(p => p.r == r).Select(p => p.c).OrderBy(c => c).ToList();
        if (bt.colsInRow.Count == 0) return true;

        bt.gridMinCol = int.MaxValue; var gridMaxCol = int.MinValue;
        foreach (var pc in bt.component.Select(p => p.c))
        {
            if (pc < bt.gridMinCol) bt.gridMinCol = pc;
            if (pc > gridMaxCol) gridMaxCol = pc;
        }
        bt.rowRuled = bt.vEdges is not null && bt.vEdges.Any(ve =>
            ve.X > bt.colBounds[bt.gridMinCol] + EdgeTol
            && ve.X < bt.colBounds[gridMaxCol + 1] - EdgeTol
            && Math.Min(ve.Y2, bt.yTop) - Math.Max(ve.Y1, bt.yBot) >= (bt.yTop - bt.yBot) * 0.5);
        bt.spanning = bt.colsInRow.Count == 2
            && bt.colsInRow[0] == bt.gridMinCol && bt.colsInRow[1] == gridMaxCol
            && gridMaxCol - bt.gridMinCol >= 2
            // ...and no interior vertical rule CROSSES the band: crossing
            // verticals mean the sparse row is the pass-through interior of
            // row-span cells, not a caption spanning the grid.
            && !bt.rowRuled;
        // The row holding a nested grid's box is one cell round it: the grid is the row's content, not its
        // columns (a parts table in the corner of a frame leaves the frame's row one cell).
        if (bt.nestedBoxes.Any(box => box.InBand(bt.yBot, bt.yTop)
                && box.Left >= bt.colBounds[bt.gridMinCol] - EdgeTol && box.Right <= bt.colBounds[gridMaxCol + 1] + EdgeTol))
            bt.spanning = true;
        bt.cellSpans = bt.spanning
            ? new List<(int cFrom, int cTo)> { (bt.gridMinCol, gridMaxCol) }
            : RowCellSpans(bt, r);

        bt.cells = new List<AbsorbedCell>();
        foreach (var (cFrom, cTo) in bt.cellSpans)
        {
            if (!BuildComponentCell(bt, r, cFrom, cTo)) break;
        }
        if (bt.cells.Count == 0) return true;
        bt.allRows.Add(new AbsorbedRow { Cells = bt.cells });
        return true;
    }

    /// <summary></summary>
    /// <summary>Whether the run's baseline lies in the band between the two heights: inside it, or within the
    /// slack of it when no row band of the grid holds the baseline (text seated a touch past the grid's edge).</summary>
    private static bool RunBaselineInBand(TableComponentBuildState bt, TextRun run, double yBot, double yTop)
    {
        if (run.Y >= yBot && run.Y < yTop) return true;
        if (run.Y < yBot - RunSlackPt || run.Y > yTop + RunSlackPt) return false;
        var gridBot = bt.rowBounds[bt.rowIndices[0]];
        var gridTop = bt.rowBounds[bt.rowIndices[^1] + 1];
        return run.Y < gridBot || run.Y >= gridTop;
    }

    private static bool BuildComponentCell(TableComponentBuildState bt, int r, int cFrom, int cTo)
    {
        if (bt.consumed.Contains((r, cFrom))) return true;
        var xLeft = bt.colBounds[cFrom];
        var xRight = bt.colBounds[cTo + 1];
        if ((xRight - xLeft) < MinCellW || (bt.yTop - bt.yBot) < MinCellH) return true;

        // Extend a cell down across uncovered boundaries (row-span); the
        // swallowed grid positions emit no cell of their own. A caption spanning
        // the whole grid stays in its row.
        var cellBot = bt.yBot;
        if (!bt.spanning)
        {
            var minRowIdx = bt.rowIndices[0];
            var rCur = r;
            // Walk down through grid rows regardless of their own side
            // validation - an interior position under an uncovered
            // boundary is the INSIDE of this tall cell.
            while (rCur - 1 >= minRowIdx
                && !Enumerable.Range(cFrom, cTo - cFrom + 1).Any(c => bt.consumed.Contains((rCur - 1, c)))
                && !BoundaryCovered(bt, bt.rowBounds[rCur], xLeft, xRight))
            {
                rCur--;
                for (var c = cFrom; c <= cTo; c++) bt.consumed.Add((rCur, c));
                cellBot = bt.rowBounds[rCur];
            }
        }

        // Snap the cell's X sides from the CLUSTERED boundary (an average
        // over nearby parallel rules) to the ACTUAL rule bounding this
        // cell — the drawn vertical overlapping this row band nearest the
        // boundary. Reported cell geometry follows the ink, not the
        // cluster average.
        var xLeftSnap = SnapToVEdge(xLeft, cellBot, bt.yTop, bt.vEdges) ?? xLeft;
        var xRightSnap = SnapToVEdge(xRight, cellBot, bt.yTop, bt.vEdges) ?? xRight;
        if (xRightSnap - xLeftSnap < MinCellW) { xLeftSnap = xLeft; xRightSnap = xRight; }

        var cellRect = new Rectangle(xLeftSnap, cellBot, xRightSnap, bt.yTop);
        // Match text runs whose CENTER X falls within the cell and whose baseline's row is one of the cell's: a
        // run belongs to the one row band holding its baseline (a row of 4 pt holding 3 pt text keeps its own
        // line and takes none of the rows beside it), the slack past the rules only for a baseline no band holds.
        var cellRuns = bt.runs.Where(run =>
        {
            var runCenterX = run.X + run.W / 2;
            return runCenterX >= cellRect.LLX - RunSlackPt && runCenterX <= cellRect.URX + RunSlackPt &&
                   RunBaselineInBand(bt, run, cellRect.LLY, cellRect.URY);
        }).ToList();
        // Merge adjacent same-line text runs into single fragments.
        // CID fonts often produce one run per character; merge them into words.
        var mergedRuns = MergeCellRuns(cellRuns);
        var cellText = string.Join(" ", mergedRuns.Select(run => run.Text)).Trim();
        var frags = new List<TextFragment>();
        frags.AddRange(mergedRuns.Select(run =>
        {
            var frag = new TextFragment(run.Text) { Position = new Position(run.X, run.Y) };
            // The fragment and its single segment carry the RUN's page box —
            // the fragment's right border and its last segment's right
            // border are the same drawn edge.
            var runRect = new Rectangle(run.X, run.Y, run.X + run.W, run.Y + run.H);
            frag.Rectangle = runRect;
            frag.Segments[1].Rectangle = runRect;
            return frag;
        }));
        bt.cells.Add(new AbsorbedCell
        {
            Text = cellText, Rect = cellRect, TextFragments = AbsorbedCell.ToCollection(frags),
            ColSpan = bt.spanning ? 1 : cTo - cFrom + 1,
        });
        return true;
    }
}
