using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    /// <summary>A drawing: a cluster of painted paths and shadings read as one figure, with the
    /// box they cover. Its member operations are marked as the figure's content, as is the
    /// text standing inside the box (its labels); <see cref="Rep"/> names it among the page's figures.</summary>
    private sealed class Drawing
    {
        public Aspose.Pdf.Rectangle Box = new(0, 0, 0, 0);
        public List<int> Ops = [];
        public int Rep;
    }

    // Paths whose boxes come within this many points of each other belong to one drawing (the
    // bars of a chart stand apart; its axes join them).
    private const double DrawingGap = 12.0;
    // A drawing holds at least this many painted paths (a frame round a paragraph, an underline
    // are fewer; a bullet drawn as a square is a drawing only as its line's mark); a path smaller
    // than this many points both ways is a dot, no part of one (a line is: an axis, a rule of a diagram).
    private const int MinDrawingPaints = 6;
    private const double MinPaintSize = 2.0;
    // Fewer paths make a drawing when their outlines hold this many curves: a logo or an emblem
    // is a few shapes filled whole (a frame, a rule or a box has no curves; a rounded frame four).
    private const int MinDrawingCurves = 16;
    // Or one outline with this many edges running aslant: a triangle of a geometry figure (a rule, a frame and a box
    // have none; a formula's slashes are strokes of one each).
    private const int MinDrawingSlants = 2;
    // A drawing is at least this many points on each side, and covers less than this share of
    // the page (a page background is larger).
    private const double MinDrawingSide = 24.0;
    private const double MaxDrawingPageShare = 0.6;
    // A line inside a drawing's box running at least this share of its width, in the body size,
    // is prose; this many such lines make the box a framed or shaded text block, no drawing.
    private const double DrawingLabelShare = 0.6;
    private const int ProseLinesInDrawing = 3;
    // A diagram's label is a mark of at most this many characters ("X1", "Ym"): a line of such marks is no prose.
    private const int MaxLabelMarkChars = 3;
    // A drawing overlapping a table's region by this share of its own area is the table's ruling and shading.
    private const double DrawingInTableShare = 0.5;
    // A chart's labels stand beside its paths - the years under the axis, the unit left of it: a
    // short line within this many points of the paths, of at most this many words and no larger
    // than the text, is a label of the drawing. A caption ("Figure 1. ...") is not.
    private const double LabelReach = 30.0;
    private const int MaxLabelWords = 4;
    private static readonly System.Text.RegularExpressions.Regex CaptionStart = new(
        @"^\s*(Fig(ure)?|Table|Chart|Exhibit|Source)(?![A-Za-z])", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, RegexLimits.Timeout);

    // Or a round outline with a rule across it: a circle and its chord (a rule under a rounded frame's heading stands in
    // no round outline). The rule runs at least this share of the outline's width or height.
    private const double MinChordShare = 0.5;

    /// <summary>Whether <paramref name="rule"/> is a chord of the round outline <paramref name="round"/>: a rule - thin,
    /// straight along the page or up it - standing within the outline's box and running a fair share of it.</summary>
    private static bool Chord(ContentOp rule, ContentOp round)
    {
        if (!round.Round || rule.Curves > 0 || rule.Slants > 0 || ReferenceEquals(rule, round)) return false;
        var (wide, tall) = (rule.Urx - rule.Llx, rule.Ury - rule.Lly);
        if (Math.Min(wide, tall) >= MinPaintSize) return false;
        return rule.Llx >= round.Llx - MinPaintSize && rule.Urx <= round.Urx + MinPaintSize && rule.Lly >= round.Lly - MinPaintSize && rule.Ury <= round.Ury + MinPaintSize
               && (wide >= MinChordShare * (round.Urx - round.Llx) || tall >= MinChordShare * (round.Ury - round.Lly));
    }

    /// <summary>The box of a painted shape to the point: what names it among the shapes pages repeat.</summary>
    private static (int, int, int, int) ShapeAt(ContentOp op)
        => ((int)Math.Round(op.Llx), (int)Math.Round(op.Lly), (int)Math.Round(op.Urx), (int)Math.Round(op.Ury));

    private static bool Repeated(PageWork pw, ContentOp op) => pw.RepeatedShapes.Count > 0 && pw.RepeatedShapes.Contains(ShapeAt(op));

    /// <summary>Notes, for each page, the shapes it paints where other pages paint the same, behind their text: outlines
    /// curved or aslant (no rule or box) standing at one place on <see cref="MinStampedPages"/> pages or more, a line of
    /// the page's text running through them and on past them on as many - a watermark's letters. They are kept apart
    /// from what each page draws of its own: reaching into a page's figures, they would join them all into one drawing
    /// the size of the page, which is none. A figure the pages repeat is not run through by their lines: it stays whole.</summary>
    private static void MarkRepeatedShapes(List<PageWork> pages, List<(Page Page, List<Line> Lines)> pageLines)
    {
        var seen = new Dictionary<(int, int, int, int), int>();
        for (var i = 0; i < pages.Count; i++)
        {
            var lines = pageLines[i].Lines.Where(l => l.Running == 0 && l.Frags.Count > 0).ToList();
            foreach (var shape in pages[i].Ops.Where(o => o.Kind == ContentOpKind.PathPaint && !o.Unseen && o.Fill is not null && (o.Curves > 0 || o.Slants > 0)
                                                          && lines.Any(l => RunsThrough(l, o))).Select(ShapeAt).Distinct())
                seen[shape] = seen.TryGetValue(shape, out var n) ? n + 1 : 1;
        }
        if (!seen.Values.Any(n => n >= MinStampedPages)) return;
        foreach (var pw in pages)
            pw.RepeatedShapes = pw.Ops.Where(o => o.Kind == ContentOpKind.PathPaint).Select(ShapeAt).Where(s => seen.TryGetValue(s, out var n) && n >= MinStampedPages).ToHashSet();
    }

    /// <summary>Whether a line of text runs through a shape and on past it: its middle within the shape's height, its
    /// text reaching over the shape and beyond one of its sides.</summary>
    private static bool RunsThrough(Line line, ContentOp shape)
    {
        var (middle, right) = (line.Y + line.Size / 2, line.Frags.Max(f => f.R));
        return middle > shape.Lly && middle < shape.Ury && line.MinX < shape.Urx - MinPaintSize && right > shape.Llx + MinPaintSize
               && (line.MinX < shape.Llx - MinPaintSize || right > shape.Urx + MinPaintSize);
    }

    /// <summary>Find the page's drawings - clusters of painted paths that are neither ruling
    /// nor a frame nor a background - and list each among the page's figures, its member
    /// operations named by it, the lines inside its box taken out of the page's text as its labels.</summary>
    private static void FindDrawings(PageWork pw, List<Line> rows, double bodySize)
    {
        var rect = pw.Page.GetPageRect(true);
        var pageArea = Math.Max(1, rect.Width * rect.Height);
        var members = new List<int>();
        // Dots - a dashed connector drawn dot by dot - join a drawing's parts, and count toward none of its paths.
        var dots = new HashSet<int>();
        for (var i = 0; i < pw.Ops.Count; i++)
        {
            var op = pw.Ops[i];
            // (paint no reader sees - a text box's white ground on the white page - draws no part of a drawing)
            if (op.Kind is not (ContentOpKind.PathPaint or ContentOpKind.Shading) || op.Unseen) continue;
            var w = op.Urx - op.Llx;
            var h = op.Ury - op.Lly;
            if (w * h >= MaxDrawingPageShare * pageArea) continue;
            if (w < MinPaintSize && h < MinPaintSize) dots.Add(i);
            members.Add(i);
        }
        if (members.Count == 0) return;

        // (a cluster the size of the page joined through a sheet of tiles is no one drawing: its parts are found again,
        // each on the ground it is laid on)
        var covers = new Dictionary<List<int>, List<Aspose.Pdf.Rectangle>>();
        foreach (var cluster in Clusters(pw, members, bodySize).SelectMany(c => PageSized(BoxOf(pw, c), pageArea) && Tiled(pw, c) ? Noted(LaidOut(pw, c), Covers(pw, c), covers) : [c]))
        {
            var ops = cluster;
            var cover = covers.TryGetValue(cluster, out var tiles);
            // A rule a line of the page's text is written on, standing clear of the cluster's other paths, is that
            // line's: it came near them, and is no part of what they draw.
            var written = ops.Where(k => WrittenOn(pw.Ops[k], rows)).ToList();
            // (a rule drawn in pieces: a piece going on where a written one ends, level with it, is written on too)
            while (ops.FirstOrDefault(k => !written.Contains(k) && written.Any(w => GoesOn(pw.Ops[w], pw.Ops[k])), -1) is var more && more >= 0)
                written.Add(more);
            if (written.Count > 0 && written.Count < ops.Count && BoxOf(pw, ops.Except(written)) is var held)
                ops = ops.Where(k => !written.Contains(k) || (pw.Ops[k].Ury > held.LLY - MinPaintSize && pw.Ops[k].Lly < held.URY + MinPaintSize)).ToList();
            // A cluster of dots alone is no drawing, nor are its dots its paths; what it joins is.
            var paths = ops.Where(k => !dots.Contains(k)).ToList();
            if (paths.Count == 0) continue;
            // Shapes the document's pages repeat, with the page's text written over them - a watermark's letters - are the
            // ground of that text, no drawing of the page's.
            if (Repeated(pw, pw.Ops[paths[0]]) && BoxOf(pw, ops) is var ground
                && rows.Any(l => l.Running == 0 && l.Frags.Count > 0 && l.Y + l.Size / 2 > ground.LLY && l.Y + l.Size / 2 < ground.URY
                                 && l.MinX < ground.URX && l.Frags.Max(f => f.R) > ground.LLX)) continue;
            var box = new Aspose.Pdf.Rectangle(ops.Min(k => pw.Ops[k].Llx), ops.Min(k => pw.Ops[k].Lly), ops.Max(k => pw.Ops[k].Urx), ops.Max(k => pw.Ops[k].Ury));
            // A few small paths standing just before a line's text - a box to tick, a bullet drawn as a square - are a mark
            // of that line, however few and small (MarksLine).
            var mark = box.Width >= MinPaintSize && box.Height >= MinPaintSize
                       && rows.Any(l => l.Running == 0 && MarksLine((box.LLY, box.LLX, box.Width, box.Height, paths[0]), l));
            // (so is a diagram of one group: its component's box on the group's ground of colour in the diagram's frame)
            // (a cover's ground of colour - the dark ground its title is set on, light on dark - is drawn however few its
            // paths: without it the title stands on nothing)
            if (!mark && !(cover && paths.Any(k => ColouredGround(pw.Ops[k], box))) && paths.Count < MinDrawingPaints && paths.Sum(k => pw.Ops[k].Curves) < MinDrawingCurves
                && !paths.Any(k => pw.Ops[k].Slants >= MinDrawingSlants) && !paths.Any(k => paths.Any(j => Chord(pw.Ops[j], pw.Ops[k]))) && !BoxOnAGround(pw, paths)) continue;
            if (!mark && (box.Width < MinDrawingSide || box.Height < MinDrawingSide) || PageSized(box, pageArea)) continue;
            // (the titles of a sheet's covers, level with one another, read as a table's row: a cover's drawing is no part of it)
            if (!cover && pw.Tables.Any(t => Overlap(box, t.region) >= DrawingInTableShare * box.Width * box.Height)) continue;
            // Paths ruling two of the page's ruled boxes or more are the page's layout of boxes - a heading box over a
            // map's and its legend's, joined where they touch - no drawing, as a page background is none.
            if (paths.Select(k => RuledGridOf(pw, pw.Ops[k])).Where(g => g >= 0).Distinct().Skip(1).Any()) continue;
            if (IsFrame(pw, paths, box) || (!mark && RulesOneWay(pw, paths))) continue;
            // A picture the drawing is drawn on from - a photograph with the outline of its lower part drawn on under it - is
            // a part of it: a share of the drawing's box lies within the picture's, the drawing reaches out of it, and the
            // two together are no larger than a drawing is and hold no prose. (Paths drawn within a picture stay what they
            // were, and so do a screen shot and the leaders of the notes set round it.)
            foreach (var onto in pw.Figures.Where(f => pw.Ops[f.op].Kind is ContentOpKind.Image or ContentOpKind.InlineImage && pw.Ops[f.op].Drawing < 0
                         && Overlap(box, new Aspose.Pdf.Rectangle(f.x, f.y, f.x + f.w, f.y + f.h)) >= DrawnOntoPictureShare * box.Width * box.Height
                         && DrawnOnFrom(box, f.x, f.y, f.w, f.h, pageArea)).ToList())
            {
                var both = new Aspose.Pdf.Rectangle(Math.Min(box.LLX, onto.x), Math.Min(box.LLY, onto.y), Math.Max(box.URX, onto.x + onto.w), Math.Max(box.URY, onto.y + onto.h));
                if (ProseIn(rows, both, bodySize) > 0) continue;
                box = both;
                ops.Add(onto.op);
                pw.Figures.Remove(onto);
            }
            // (what a cover draws is the ground of the words set on it: a cover's title stays the page's text, as the
            // title set on a cover's photograph does)
            bool Title(Line l) => cover && OnOneOf(tiles!, l);
            var inside = rows.Where(l => l.Running == 0 && !Title(l) && InsideBox(l, box.LLX, box.LLY, box.URX, box.URY)).ToList();
            // (a paragraph is the drawing's whole or not at all: where some of its lines stand out of the drawing's reach
            // - the notes round a screen shot, a line of them level with another column's and read across both - the
            // lines within it are the page's text too, where the drawing took every other line of the note)
            var within = inside.ToList();
            inside.RemoveAll(l => PartOfAParagraph(l, rows, within.Contains));
            // (a diagram of boxes holds its text in its boxes: a label a share of the diagram wide is a label still)
            if (ProseIn(rows, box, bodySize) >= ProseLinesInDrawing && !BoxDiagram(pw, box, rows)) continue;
            // A mark has no labels: the line it marks is text of the page's.
            var labels = mark ? [] : rows.Where(l => l.Running == 0 && !Title(l) && !inside.Contains(l) && !within.Contains(l) && (IsLabelOf(l, box, bodySize, rows) || IsLetteringOf(l, box, bodySize))).ToList();
            inside.AddRange(labels);
            foreach (var l in labels)
                box = new Aspose.Pdf.Rectangle(Math.Min(box.LLX, l.MinX), Math.Min(box.LLY, l.Y), Math.Max(box.URX, l.Frags[^1].R), Math.Max(box.URY, l.Y + l.Size));
            var drawing = new Drawing { Box = box, Ops = ops, Rep = ops[0] };
            pw.Drawings.Add(drawing);
            foreach (var k in ops) pw.Ops[k].Drawing = pw.Drawings.Count - 1;
            pw.Figures.Add((box.LLY, box.LLX, box.Width, box.Height, drawing.Rep));
            foreach (var l in inside) rows.Remove(l);
        }
        pw.Figures = pw.Figures.OrderByDescending(f => f.y).ToList();
    }

    // A tile's ground of colour covers this share of what the tile draws at least, and no channel of its colour reaches
    // this value (white, or near it, is the page's own ground).
    private const double TileGroundShare = 0.25;
    private const double NearWhitePaint = 0.95;

    /// <summary>Whether a path fills colour over a fair share of the box it is drawn in: a ground, no rule or mark.</summary>
    private static bool ColouredGround(ContentOp op, Aspose.Pdf.Rectangle box)
        => op.Kind == ContentOpKind.PathPaint && !op.Unseen && op.Fill is { } fill && fill.Any(c => c < NearWhitePaint)
           && (op.Urx - op.Llx) * (op.Ury - op.Lly) >= TileGroundShare * box.Width * box.Height;

    /// <summary>Where the covers of a sheet of tiles stand; none when its tiles are no covers. They are covers when
    /// pictures showing the size of one of its tiles stand on the page at <see cref="MinTiles"/> places or more - the
    /// covers that are photographs, among those that are drawn. (The boxes of a chart and the cells of a table set a gap
    /// apart, of one size too, hold their words alone.)</summary>
    private static List<Aspose.Pdf.Rectangle> Covers(PageWork pw, List<int> cluster)
    {
        foreach (var g in cluster.Select(k => pw.Ops[k]).Where(IsGround))
        {
            bool OfItsSize(double w, double h) => Math.Abs(w - (g.Urx - g.Llx)) <= MinPaintSize && Math.Abs(h - (g.Ury - g.Lly)) <= MinPaintSize;
            var shown = pw.Figures.Where(f => pw.Ops[f.op].Kind is ContentOpKind.Image or ContentOpKind.InlineImage).Select(f => ShownBox(pw.Ops[f.op], f.x, f.y, f.w, f.h))
                .Where(b => OfItsSize(b.Width, b.Height)).ToList();
            if (shown.Count < MinTiles) continue;
            shown.AddRange(cluster.Select(k => pw.Ops[k]).Where(o => IsGround(o) && OfItsSize(o.Urx - o.Llx, o.Ury - o.Lly)).Select(o => new Aspose.Pdf.Rectangle(o.Llx, o.Lly, o.Urx, o.Ury)));
            return shown;
        }
        return [];
    }

    /// <summary>Whether a line stands, by its middle, on one of the boxes.</summary>
    private static bool OnOneOf(List<Aspose.Pdf.Rectangle> boxes, Line l)
        => ((l.MinX + l.Frags[^1].R) / 2, l.Y + l.Size / 2) is var (x, y) && boxes.Any(b => x >= b.LLX && x <= b.URX && y >= b.LLY && y <= b.URY);

    /// <summary>What of a picture drawn over a box its clip leaves to show: a cover's photograph is drawn past the
    /// cover's edges and cut to them.</summary>
    private static Aspose.Pdf.Rectangle ShownBox(ContentOp op, double x, double y, double w, double h)
        => op.Clip is { } clip ? new Aspose.Pdf.Rectangle(Math.Max(x, clip.LLX), Math.Max(y, clip.LLY), Math.Min(x + w, clip.URX), Math.Min(y + h, clip.URY))
            : new Aspose.Pdf.Rectangle(x, y, x + w, y + h);

    /// <summary>The parts a sheet of tiles was laid out in, each noted with the sheet's covers when it has them.</summary>
    private static List<List<int>> Noted(List<List<int>> parts, List<Aspose.Pdf.Rectangle> tiles, Dictionary<List<int>, List<Aspose.Pdf.Rectangle>> into)
    {
        if (tiles.Count > 0)
            foreach (var part in parts) into[part] = tiles;
        return parts;
    }

    private static bool PageSized(Aspose.Pdf.Rectangle box, double pageArea) => box.Width * box.Height >= MaxDrawingPageShare * pageArea;

    /// <summary>The clusters the paths fall into, each its operations in their order.</summary>
    private static List<List<int>> Clusters(PageWork pw, List<int> members, double bodySize)
    {
        // Union-find over the boxes: two paths within the gap of each other share a drawing.
        var parent = Enumerable.Range(0, members.Count).ToArray();
        int Root(int k) { while (parent[k] != k) { k = parent[k] = parent[parent[k]]; } return k; }
        for (var a = 0; a < members.Count; a++)
            for (var b = a + 1; b < members.Count; b++)
                if (Near(pw.Ops[members[a]], pw.Ops[members[b]]) && Repeated(pw, pw.Ops[members[a]]) == Repeated(pw, pw.Ops[members[b]])) parent[Root(a)] = Root(b);
        // Clusters whose boxes stand as near, or side by side in a band of rows a few ems apart (a diagram's columns,
        // a connector left open between them), are one drawing: its parts before any is judged too small to be one.
        for (var joined = true; joined;)
        {
            joined = false;
            var boxes = Enumerable.Range(0, members.Count).GroupBy(Root)
                .Select(g => (Root: g.Key, Box: BoxOf(pw, g.Select(k => members[k])), Repeated: Repeated(pw, pw.Ops[members[g.Key]]))).ToList();
            for (var a = 0; a < boxes.Count && !joined; a++)
                for (var b = a + 1; b < boxes.Count && !joined; b++)
                    if (boxes[a].Repeated == boxes[b].Repeated && SideBySide(boxes[a].Box, boxes[b].Box, bodySize))
                    {
                        parent[boxes[a].Root] = boxes[b].Root;
                        joined = true;
                    }
        }
        return Enumerable.Range(0, members.Count).GroupBy(Root).Select(g => g.Select(k => members[k]).OrderBy(k => k).ToList()).ToList();
    }

    /// <summary>Whether a path is a ground or a frame: a straight outline, a drawing's least side each way.</summary>
    private static bool IsGround(ContentOp op)
        => op.Kind == ContentOpKind.PathPaint && op.Curves == 0 && op.Slants == 0 && op.Urx - op.Llx >= MinDrawingSide && op.Ury - op.Lly >= MinDrawingSide;

    // A sheet is laid out in tiles when this many of its frames at least are of one size, each standing apart from the others.
    private const int MinTiles = 4;

    /// <summary>Whether a cluster holds a sheet of tiles: frames or grounds of one size (to the point) at
    /// <see cref="MinTiles"/> places or more, a gap between each and every other - the covers of an advertisement page,
    /// the cards of a sheet. (The cells of a form or a table, of one size too, stand edge to edge: no tiles.)</summary>
    private static bool Tiled(PageWork pw, List<int> cluster)
        => cluster.Select(k => pw.Ops[k]).Where(IsGround)
            .GroupBy(o => ((int)Math.Round(o.Urx - o.Llx), (int)Math.Round(o.Ury - o.Lly)))
            .Select(g => g.GroupBy(o => ((int)Math.Round(o.Llx), (int)Math.Round(o.Lly))).Select(at => at.First()).ToList())
            .Any(tiles => tiles.Count(a => tiles.All(b => ReferenceEquals(a, b) || Apart(a, b))) >= MinTiles);

    private static bool Apart(ContentOp a, ContentOp b)
        => a.Llx - b.Urx > MinPaintSize || b.Llx - a.Urx > MinPaintSize || a.Lly - b.Ury > MinPaintSize || b.Lly - a.Ury > MinPaintSize;

    private static bool Holds(ContentOp ground, ContentOp op)
        => op.Llx >= ground.Llx - MinPaintSize && op.Urx <= ground.Urx + MinPaintSize && op.Lly >= ground.Lly - MinPaintSize && op.Ury <= ground.Ury + MinPaintSize;

    /// <summary>The parts of a cluster the size of the page: what a page of boxes laid out a gap apart - a sheet of framed
    /// covers, a panel among them - joins into through their frames. Each path is taken by the part of it its clip
    /// leaves to show (a cover's art drawn past its frame), and belongs to the smallest ground or frame holding it; paths
    /// on one ground near each other are one part with it, and nothing joins across the gap between two grounds.</summary>
    private static List<List<int>> LaidOut(PageWork pw, List<int> cluster)
    {
        var shown = cluster.Where(k => ShownInClip(pw.Ops[k])).ToList();
        var parent = shown.ToDictionary(k => k, k => k);
        int Root(int k) { while (parent[k] != k) { k = parent[k] = parent[parent[k]]; } return k; }
        var grounds = shown.Where(k => IsGround(pw.Ops[k])).OrderBy(k => (pw.Ops[k].Urx - pw.Ops[k].Llx) * (pw.Ops[k].Ury - pw.Ops[k].Lly)).ToList();
        var on = shown.ToDictionary(k => k, k => grounds.FirstOrDefault(g => g != k && Holds(pw.Ops[g], pw.Ops[k]), -1));
        foreach (var k in shown.Where(k => on[k] >= 0)) parent[Root(k)] = Root(on[k]);
        var loose = shown.Where(k => !grounds.Contains(k)).ToList();
        for (var a = 0; a < loose.Count; a++)
            for (var b = a + 1; b < loose.Count; b++)
                if (Near(pw.Ops[loose[a]], pw.Ops[loose[b]]) && (on[loose[a]] < 0 ? on[loose[b]] < 0 : on[loose[b]] >= 0 && Root(on[loose[a]]) == Root(on[loose[b]])))
                    parent[Root(loose[a])] = Root(loose[b]);
        return shown.GroupBy(Root).Select(g => g.OrderBy(k => k).ToList()).ToList();
    }

    /// <summary>Cuts a path's box to the part its clip leaves to show; false when it leaves none of it.</summary>
    private static bool ShownInClip(ContentOp op)
    {
        if (op.Clip is not { } clip) return true;
        (op.Llx, op.Lly, op.Urx, op.Ury) = (Math.Max(op.Llx, clip.LLX), Math.Max(op.Lly, clip.LLY), Math.Min(op.Urx, clip.URX), Math.Min(op.Ury, clip.URY));
        return op.Llx <= op.Urx && op.Lly <= op.Ury;
    }

    // A chart's plotted line runs aslant over at least this many of its edges, across at least this share of its grid.
    private const int MinPlotSlants = 2;
    private const double PlotSpanShare = 0.5;

    /// <summary>Whether a ruled grid is a chart's plot: a line is stroked over it aslant, edge after edge, across much of
    /// its width - the values the chart plots. A table's rules frame its cells; no line of it runs across them aslant (a
    /// cell parted by a diagonal is one cell wide), and a shape filled over them (a highlight, a seal) plots nothing.</summary>
    private static bool PlottedOver(PageWork pw, Aspose.Pdf.Rectangle grid)
        => pw.Ops.Any(o => o.Kind == ContentOpKind.PathPaint && !o.Unseen && o.Fill is null && o.Slants >= MinPlotSlants
                           && o.Urx - o.Llx >= PlotSpanShare * grid.Width
                           && o.Llx >= grid.LLX - MinPaintSize && o.Urx <= grid.URX + MinPaintSize
                           && o.Lly >= grid.LLY - MinPaintSize && o.Ury <= grid.URY + MinPaintSize);

    // A diagram's box is at least this long each way, stands this far inside the box it is set in, and a diagram has at
    // least this many boxes set in a box that is itself set in one.
    private const double MinDiagramBoxSide = 15.0;
    private const double BoxClearance = 2.0;
    private const int MinNestedBoxes = 3;

    /// <summary>Whether a ruled grid is a diagram of boxes: boxes drawn each for itself, set clear inside a box that is
    /// itself set clear inside another, standing apart from one another and holding a label of a few lines - components in their groups in the diagram's
    /// frame. A table's cells share their
    /// edges; a shade or a field in a cell is set in one box, not in a box within a box.</summary>
    private static bool BoxDiagram(PageWork pw, Aspose.Pdf.Rectangle grid, List<Line> rows)
    {
        var boxes = pw.Ops.Where(o => o.Kind == ContentOpKind.PathPaint && !o.Unseen && o.Curves == 0 && o.Slants == 0
                                      && o.Urx - o.Llx >= MinDiagramBoxSide && o.Ury - o.Lly >= MinDiagramBoxSide
                                      && o.Llx < grid.URX && o.Urx > grid.LLX && o.Lly < grid.URY && o.Ury > grid.LLY).ToList();
        var grouped = boxes.Where(b => boxes.Any(o => SetIn(b, o))).ToList();
        // (cells drawn each as a box share their edges; a diagram's components stand apart)
        bool Abuts(ContentOp a, ContentOp b)
            => !ReferenceEquals(a, b)
               && ((Math.Min(Math.Abs(a.Urx - b.Llx), Math.Abs(b.Urx - a.Llx)) < BoxClearance && a.Lly < b.Ury && b.Lly < a.Ury)
                   || (Math.Min(Math.Abs(a.Ury - b.Lly), Math.Abs(b.Ury - a.Lly)) < BoxClearance && a.Llx < b.Urx && b.Llx < a.Urx));
        // (... and hold a label of a few lines; a card of running text set beside others is a box of the page's text, and
        // a chart's bar holds none)
        // (by the pieces of a line: a line joins the labels of boxes standing side by side)
        bool Labelled(ContentOp b) => rows.Count(l => l.Running == 0 && l.Y + l.Size / 2 >= b.Lly && l.Y + l.Size / 2 <= b.Ury
            && l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text) && f.X >= b.Llx - LabelTolerance && f.R <= b.Urx + LabelTolerance)) is > 0 and < MinBoxLines;
        // (... and are drawn with their outline: a fill alone is the ground of a text frame)
        static bool Outlined(ContentOp b) => b.Name is "S" or "s" or "B" or "B*" or "b" or "b*";
        return boxes.Count(b => Outlined(b) && grouped.Any(g => SetIn(b, g)) && !boxes.Any(o => Abuts(b, o)) && Labelled(b)) >= MinNestedBoxes;
    }

    /// <summary>Whether a path is a rule a line of text is written on: straight and thin, across, in the descent of text
    /// standing over it or ending where it starts (a label and the rule to write its answer on).</summary>
    private static bool WrittenOn(ContentOp op, List<Line> rows)
    {
        var (w, h) = (op.Urx - op.Llx, op.Ury - op.Lly);
        if (op.Curves > 0 || h >= MinPaintSize || h > RuleThicknessShare * w) return false;
        var at = (op.Lly + op.Ury) / 2;
        return rows.Any(l => l.Running == 0 && l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text) && f.Base - at >= 0 && f.Base - at <= UnderlineDepthEms * f.Size
                                                                 && f.R > op.Llx - f.Size && f.X < op.Urx));
    }

    /// <summary>Whether a path goes on where a rule ends: level with it, as thin, starting at its end.</summary>
    private static bool GoesOn(ContentOp rule, ContentOp next)
        => next.Curves == 0 && Math.Abs(next.Lly - rule.Lly) <= TouchTolerance && Math.Abs(next.Ury - rule.Ury) <= TouchTolerance
           && Math.Abs(next.Llx - rule.Urx) <= TouchTolerance;

    // A straight rule is at most this share of its length thick; a frame's rules run along this share of its box's sides.
    private const double RuleThicknessShare = 0.1;
    private const double FrameSideShare = 0.9;
    // A frame's rule is at most this many points thick: its middle stands at most this far in from the frame's box.
    private const double FrameReach = 6.0;

    /// <summary>Whether a box is set clear inside another: no side of it within <see cref="BoxClearance"/> of the other's.</summary>
    private static bool SetIn(ContentOp inner, ContentOp outer)
        => inner.Llx >= outer.Llx + BoxClearance && inner.Urx <= outer.Urx - BoxClearance
           && inner.Lly >= outer.Lly + BoxClearance && inner.Ury <= outer.Ury - BoxClearance;

    /// <summary>Whether paths draw a box on a ground of colour that stands in a box itself, each set clear inside the
    /// next: a diagram's component on its group's ground in the diagram's frame - a drawing, however few its paths. (A
    /// text box and its shadow, a field in a form's panel, lie on no ground of colour set in a frame.)</summary>
    private static bool BoxOnAGround(PageWork pw, List<int> paths)
    {
        var boxes = paths.Select(k => pw.Ops[k]).Where(o => o.Kind == ContentOpKind.PathPaint && o.Curves == 0 && o.Slants == 0
                                                            && o.Urx - o.Llx >= MinDiagramBoxSide && o.Ury - o.Lly >= MinDiagramBoxSide).ToList();
        return boxes.Any(g => g.Fill is { } fill && fill.Any(c => c < NearWhitePaint) && boxes.Any(o => SetIn(g, o)) && boxes.Any(i => SetIn(i, g)));
    }

    /// <summary>Whether a cluster of paths is a frame: straight rules only, across and down, running along all four
    /// sides of its box (a box drawn round a picture or text, the lines under links inside it) - no drawing.</summary>
    private static bool IsFrame(PageWork pw, List<int> ops, Aspose.Pdf.Rectangle box)
    {
        var paths = ops.Select(k => pw.Ops[k]).ToList();
        if (paths.Any(p => p.Curves > 0 || Math.Min(p.Urx - p.Llx, p.Ury - p.Lly) > RuleThicknessShare * Math.Max(p.Urx - p.Llx, p.Ury - p.Lly)))
            return false;
        var across = paths.Where(p => p.Urx - p.Llx > p.Ury - p.Lly).ToList();
        var down = paths.Where(p => p.Ury - p.Lly > p.Urx - p.Llx).ToList();
        if (across.Count == 0 || down.Count == 0) return false;
        // How much of a side the outermost rules along it cover; they stand within a rule's thickness of the box's edge
        // (a path's box leaves its stroke's width out: the rules down run past the rules across by half of it).
        static double Middle(double a, double b) => (a + b) / 2;
        bool Side(List<ContentOp> rules, Func<ContentOp, double> at, double edge, Func<ContentOp, (double L, double R)> span, double length)
        {
            var outer = rules.OrderBy(p => Math.Abs(at(p) - edge)).First();
            if (Math.Abs(at(outer) - edge) > FrameReach) return false;
            return Union(rules.Where(p => Math.Abs(at(p) - at(outer)) <= MinPaintSize).Select(span)).Sum(iv => iv.R - iv.L) >= FrameSideShare * length;
        }
        return Side(across, p => Middle(p.Lly, p.Ury), box.LLY, p => (p.Llx, p.Urx), box.Width)
               && Side(across, p => Middle(p.Lly, p.Ury), box.URY, p => (p.Llx, p.Urx), box.Width)
               && Side(down, p => Middle(p.Llx, p.Urx), box.LLX, p => (p.Lly, p.Ury), box.Height)
               && Side(down, p => Middle(p.Llx, p.Urx), box.URX, p => (p.Lly, p.Ury), box.Height);
    }

    /// <summary>The page's ruled grid a path is a line of - a side of its box, a rule between its rows or columns:
    /// straight and thin, its middle on one of the grid's lines, running inside the grid - or -1.</summary>
    private static int RuledGridOf(PageWork pw, ContentOp op)
    {
        var w = op.Urx - op.Llx;
        var h = op.Ury - op.Lly;
        if (op.Curves > 0 || Math.Min(w, h) > RuleThicknessShare * Math.Max(w, h)) return -1;
        var across = w > h;
        var at = across ? (op.Lly + op.Ury) / 2 : (op.Llx + op.Urx) / 2;
        return pw.RuledGrids.FindIndex(g => op.Llx >= g.region.LLX - FrameReach && op.Urx <= g.region.URX + FrameReach
                                            && op.Lly >= g.region.LLY - FrameReach && op.Ury <= g.region.URY + FrameReach
                                            && (across ? g.rowY : g.colX).Any(line => Math.Abs(line - at) <= MinPaintSize));
    }

    /// <summary>Whether a cluster of paths is straight rules only, all running one way (the lines under a column's links, a
    /// rule over its next entry) - ruling, no drawing: a chart's or a diagram's lines run both ways, or curve, or are filled.</summary>
    private static bool RulesOneWay(PageWork pw, List<int> ops)
    {
        var paths = ops.Select(k => pw.Ops[k]).ToList();
        if (paths.Any(p => p.Curves > 0 || Math.Min(p.Urx - p.Llx, p.Ury - p.Lly) > RuleThicknessShare * Math.Max(p.Urx - p.Llx, p.Ury - p.Lly)))
            return false;
        return paths.All(p => p.Urx - p.Llx > p.Ury - p.Lly) || paths.All(p => p.Ury - p.Lly > p.Urx - p.Llx);
    }

    // A line of prose this many of a label's size over it, starting this near (points) where it starts, makes it the
    // last line of that paragraph.
    private const double LabelParagraphPitches = 1.6;
    private const double LabelParagraphAlign = 1.5;
    // A script that sets no spaces between its words (Chinese, Japanese) writes a sentence as one word: a line of this
    // many of its ideographs is prose, no label.
    private const int ProseIdeographs = 16;
    private const char FirstIdeograph = '　';
    private const char LastIdeograph = '鿿';

    /// <summary>Whether a line reads as prose, no label: more words than a label has, or a sentence of ideographs.</summary>
    private static bool ProseLine(Line line)
        => Words(line) > MaxLabelWords
           || line.Frags.Sum(f => f.Text.Count(c => c >= FirstIdeograph && c <= LastIdeograph)) >= ProseIdeographs;

    // A paragraph among a drawing's lines: this many lines at least, one under another from one left edge.
    private const int MinParagraphLines = 3;

    /// <summary>Whether a line among <paramref name="lines"/> is one of a paragraph's that a drawing would take a part
    /// of: in a run of lines of its size set one under another from one left edge, a pitch apart, at least one of them
    /// prose and at least one not <paramref name="taken"/>.</summary>
    private static bool PartOfAParagraph(Line line, List<Line> lines, Func<Line, bool> taken)
    {
        if (line.Frags.Count == 0) return false;
        bool Next(Line a, Line b) => !ReferenceEquals(a, b) && b.Frags.Count > 0 && b.Running == 0 && Math.Abs(b.Size - line.Size) <= 0.5
                                     // (a line of the paragraph level with another column's is read across both: it starts a piece here)
                                     && b.Frags.Any(f => Math.Abs(f.X - line.MinX) <= LabelParagraphAlign)
                                     && Math.Abs(b.Y - a.Y) > 0 && Math.Abs(b.Y - a.Y) <= LabelParagraphPitches * Math.Max(a.Size, 1);
        var run = new List<Line> { line };
        for (var i = 0; i < run.Count; i++)
            foreach (var other in lines)
                if (!run.Contains(other) && Next(run[i], other)) run.Add(other);
        return run.Count >= MinParagraphLines && run.Any(ProseLine) && run.Any(l => !taken(l));
    }

    /// <summary>Whether a line is a label standing beside a drawing's paths.</summary>
    private static bool IsLabelOf(Line line, Aspose.Pdf.Rectangle box, double bodySize, List<Line> rows)
    {
        if (line.Frags.Count == 0 || line.Size > bodySize + 0.5 || ProseLine(line)) return false;
        var text = string.Concat(line.Frags.Select(f => f.Text));
        if (SafeRegex.IsMatch(CaptionStart, text)) return false;
        // The last line of a paragraph standing over the drawing is the paragraph's: a line of prose over it, a pitch or
        // two up, starts where it does.
        if (rows.Any(o => o != line && o.Running == 0 && o.Y > line.Y && o.Y - line.Y <= LabelParagraphPitches * Math.Max(line.Size, 1)
                          && Math.Abs(o.MinX - line.MinX) <= LabelParagraphAlign && o.Frags.Count > 0 && ProseLine(o)))
            return false;
        double dx = Math.Max(0, Math.Max(box.LLX - line.Frags[^1].R, line.MinX - box.URX));
        double dy = Math.Max(0, Math.Max(box.LLY - (line.Y + line.Size), line.Y - box.URY));
        return dx <= LabelReach && dy <= LabelReach;
    }

    /// <summary>Whether a line is lettering of a drawing running out of its box: set smaller than the body's text, level
    /// with the drawing, starting within it and ending within a label's reach of it - a note on a part, however many
    /// words it is.</summary>
    private static bool IsLetteringOf(Line line, Aspose.Pdf.Rectangle box, double bodySize)
        => line.Frags.Count > 0 && line.Size < bodySize - 0.5 && line.Y >= box.LLY && line.Y + line.Size <= box.URY
           && line.MinX >= box.LLX && line.MinX < box.URX && line.Frags[^1].R <= box.URX + LabelReach && !SafeRegex.IsMatch(CaptionStart, string.Concat(line.Frags.Select(f => f.Text)));

    // Parts of a drawing standing side by side in a band of rows - sharing this share of the lower one's height - stand at
    // most this many of the body's size apart across.
    private const double BandShare = 0.5;
    private const double PartReachEms = 2.0;

    private static Aspose.Pdf.Rectangle BoxOf(PageWork pw, IEnumerable<int> ops)
    {
        var list = ops.ToList();
        return new Aspose.Pdf.Rectangle(list.Min(k => pw.Ops[k].Llx), list.Min(k => pw.Ops[k].Lly), list.Max(k => pw.Ops[k].Urx), list.Max(k => pw.Ops[k].Ury));
    }

    /// <summary>Whether two clusters' boxes stand within the drawing gap of each other, or side by side in a band of rows
    /// a few ems apart (a diagram's columns).</summary>
    private static bool SideBySide(Aspose.Pdf.Rectangle a, Aspose.Pdf.Rectangle b, double bodySize)
    {
        var across = Math.Max(0, Math.Max(a.LLX - b.URX, b.LLX - a.URX));
        var down = Math.Max(0, Math.Max(a.LLY - b.URY, b.LLY - a.URY));
        if (across <= DrawingGap && down <= DrawingGap) return true;
        var shared = Math.Min(a.URY, b.URY) - Math.Max(a.LLY, b.LLY);
        return shared >= BandShare * Math.Min(a.Height, b.Height) && Math.Min(a.Height, b.Height) > MinPaintSize
               && across <= PartReachEms * Math.Max(bodySize, 1);
    }

    /// <summary>How many lines of prose stand inside a box: of the body's size, a share of the box wide. (Labels across a
    /// drawing - "X1 ... Xm" over a diagram's columns, each a mark of a few characters - are no prose.)</summary>
    private static int ProseIn(List<Line> rows, Aspose.Pdf.Rectangle box, double bodySize)
        => rows.Count(l => l.Running == 0 && InsideBox(l, box.LLX, box.LLY, box.URX, box.URY) && Math.Abs(l.Size - bodySize) <= 0.5
                           && Width(l) >= DrawingLabelShare * box.Width && l.Frags.Any(f => f.Text.Trim().Length > MaxLabelMarkChars));

    /// <summary>Whether a cluster reaches out of a picture - past one of its sides by more than the drawing gap - the box
    /// of both staying under a drawing's share of the page.</summary>
    private static bool DrawnOnFrom(Aspose.Pdf.Rectangle cluster, double x, double y, double w, double h, double pageArea)
        => (cluster.LLX < x - DrawingGap || cluster.LLY < y - DrawingGap || cluster.URX > x + w + DrawingGap || cluster.URY > y + h + DrawingGap)
           && (Math.Max(cluster.URX, x + w) - Math.Min(cluster.LLX, x)) * (Math.Max(cluster.URY, y + h) - Math.Min(cluster.LLY, y)) < MaxDrawingPageShare * pageArea;

    // A drawing is drawn onto a picture when this share of its box at least lies within the picture's.
    private const double DrawnOntoPictureShare = 1.0 / 3;

    private static bool Near(ContentOp a, ContentOp b)
        => a.Llx - DrawingGap <= b.Urx && b.Llx - DrawingGap <= a.Urx && a.Lly - DrawingGap <= b.Ury && b.Lly - DrawingGap <= a.Ury;

    private static double Overlap(Aspose.Pdf.Rectangle a, Aspose.Pdf.Rectangle b)
        => Math.Max(0, Math.Min(a.URX, b.URX) - Math.Max(a.LLX, b.LLX)) * Math.Max(0, Math.Min(a.URY, b.URY) - Math.Max(a.LLY, b.LLY));

    /// <summary>Whether a line stands inside a box (a figure's labels).</summary>
    private static bool InsideBox(Line line, double llx, double lly, double urx, double ury)
    {
        if (line.Frags.Count == 0) return false;
        var middle = line.Y + line.Size / 2;
        return line.MinX >= llx - LabelTolerance && line.Frags[^1].R <= urx + LabelTolerance && middle >= lly && middle <= ury;
    }

    /// <summary>The drawing whose box holds the point, or -1.</summary>
    private static int DrawingAt(PageWork pw, double x, double y)
    {
        for (var d = 0; d < pw.Drawings.Count; d++)
        {
            var b = pw.Drawings[d].Box;
            if (x >= b.LLX - LabelTolerance && x <= b.URX + LabelTolerance && y >= b.LLY - LabelTolerance && y <= b.URY + LabelTolerance) return d;
        }
        return -1;
    }
}
