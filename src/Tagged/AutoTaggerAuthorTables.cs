using System;
using System.Collections.Generic;
using System.Linq;
using Aspose.Pdf.LogicalStructure;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // The text of two rows of an author's table, or of two of its columns, overlaps by no more than this (points):
    // rows and columns that stand apart make a grid.
    private const double AuthorCellOverlap = 1.0;
    // How much of its size a line's text stands over the foot of its box.
    private const double AuthorTextHeight = 0.8;

    /// <summary>Read, before retagging replaces it, the tables the author tagged: per page, the grid each table's rows and
    /// cells make where their text stands. Retagging rebuilds the structure from the layout, and a table set with no rules,
    /// its cells of two lines, reads from the layout as fragments and loose lines; what the author says is a table of so
    /// many rows and cells is one. A table is taken where every row has the same number of cells, none spanning, and on the
    /// page its rows stand one under another and its columns side by side; any other is left to the layout.</summary>
    private static Dictionary<int, List<(Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)>> CollectAuthorTables(IEnumerable<StructureElement> top)
    {
        var grids = new Dictionary<int, List<(Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)>>();
        var pending = new Stack<StructureElement>(top);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (TagOf(element) == "Table")
            {
                // (a table within a cell of it is the cell's content)
                foreach (var (page, grid) in AuthorGrids(element))
                {
                    if (!grids.TryGetValue(page, out var onPage)) grids[page] = onPage = [];
                    onPage.Add(grid);
                }
                continue;
            }
            foreach (var child in element.ChildElements.OfType<StructureElement>()) pending.Push(child);
        }
        return grids;
    }

    private static bool RegionsMeet(Rectangle a, Rectangle b) => a.LLX < b.URX && b.LLX < a.URX && a.LLY < b.URY && b.LLY < a.URY;

    private static string TagOf(StructureElement element) => element.StructureType?.Tag ?? element.S.Name;

    /// <summary>The grids an author's table makes, one for each page it stands on; none when its rows are not all of as
    /// many cells, or a cell spans.</summary>
    private static IEnumerable<(int Page, (Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) Grid)> AuthorGrids(StructureElement table)
    {
        var rows = table.ChildElements.OfType<StructureElement>()
            .SelectMany(r => TagOf(r) is "THead" or "TBody" or "TFoot" ? r.ChildElements.OfType<StructureElement>() : [r])
            .Where(r => TagOf(r) == "TR")
            .Select(r => r.ChildElements.OfType<StructureElement>().Where(c => TagOf(c) is "TD" or "TH").ToList()).ToList();
        if (rows.Count < 2 || rows[0].Count < 2 || rows.Any(r => r.Count != rows[0].Count) || rows.SelectMany(r => r).Any(Spans)) yield break;
        // Where each cell's text stands, page by page.
        var boxes = rows.Select(r => r.Select(CellBoxes).ToList()).ToList();
        foreach (var page in boxes.SelectMany(r => r).SelectMany(c => c.Keys).Distinct().OrderBy(p => p))
        {
            var onPage = boxes.Select(r => r.Select(c => c.TryGetValue(page, out var box) ? box : null).ToList()).Where(r => r.Any(c => c is not null)).ToList();
            if (GridOf(onPage) is { } grid) yield return (page, grid);
        }
    }

    private static bool Spans(StructureElement cell)
    {
        var attributes = cell.Attributes.GetAttributes(AttributeOwnerStandard.Table);
        return attributes.GetAttribute(AttributeKey.ColSpan)?.GetNumberValue() > 1 || attributes.GetAttribute(AttributeKey.RowSpan)?.GetNumberValue() > 1;
    }

    /// <summary>The box of a cell's text on each page it stands on.</summary>
    private static Dictionary<int, Rectangle> CellBoxes(StructureElement cell)
    {
        var boxes = new Dictionary<int, Rectangle>();
        foreach (var item in cell.GetMarkedContent(true))
        {
            if (item.Kind != MarkedContentKind.Text || item.Page is null || item.Text.Trim().Length == 0 || item.Rectangle.Width <= 0) continue;
            // (the text stands in the lower part of its line's box: the leading over it is no part of the cell's text, and
            // would reach the line over the table)
            var (at, box0) = (item.Page.Number, item.Rectangle);
            var r = new Rectangle(box0.LLX, box0.LLY, box0.URX, item.FontSize > 0 ? Math.Min(box0.URY, box0.LLY + AuthorTextHeight * item.FontSize) : box0.URY);
            boxes[at] = boxes.TryGetValue(at, out var box)
                ? new Rectangle(Math.Min(box.LLX, r.LLX), Math.Min(box.LLY, r.LLY), Math.Max(box.URX, r.URX), Math.Max(box.URY, r.URY))
                : new Rectangle(r.LLX, r.LLY, r.URX, r.URY);
        }
        return boxes;
    }

    /// <summary>The grid of a table's rows on one page, each row its cells' boxes (null: an empty cell); null when the
    /// rows do not stand one under another, or the columns side by side, each holding text.</summary>
    private static (Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)? GridOf(List<List<Rectangle?>> rows)
    {
        if (rows.Count < 2) return null;
        var cols = rows[0].Count;
        var filled = Enumerable.Range(0, cols).Select(c => rows.Select(r => r[c]).OfType<Rectangle>().ToList()).ToList();
        if (filled.Any(c => c.Count == 0)) return null;
        var (lefts, rights) = (filled.Select(c => c.Min(b => b.LLX)).ToList(), filled.Select(c => c.Max(b => b.URX)).ToList());
        var (tops, feet) = (rows.Select(r => r.OfType<Rectangle>().Max(b => b.URY)).ToList(), rows.Select(r => r.OfType<Rectangle>().Min(b => b.LLY)).ToList());
        if (Enumerable.Range(1, cols - 1).Any(c => lefts[c] < rights[c - 1] - AuthorCellOverlap)
            || Enumerable.Range(1, rows.Count - 1).Any(r => tops[r] > feet[r - 1] + AuthorCellOverlap)) return null;
        // (an edge between two columns, or two rows, runs midway between their text)
        var colX = new List<double> { lefts[0] };
        colX.AddRange(Enumerable.Range(1, cols - 1).Select(c => (rights[c - 1] + lefts[c]) / 2));
        colX.Add(rights[^1]);
        var rowY = new List<double> { feet[^1] };
        rowY.AddRange(Enumerable.Range(1, rows.Count - 1).Reverse().Select(r => (tops[r] + feet[r - 1]) / 2));
        rowY.Add(tops[0]);
        return (new Rectangle(colX[0], rowY[0], colX[^1], rowY[^1]), rows.Count, cols, colX, rowY);
    }
}
