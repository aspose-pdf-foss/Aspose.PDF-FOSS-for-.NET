using System;
using System.Collections.Generic;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    private const double FbUaCellSpacingPx = 2.0;             // a separated-border table's default cellspacing
    private const double FbUaCellPaddingPx = 1.0;             // …and cellpadding

    /// <summary>A row opened inside an open row closes that row first (the HTML tree builder's rule for
    /// a `tr` start tag in a row): the inner row and what follows it in the outer one stand after the
    /// outer row as its siblings, so a template's doubled `&lt;tr&gt;&lt;tr&gt;` keeps its row.</summary>
    private static void FbCloseRowsOpenedInRows(HtmlNode node)
    {
        for (var i = 0; i < node.Children.Count; i++)
        {
            var c = node.Children[i];
            if (c.Tag == "tr")
            {
                var inner = c.Children.FindIndex(k => k.Tag == "tr");
                if (inner >= 0)
                {
                    var moved = c.Children.GetRange(inner, c.Children.Count - inner);
                    c.Children.RemoveRange(inner, moved.Count);
                    foreach (var m in moved) m.Parent = node;
                    node.Children.InsertRange(i + 1, moved);
                }
            }
            FbCloseRowsOpenedInRows(c);
        }
    }

    /// <summary>Cells written straight into a table or a row group - a `thead` of `th` with no `tr` - stand in a
    /// row of their own, each run of them one row (the HTML tree builder opens the row the markup left out).</summary>
    private static void FbRowsForStrayCells(HtmlNode node)
    {
        if (node.Tag is "table" or "thead" or "tbody" or "tfoot")
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                if (node.Children[i].Tag is not ("td" or "th")) continue;
                var end = i;
                // (the white space between two cells goes into the row with them)
                while (end < node.Children.Count && (node.Children[end].Tag is "td" or "th" || (node.Children[end].Tag.Length == 0 && node.Children[end].Text.Trim().Length == 0))) end++;
                var row = new HtmlNode { Tag = "tr", Parent = node };
                row.Children.AddRange(node.Children.GetRange(i, end - i));
                foreach (var cell in row.Children) cell.Parent = row;
                node.Children.RemoveRange(i, end - i);
                node.Children.Insert(i, row);
                node.FbElements = null;                        // (its children are others now, whatever their number)
            }
        }
        foreach (var c in node.Children) FbRowsForStrayCells(c);
    }

    /// <summary>A laid-out table's grid: the column lines, the row tops, the collapsed border width
    /// and each cell's border sides, for the border painter.</summary>
    private sealed class FbTableGrid
    {
        public double[] Gx = Array.Empty<double>();           // nCols + 1 grid lines (collapsed) / cell box edges
        public double[] RowTop = Array.Empty<double>();       // nRows + 1 (the last = the rows' bottom)
        public double[] RowMin = Array.Empty<double>();       // per row: the band its <tr> height declares (0 = none)
        public double B;                                      // the collapsed border width (pt)
        public double SpacingX;                               // the gap between two cells of a row (a separated table's)
#pragma warning disable S3218 // data-only nested type: its members are always reached through an instance
        public string Rgb = "0 0 0";
        public double X0, X1;                                 // the table box, the horizontals are clipped to it
        public bool Collapsed;
        public List<FbTableCell>[] Rows = Array.Empty<List<FbTableCell>>();
#pragma warning restore S3218
        public bool[] ChargedTop = Array.Empty<bool>();       // per row: the boundary border above is in its band
        public bool[] ChargedBottom = Array.Empty<bool>();    // per row: the boundary border below is in its band
        public void Shift(double dx, double dy)
        {
            for (var i = 0; i < Gx.Length; i++) Gx[i] += dx;
            for (var i = 0; i < RowTop.Length; i++) RowTop[i] += dy;
            X0 += dx; X1 += dx;
        }
    }

    private sealed class FbTableCell
    {
        public int Col;
        public int Span = 1;                                  // colspan: the grid columns the cell covers
        public int Group;                                     // the row group (thead / tbody / tfoot / none) index
        public bool Head;                                     // …a thead's (it repeats atop each later sheet the body runs onto)
        public HtmlNode Node = null!;
        public FbBoxProps P = null!;
        public FbStyle St = null!;
        public bool Top, Right, Bottom, Left;
#pragma warning restore S3218
        public bool Bordered => Top || Right || Bottom || Left;
    }

    /// <summary>An in-flow table at the given top: its declared width is its border box, else it
    /// shrinks to its columns (capped at the containing block), at the containing block's left after
    /// its margin-left.</summary>
    private static FbBox FbLayoutTable(FbState fb, HtmlNode el, FbStyle st, FbBoxProps p, double cbX, double cbW, double top)
    {
        FbApplyTableBorderAttr(el, p);
        var box = new FbBox { Node = el, St = st, P = p, IsBfc = true, IsTable = true };
        box.W = p.WidthAuto ? 0 : p.WidthPt;
        box.X = cbX + p.Margin.L;
        // (a declared width between auto side margins stands centred in the containing block, as a block's does)
        if (box.W > 0 && p.MarginLeftAuto && p.MarginRightAuto && !FbIsTrialWidth(cbW)) box.X = cbX + Math.Max(0, (cbW - box.W) / 2);
        box.Y = top;
        FbLayoutTableInto(fb, box, cbW);
        return box;
    }

    /// <summary>A `border=N` attribute on a table with no CSS border is its 1-px-per-unit frame.</summary>
    private static void FbApplyTableBorderAttr(HtmlNode el, FbBoxProps p)
    {
        if (p.HasVisibleBorder || el.Attrs is null || !el.Attrs.TryGetValue("border", out var b)) return;
        if (!double.TryParse(b.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) || n <= 0) return;
        p.Border.T = p.Border.R = p.Border.B = p.Border.L = n * FbPxPt;
    }

    /// <summary>Lay the table's rows and columns out into a box whose position is set (its width
    /// when declared): collapsed borders share the grid lines, separated ones space the cell boxes.</summary>
    private static void FbLayoutTableInto(FbState fb, FbBox box, double cbW)
    {
        var el = box.Node!;
        var collapsed = (FbDecl(fb, el, "border-collapse") ?? "").Trim().Equals("collapse", StringComparison.OrdinalIgnoreCase);
        var (spacingX, spacing) = collapsed ? (0.0, 0.0) : FbTableSpacingPt(fb, el);
        var cellPad = FbTableAttrPx(el, "cellpadding", FbUaCellPaddingPx) * FbPxPt;
        var rows = FbTableRows(fb, el, box.St, box.W, cellPad, out var rowMins);
        var nCols = 0;
        foreach (var r in rows) foreach (var c in r) nCols = Math.Max(nCols, c.Col + c.Span);
        if (nCols == 0 || rows.Count == 0) { box.H = box.P.ChromeV; if (box.W <= 0) { box.W = box.P.ChromeH; } return; }
        var grid = new FbTableGrid { Rows = rows.ToArray(), RowMin = rowMins.ToArray(), Collapsed = collapsed, SpacingX = spacingX };
        grid.B = collapsed ? FbCollapsedBorderPt(rows) : 0;
        grid.Rgb = FbGridRgb(rows);
        var b = grid.B;
        var tb = box.P.Border.L;
        var bases = FbColumnBases(fb, rows, nCols, collapsed ? b : 0);
        var sum = 0.0;
        foreach (var v in bases) sum += v;
        // the box: the declared width, else the columns' sum inside the chrome (capped at the container)
        double chrome;
        if (collapsed) chrome = tb > 0 ? 2 * tb : b;
        else chrome = 2 * tb + (nCols + 1) * spacingX;
        if (box.W <= 0) box.W = Math.Min(sum + chrome, Math.Max(cbW - box.P.Margin.H, chrome));
        var span = box.W - chrome;
        var widths = FbColumnWidths(rows, bases, sum, span);
        // (the column claim's: the calibrated claims keep their proportional share)
        if (fb.columns && sum > span + FbEpsilon) FbOverfullColumnWidths(fb, rows, bases, widths, span, collapsed ? b : 0);
        grid.Gx = new double[nCols + 1];
        var collapsedLead = tb > 0 ? tb : b / 2;
        grid.Gx[0] = box.X + (collapsed ? collapsedLead : tb + spacingX);
        for (var c = 0; c < nCols; c++)
            grid.Gx[c + 1] = grid.Gx[c] + widths[c] + (collapsed ? 0 : spacingX);
        grid.X0 = box.X; grid.X1 = box.X + box.W;
        FbChargeRowBorders(grid);
        FbLayoutTableRows(fb, box, grid, spacing, tb);
        FbStretchRowsToStatedHeight(fb, box, grid, spacing, tb);
        box.Grid = grid;
    }

    /// <summary>The column claim: a separated table that states a height taller than its rows shares the rest
    /// among them, each row's band that much higher (a bar of one row 100 px high, whatever its text).</summary>
    private static void FbStretchRowsToStatedHeight(FbState fb, FbBox box, FbTableGrid grid, double spacing, double tb)
    {
        var n = grid.Rows.Length;
        if (!fb.columns || grid.Collapsed || box.P.HeightAuto || n == 0 || grid.RowTop.Length != n + 1) return;
        var extra = box.P.HeightPt - box.H;
        if (extra <= FbEpsilon) return;
        for (var r = 0; r < n; r++)
            grid.RowMin[r] = grid.RowTop[r + 1] - grid.RowTop[r] - (r < n - 1 ? spacing : 0) + extra / n;
        box.Kids.Clear();
        FbLayoutTableRows(fb, box, grid, spacing, tb);
    }

    /// <summary>The gaps between the cells of a separated table, across and down, in pt: the sheet's
    /// `border-spacing` under the column claim (one length for both, or the horizontal then the vertical),
    /// else the table's cellspacing attribute, else the UA's 2 px.</summary>
    private static (double X, double Y) FbTableSpacingPt(FbState fb, HtmlNode el)
    {
        if (fb.columns && FbDecl(fb, el, "border-spacing") is { Length: > 0 } decl)
        {
            var parts = decl.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is 1 or 2 && FbSizePt(parts[0], 0) is { } x && FbSizePt(parts[^1], 0) is { } y) return (x, y);
        }
        var attr = FbTableAttrPx(el, "cellspacing", FbUaCellSpacingPx) * FbPxPt;
        return (attr, attr);
    }

    /// <summary>The columns' widths in the table's span: each its share of the bases; when the bases
    /// overfill or underfill the span, a column a cell sizes (a percentage or a length) keeps its width
    /// and the auto columns share what is left - a long auto cell must not squeeze the sized columns
    /// away, and a wide table's spare width goes to its auto columns (a 37 mm label column of a
    /// full-width detail table stays 37 mm, its value column takes the rest).</summary>
    private static double[] FbColumnWidths(List<List<FbTableCell>> rows, double[] bases, double sum, double span)
    {
        var n = bases.Length;
        var widths = new double[n];
        var sized = new bool[n];
        foreach (var row in rows)
            foreach (var cell in row)
                if (cell.Span == 1 && cell.Col < n && !cell.P.WidthAuto) sized[cell.Col] = true;
        double sizedSum = 0, autoSum = 0;
        for (var c = 0; c < n; c++)
            if (sized[c]) sizedSum += bases[c]; else autoSum += bases[c];
        var keepSized = Math.Abs(sum - span) > FbEpsilon && autoSum > 0 && sizedSum > 0 && sizedSum < span;
        for (var c = 0; c < n; c++)
        {
            if (keepSized) widths[c] = sized[c] ? bases[c] : bases[c] * (span - sizedSum) / autoSum;
            else widths[c] = sum > 0 ? bases[c] * span / sum : span / n;
        }
        return widths;
    }

    private static double FbTableAttrPx(HtmlNode el, string attr, double fallbackPx)
    {
        if (el.Attrs is not null && el.Attrs.TryGetValue(attr, out var v)
            && double.TryParse(v.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0)
            return n;
        return fallbackPx;
    }

    /// <summary>The rows' bands: each row's cells lay out in their content boxes, the band is the
    /// tallest cell plus the boundary borders charged to the row; the table's height follows. In the
    /// column claims a head row group (`thead`) repeats atop each later sheet the rows run onto, as
    /// the browsers print a table's head.</summary>
    private static void FbLayoutTableRows(FbState fb, FbBox box, FbTableGrid grid, double spacing, double tb)
    {
        var rows = grid.Rows;
        var heads = fb.columns ? FbHeadRowCount(rows) : 0;
        var laid = new List<int>(rows.Length);                // the grid row each laid row is (a repeated head row again)
        var tops = new List<double>(rows.Length + 1);
        var collapsedEdge = tb > 0 ? tb : 0;
        var y = box.Y + (grid.Collapsed ? collapsedEdge : tb + spacing);
        var lastPage = FbPageOf(fb, y).page;
        for (var r = 0; r < rows.Length; r++)
        {
            var kidsBefore = box.Kids.Count;
            var next = FbLayoutTableRow(fb, box, grid, r, y, spacing, out var top);
            var page = FbPageOf(fb, top).page;
            if (heads > 0 && r >= heads && page > lastPage && top - FbPageBottom(fb, page - 1) <= FbEpsilon)
            {
                box.Kids.RemoveRange(kidsBefore, box.Kids.Count - kidsBefore);
                next = top;
                for (var h = 0; h < heads; h++)
                {
                    next = FbLayoutTableRow(fb, box, grid, h, next, spacing, out var headTop);
                    laid.Add(h);
                    tops.Add(headTop);
                }
                next = FbLayoutTableRow(fb, box, grid, r, next, spacing, out top);
            }
            lastPage = FbPageOf(fb, top).page;
            laid.Add(r);
            tops.Add(top);
            y = next;
        }
        if (laid.Count > rows.Length) FbRepeatGridRows(grid, laid);
        tops.Add(y - (grid.Collapsed ? 0 : spacing));
        grid.RowTop = tops.ToArray();
        var separateTail = tb + (rows.Length == 0 ? spacing : 0);
        box.H = y - box.Y + (grid.Collapsed ? collapsedEdge : separateTail);
        if (grid.Collapsed && tb == 0 && FbAnyBottomBorder(rows[^1])) box.H += grid.B / 2;
    }

    /// <summary>Lay grid row r out at a y: a row that straddles the sheet's bottom moves whole to the
    /// next sheet (its lines would otherwise jump there one cell at a time and stretch the band across
    /// the cut). Returns the y after it; top = where its band starts.</summary>
    private static double FbLayoutTableRow(FbState fb, FbBox box, FbTableGrid grid, int r, double y, double spacing, out double top)
    {
        var b = grid.B;
        var above = grid.ChargedTop[r] ? b : 0;
        var kidsBefore = box.Kids.Count;
        var band = FbLayoutTableRowAt(fb, box, grid, grid.Rows[r], y + above, spacing, grid.RowMin[r]);
        var pageBottom = FbPageBottom(fb, FbPageOf(fb, y).page);
        if (y < pageBottom - FbEpsilon && y + above + band > pageBottom + FbEpsilon && band <= fb.laterPageStep)
        {
            box.Kids.RemoveRange(kidsBefore, box.Kids.Count - kidsBefore);
            y = pageBottom;
            band = FbLayoutTableRowAt(fb, box, grid, grid.Rows[r], y + above, spacing, grid.RowMin[r]);
        }
        top = y;
        band = Math.Max(band, grid.RowMin[r]);                // (a <tr> height is the band's floor)
        return y + above + band + (grid.ChargedBottom[r] ? b : 0) + (grid.Collapsed ? 0 : spacing);
    }

    /// <summary>The rows of the table's leading head row group.</summary>
    private static int FbHeadRowCount(List<FbTableCell>[] rows)
    {
        var n = 0;
        while (n < rows.Length && rows[n].Count > 0 && rows[n][0].Head) n++;
        return n < rows.Length ? n : 0;
    }

    /// <summary>The grid's rows as laid, a repeated head row once more at each place it was laid.</summary>
    private static void FbRepeatGridRows(FbTableGrid grid, List<int> laid)
    {
        var rows = new List<FbTableCell>[laid.Count];
        var mins = new double[laid.Count];
        var chargedTop = new bool[laid.Count];
        var chargedBottom = new bool[laid.Count];
        for (var i = 0; i < laid.Count; i++)
        {
            var r = laid[i];
            rows[i] = grid.Rows[r];
            mins[i] = grid.RowMin[r];
            chargedTop[i] = grid.ChargedTop[r];
            chargedBottom[i] = grid.ChargedBottom[r];
        }
        grid.Rows = rows;
        grid.RowMin = mins;
        grid.ChargedTop = chargedTop;
        grid.ChargedBottom = chargedBottom;
    }

    /// <summary>Lay one row's cells out with their content tops at a y: each cell's box is added to
    /// the table's kids; the tallest cell (or the row's declared height) is the band. In the column
    /// claims a cell that states `vertical-align: middle` or `bottom` (or a valign) sets its content in
    /// the band's middle or at its foot.</summary>
    private static double FbLayoutTableRowAt(FbState fb, FbBox box, FbTableGrid grid, List<FbTableCell> row, double top, double spacing, double rowMin)
    {
        var b = grid.B;
        var band = 0.0;
        var aligned = new List<(FbBox cell, double content, double share)>();
        var laid = new List<FbBox>(row.Count);
        foreach (var cell in row)
        {
            var leftInset = grid.Collapsed && cell.Left ? b / 2 : 0;
            var rightInset = grid.Collapsed && cell.Right ? b / 2 : 0;
            var cellW = grid.Gx[cell.Col + cell.Span] - grid.Gx[cell.Col] - (grid.Collapsed ? 0 : grid.SpacingX) - leftInset - rightInset;
            var cellProps = new FbBoxProps { Pad = cell.P.Pad, BgRgb = grid.Collapsed ? null : cell.P.BgRgb, HeightAuto = cell.P.HeightAuto, HeightPt = cell.P.HeightPt };
            // (the column claim: a cell of a separated table keeps its own border, drawn round its box)
            if (fb.columns && !grid.Collapsed && cell.P.HasVisibleBorder)
            {
                cellProps.Border = cell.P.Border;
                cellProps.BorderRgb = cell.P.BorderRgb;
                cellProps.BorderStyles = cell.P.BorderStyles;
                cellProps.BorderSideRgb = cell.P.BorderSideRgb;
            }
            var cb = new FbBox { Node = cell.Node, St = cell.St, P = cellProps, IsBfc = true, X = grid.Gx[cell.Col] + leftInset, Y = top, W = cellW };
            var cursor = cb.ContentY;
            // (a positioned cell is the containing block of the boxes its content positions)
            if (cell.P.Positioned) fb.positioned.Push(cb);
            FbLayoutChildren(fb, cb, cell.Node, cell.St, cb.ContentX, cb.ContentW, ref cursor, new FbBfc());
            if (cell.P.Positioned) fb.positioned.Pop();
            var contentH = cursor - cb.ContentY;
            if (fb.columns && FbCellAlignShare(fb, cell.Node) is var share and > 0) aligned.Add((cb, contentH, share));
            if (!cell.P.HeightAuto) contentH = Math.Max(contentH, cell.P.HeightPt);
            cb.H = cellProps.ChromeV + contentH;
            FbSettlePendingPlacements(fb, cb);
            box.Kids.Add(cb);
            laid.Add(cb);
            band = Math.Max(band, cb.H);
        }
        band = Math.Max(band, rowMin);
        // (the column claim: every cell of a row is the row's band high - an empty cell's ground and border too)
        if (fb.columns) foreach (var cb in laid) cb.H = band;
        foreach (var (cell, content, share) in aligned)
        {
            var dy = (band - cell.P.ChromeV - content) * share;
            if (dy <= FbEpsilon) continue;
            foreach (var l in cell.Lines) l.Y += dy;
            foreach (var k in cell.Kids) FbShift(k, 0, dy);
        }
        return band;
    }

    /// <summary>The share of a cell's spare band height above its content: none for `vertical-align: top` (or
    /// baseline, or valign top), all of it for bottom, a half for middle - the browsers' own, as a cell's value
    /// runs down from its row and its row group (the UA sheet's `tbody { vertical-align: middle }`, the rows and
    /// cells inheriting it) - the cell's own value or valign first, then its row's, then its row group's.</summary>
    private static double FbCellAlignShare(FbState fb, HtmlNode td)
    {
        var align = "";
        for (var (el, depth) = (td, 0); el is not null && el.Tag != "table" && depth < FbCellAlignLevels && align.Length == 0; (el, depth) = (el.Parent, depth + 1))
        {
            align = (FbDecl(fb, el, "vertical-align") ?? "").Trim();
            if (align.Length == 0 && el.Attrs is not null && el.Attrs.TryGetValue("valign", out var v)) align = v.Trim();
            if (el.Tag is "tbody" or "thead" or "tfoot") break;
        }
        return align.ToLowerInvariant() switch
        {
            "top" or "baseline" or "text-top" => 0,
            "bottom" or "text-bottom" => 1,
            _ => 0.5,
        };
    }

    private const int FbCellAlignLevels = 3;   // the cell, its row, its row group

    private static bool FbAnyBottomBorder(List<FbTableCell> row)
    {
        foreach (var c in row) if (c.Bottom) return true;
        return false;
    }

    /// <summary>Which row carries each boundary border of a collapsed grid: the table's own frame
    /// is nobody's; a border at a row-group boundary is charged to the row below; inside a group it
    /// is charged to the row that declares it, and to the row above when both do.</summary>
    private static void FbChargeRowBorders(FbTableGrid grid)
    {
        var rows = grid.Rows;
        grid.ChargedTop = new bool[rows.Length];
        grid.ChargedBottom = new bool[rows.Length];
        if (!grid.Collapsed) return;
        for (var j = 0; j <= rows.Length; j++)
        {
            var belowDeclares = j < rows.Length && FbAnyTopBorder(rows[j]);
            var aboveDeclares = j > 0 && FbAnyBottomBorder(rows[j - 1]);
            if (!belowDeclares && !aboveDeclares) continue;
            if (j == 0) { grid.ChargedTop[0] = true; continue; }
            if (j == rows.Length) continue;                   // the last row's own bottom border: half a width past the box
            var groupBoundary = rows[j][0].Group != rows[j - 1][0].Group;
            if (groupBoundary || (belowDeclares && !aboveDeclares)) grid.ChargedTop[j] = true;
            else grid.ChargedBottom[j - 1] = true;
        }
    }

    private static bool FbAnyTopBorder(List<FbTableCell> row)
    {
        foreach (var c in row) if (c.Top) return true;
        return false;
    }

    /// <summary>The rows of a table as cells with their column, row group, style, box props and
    /// border sides (a cell's font is the table's unless it states its own; a cell without a
    /// padding declaration takes the table's cellpadding).</summary>
    private static List<List<FbTableCell>> FbTableRows(FbState fb, HtmlNode table, FbStyle tableSt, double tableW, double cellPad, out List<double> rowMins)
    {
        var rows = new List<List<FbTableCell>>();
        var mins = new List<double>();
        var group = 0;
        var collapsedGrid = (FbDecl(fb, table, "border-collapse") ?? "").Trim().Equals("collapse", StringComparison.OrdinalIgnoreCase);
        void Walk(HtmlNode n, FbStyle st, int g, bool head, string? groupBg)
        {
            foreach (var c in n.Children)
            {
                if (c.Tag == "tr")
                {
                    var cells = new List<FbTableCell>();
                    var rst = FbStyleOf(fb, c, st);
                    var rowProps = FbPropsOf(fb, c, tableW);
                    var col = 0;
                    foreach (var td in c.Children)
                    {
                        if (td.Tag is not ("td" or "th")) continue;
                        var cellSt = FbStyleOf(fb, td, rst);
                        var p = FbPropsOf(fb, td, tableW, 0, cellSt.Px);
                        if (p.Display == "none") continue;
                        if (!p.PadDeclared) p.Pad.T = p.Pad.R = p.Pad.B = p.Pad.L = cellPad;
                        // (the column claim: a row's ground, or its row group's, is its cells' where they state none)
                        if (fb.columns) p.BgRgb ??= rowProps.BgRgb ?? groupBg;
                        // (probed on the factsheet grid: a cell's PERCENT padding resolves to nothing -
                        //  its rows pitch at the line box plus the collapsed border)
                        else if ((FbDecl(fb, td, "padding") ?? "").Contains('%')) p.Pad.T = p.Pad.R = p.Pad.B = p.Pad.L = 0;
                        // (a row's own border is drawn where the borders collapse: each of its cells carries it -
                        //  `table tbody tr { border-bottom-width: 1pt; border-bottom-style: solid }` rules the rows)
                        if (collapsedGrid && !p.HasVisibleBorder && (rowProps.Border.T > 0 || rowProps.Border.B > 0))
                        {
                            p.Border.T = rowProps.Border.T;
                            p.Border.B = rowProps.Border.B;
                            p.BorderRgb = rowProps.BorderRgb;
                        }
                        var span = td.Attrs is not null && td.Attrs.TryGetValue("colspan", out var cs) && int.TryParse(cs.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var csn) && csn > 1 ? csn : 1;
                        cells.Add(new FbTableCell
                        {
                            Col = col, Span = span, Group = g, Head = head, Node = td, P = p, St = cellSt,
                            Top = p.Border.T > 0, Right = p.Border.R > 0, Bottom = p.Border.B > 0, Left = p.Border.L > 0,
                        });
                        col += span;
                    }
                    if (cells.Count > 0) { rows.Add(cells); mins.Add(rowProps.HeightAuto ? 0 : rowProps.HeightPt); }
                }
                else if (c.Tag is "thead" or "tbody" or "tfoot") Walk(c, FbStyleOf(fb, c, st), ++group, c.Tag == "thead", FbPropsOf(fb, c, tableW).BgRgb);
            }
        }
        Walk(table, tableSt, 0, false, null);
        if (fb.columns) FbApplyColWidths(fb, table, tableW, rows);
        rowMins = mins;
        return rows;
    }

    /// <summary>The column claim: a width a `col` element states is its column's - each cell of that column
    /// that states none of its own takes it (its padding inside), so a first column of empty cells still
    /// stands as wide as its `col` says.</summary>
    private static void FbApplyColWidths(FbState fb, HtmlNode table, double tableW, List<List<FbTableCell>> rows)
    {
        var widths = new List<double?>();
        void Read(HtmlNode n)
        {
            foreach (var c in n.Children)
            {
                if (c.Tag == "colgroup") { Read(c); continue; }
                if (c.Tag != "col") continue;
                var decl = FbDecl(fb, c, "width");
                if (string.IsNullOrEmpty(decl) && c.Attrs is not null && c.Attrs.TryGetValue("width", out var attr)) decl = attr;
                var width = string.IsNullOrEmpty(decl) ? null : FbSizePt(decl, tableW);
                var span = c.Attrs is not null && c.Attrs.TryGetValue("span", out var sp) && int.TryParse(sp.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var spn) && spn > 0 ? spn : 1;
                for (var i = 0; i < span; i++) widths.Add(width);
            }
        }
        Read(table);
        if (widths.Count == 0) return;
        foreach (var row in rows)
            foreach (var cell in row)
            {
                if (cell.Span != 1 || cell.Col >= widths.Count || !cell.P.WidthAuto || widths[cell.Col] is not { } width || width <= 0) continue;
                cell.P.WidthAuto = false;
                cell.P.WidthPt = Math.Max(0, width - cell.P.Pad.H);
            }
    }

    /// <summary>The collapsed border width: the widest border any cell declares.</summary>
    private static double FbCollapsedBorderPt(List<List<FbTableCell>> rows)
    {
        var b = 0.0;
        foreach (var row in rows)
            foreach (var border in row.Select(cell => cell.P).Select(p => p.Border))
                b = Math.Max(b, Math.Max(Math.Max(border.L, border.R), Math.Max(border.T, border.B)));
        return b;
    }

    private static string FbGridRgb(List<List<FbTableCell>> rows)
    {
        foreach (var row in rows)
            foreach (var cell in row)
                if (cell.Bordered) return cell.P.BorderRgb;
        return "0 0 0";
    }

    /// <summary>Column bases: the widest cell of the column - its declared width when it states
    /// one, else its content on one line - plus that cell's horizontal padding, plus the collapsed
    /// border for a bordered cell.</summary>
    private static double[] FbColumnBases(FbState fb, List<List<FbTableCell>> rows, int nCols, double b)
    {
        var bases = new double[nCols];
        foreach (var row in rows)
            foreach (var cell in row)
            {
                if (cell.Col >= nCols || cell.Span > 1) continue;    // (a spanning cell sizes no single column)
                // (the column claim: a declared width is no narrower than an unwrapped label's line)
                var content = cell.P.WidthAuto ? FbMaxContentPt(fb, cell.Node, cell.St)
                    : fb.columns && cell.St.Nowrap ? Math.Max(cell.P.WidthPt, FbMaxContentPt(fb, cell.Node, cell.St)) : cell.P.WidthPt;
                // (a separated table's cell is as wide as its content, padding and its own border - the column claim's)
                var ownBorder = fb.columns && b <= 0 ? cell.P.Border.H : 0;
                var v = content + cell.P.Pad.H + (cell.Bordered ? b + ownBorder : 0);
                if (v > bases[cell.Col]) bases[cell.Col] = v;
            }
        return bases;
    }

    /// <summary>An overfull table's columns (their widest content more than the span) give way no
    /// further than their cells' narrowest content (an unwrapped cell: its line): a column a cell sizes
    /// keeps its width (no narrower than that), the auto columns take their narrowest widths and share
    /// the span left over in proportion to how much wider each one's widest content is, as the browsers'
    /// automatic table layout does; when even the narrowest widths overfill the span, the table stands
    /// that wide.</summary>
    private static void FbOverfullColumnWidths(FbState fb, List<List<FbTableCell>> rows, double[] bases, double[] widths, double span, double b)
    {
        var n = widths.Length;
        var mins = new double[n];
        var sized = new bool[n];
        foreach (var row in rows)
            foreach (var cell in row)
            {
                if (cell.Col >= n || cell.Span > 1) continue;
                sized[cell.Col] |= !cell.P.WidthAuto;
                var content = cell.St.Nowrap ? FbMaxContentPt(fb, cell.Node, cell.St) : FbMinContent(fb, cell.Node, cell.St, new FbBoxProps());
                mins[cell.Col] = Math.Max(mins[cell.Col], content + cell.P.Pad.H + (cell.Bordered ? b : 0));
            }
        // (no column is squeezed below its narrowest content: the proportional share stands)
        var squeezed = false;
        for (var c = 0; c < n; c++) squeezed |= widths[c] < mins[c] - FbEpsilon;
        if (!squeezed) return;
        double left = span, sumRoom = 0;
        for (var c = 0; c < n; c++)
        {
            if (sized[c]) { widths[c] = Math.Max(widths[c], mins[c]); left -= widths[c]; }
            else { left -= mins[c]; sumRoom += Math.Max(0, bases[c] - mins[c]); }
        }
        var share = sumRoom > FbEpsilon ? Math.Max(0, left) / sumRoom : 0;
        for (var c = 0; c < n; c++)
            if (!sized[c]) widths[c] = mins[c] + Math.Max(0, bases[c] - mins[c]) * Math.Min(1, share);
    }

    /// <summary>The widest line a cell's content makes when nothing wraps: its content laid out in
    /// a trial width, the sized boxes and the text runs measured.</summary>
    private static double FbMaxContentPt(FbState fb, HtmlNode cell, FbStyle st)
    {
        var trial = new FbBox { Node = cell, St = st, P = new FbBoxProps(), IsBfc = true, X = 0, Y = 0, W = FbShrinkTrialWidth };
        var cursor = 0.0;
        FbLayoutChildren(fb, trial, cell, st, 0, FbShrinkTrialWidth, ref cursor, new FbBfc());
        return FbIntrinsicWidth(trial);
    }
}
