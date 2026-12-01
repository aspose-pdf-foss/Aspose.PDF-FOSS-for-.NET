using Aspose.Pdf.Text;

namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    /// <summary>A shape that covers this much of the page is the page's backdrop, not a part of it.</summary>
    private const double BackdropShare = 0.6;

    /// <summary>A fill this many times larger than the text on it is a box the text stands in;
    /// a tighter one is the text's own background.</summary>
    private const double FrameToTextArea = 3.0;

    /// <summary>How far apart two shapes may lie and still belong to one figure.</summary>
    private const double FigureReach = 3.0;

    /// <summary>A figure may carry this many characters of its own (axis labels, a caption inside);
    /// a region with more text than that is text on a decorated ground.</summary>
    private const int FigureTextLimit = 400;

    /// <summary>A picture no taller than this that stands in a line of text is set in that line.</summary>
    private const double InlinePictureHeight = 20.0;

    /// <summary>... and within this many ems of a run of that line.</summary>
    private const double InlineReachEm = 2.0;

    /// <summary>A rule this long, as a share of the page width, is a separator of its own.</summary>
    private const double RuleShare = 0.3;

    private const double CellPadding = 4.0;

    private const double TwinTolerance = 1.5;

    /// <summary>The blocks of one page, unordered: its tables, boxes, figures, rules and the
    /// lines of text that belong to none of them.</summary>
    private List<FlowBlock> BuildFlowBlocks(FlowPage fp, FlowResources resources)
    {
        var blocks = new List<FlowBlock>();
        var runs = new List<FlowRun>(fp.Runs);
        AddFlowTables(fp, runs, blocks);
        foreach (var shape in fp.Shapes)
            if (shape.Box.Area >= BackdropShare * fp.Box.Area) shape.Used = true;
        AddFlowFrames(fp, runs, blocks);
        var obstacles = new List<FlowBox>();
        AddFlowFigures(fp, runs, blocks, resources, obstacles);
        AddFlowRules(fp, runs, blocks);
        blocks.AddRange(BuildFlowLines(runs, obstacles));
        AddBackdropBands(fp, blocks, resources);
        return blocks;
    }

    /// <summary>A band shorter than this holds nothing worth a picture.</summary>
    private const double MinBandHeight = 4.0;

    /// <summary>A page-size image the text is set on is not repeated behind the flow, but what it
    /// shows above the first block and below the last one - a letterhead, a footer - is kept.</summary>
    private static void AddBackdropBands(FlowPage fp, List<FlowBlock> blocks, FlowResources resources)
    {
        if (blocks.Count == 0) return;
        double top = blocks.Max(b => b.Box.T), bottom = blocks.Min(b => b.Box.B);
        foreach (var (box, _) in fp.Images)
        {
            if (box.Area < BackdropShare * fp.Box.Area || FlowTextOn(fp.Runs, box) == 0) continue;
            foreach (var band in new[] { new FlowBox(box.L, top + 1, box.R, box.T), new FlowBox(box.L, box.B, box.R, bottom - 1) })
            {
                if (band.H < MinBandHeight || CutFlowInk(fp, band) is not { } cut) continue;
                if (resources.AddImage(cut.Png, "png", fp.Page.Number) is { } src)
                    blocks.Add(new FlowPicture { Box = cut.Box, Src = src });
            }
            return;
        }
    }

    private static void AddFlowTables(FlowPage fp, List<FlowRun> runs, List<FlowBlock> blocks)
    {
        foreach (var absorbed in fp.Tables)
        {
            var cellCount = absorbed.Rows.Sum(r => r.Cells.Count);
            if (cellCount < 2) continue;
            var box = FlowBox.Of(absorbed.Rect!);
            var mine = fp.Shapes.Where(s => !s.Used && box.Holds(s.Box, NearPt)).ToList();
            foreach (var shape in mine) shape.Used = true;
            var table = new FlowTable { Box = box };
            if (mine.FirstOrDefault(s => s.Thin && s.Paint is not null) is { } rule)
            {
                table.Border = rule.Paint;
                table.BorderWidth = Math.Min(MaxBorderPt, Math.Max(MinBorderPt, Math.Round(Math.Min(rule.Box.W, rule.Box.H), CssDecimals)));
            }
            foreach (var row in absorbed.Rows)
            {
                var cells = new List<FlowCell>();
                foreach (var cell in row.Cells)
                {
                    if (cell.Rect is null) continue;
                    var cellBox = FlowBox.Of(cell.Rect);
                    var held = runs.Where(r => cellBox.HoldsCenterOf(r.Box)).ToList();
                    runs.RemoveAll(held.Contains);
                    var ground = mine.FirstOrDefault(s => !s.Thin && s.Tinted
                        && cellBox.Touches(s.Box, 0) && Overlap(cellBox, s.Box) >= BackdropShare * cellBox.Area);
                    foreach (var run in held)
                        if (run.Background == ground?.Fill) run.Background = null;
                    cells.Add(new FlowCell
                    {
                        Box = cellBox,
                        ColSpan = Math.Max(1, cell.ColSpan),
                        Background = ground?.Fill,
                        Content = ComposeFlow(BuildFlowLines(held, new List<FlowBox>()).ConvertAll(l => (FlowBlock)l),
                            new FlowBox(cellBox.L + CellPadding, cellBox.B, cellBox.R - CellPadding, cellBox.T)),
                    });
                }
                if (cells.Count > 0) table.Rows.Add(cells);
            }
            if (table.Rows.Count > 0) blocks.Add(table);
        }
    }

/// <summary>True when most of a run lies on a shape: text that only crosses the shape is not on it.</summary>    private static bool OnShape(FlowBox shape, FlowRun run) => Overlap(shape, run.Box) >= MostOfRun * run.Box.Area;    private const double MostOfRun = 0.8;
    /// <summary>True when most of a run lies on a shape: text that only crosses the shape is not on it.</summary>
    private static bool OnShape(FlowBox shape, FlowRun run) => Overlap(shape, run.Box) >= MostOfRun * run.Box.Area;

    private const double MostOfRun = 0.8;

    private static double Overlap(FlowBox a, FlowBox b) =>
        Math.Max(0, Math.Min(a.R, b.R) - Math.Max(a.L, b.L)) * Math.Max(0, Math.Min(a.T, b.T) - Math.Max(a.B, b.B));

    /// <summary>A filled or outlined area that holds text and nothing else is a box around that
    /// text when it is much larger than the text, and the text's own background when it fits it.</summary>
    private static void AddFlowFrames(FlowPage fp, List<FlowRun> runs, List<FlowBlock> blocks)
    {
        foreach (var shape in fp.Shapes.Where(s => !s.Used && !s.Thin && s.Paint is not null).OrderByDescending(s => s.Box.Area).ToList())
        {
            if (shape.Used) continue;
            var held = runs.Where(r => OnShape(shape.Box, r)).ToList();
            if (held.Count == 0) continue;
            var holdsMore = fp.Shapes.Any(o => o != shape && !o.Used && !o.Thin && !o.Box.Near(shape.Box, TwinTolerance)
                    && shape.Box.Holds(o.Box, 1))
                || fp.Images.Any(i => shape.Box.HoldsCenterOf(i.Box));
            if (holdsMore) continue;
            var twins = fp.Shapes.Where(o => !o.Used && o.Box.Near(shape.Box, TwinTolerance)).ToList();
            foreach (var twin in twins) twin.Used = true;
            var fill = twins.FirstOrDefault(t => t.Tinted)?.Fill;
            var stroke = twins.FirstOrDefault(t => t.Stroke is not null);
            if (fill is null && stroke is null) continue;
            var textArea = held.Sum(r => r.Box.Area);
            if (stroke is null && shape.Box.Area <= FrameToTextArea * textArea) continue;
            runs.RemoveAll(held.Contains);
            foreach (var run in held)
                if (run.Background == fill) run.Background = null;
            blocks.Add(new FlowFrame
            {
                Box = shape.Box,
                Background = fill,
                Border = stroke?.Stroke,
                BorderWidth = stroke is null ? 0 : Math.Min(MaxBorderPt, Math.Max(MinBorderPt, Math.Round(stroke.LineWidth, CssDecimals))),
                Content = ComposeFlow(BuildFlowLines(held, new List<FlowBox>()).ConvertAll(l => (FlowBlock)l), shape.Box.Inset(NearPt)),
            });
        }
    }

    /// <summary>One part of a figure: a painted shape or a placed image.</summary>
    private sealed class FigurePart
    {
        public FlowBox Box;
        public FlowShape? Shape;
        public ImagePlacement? Image;
        public int Group;
    }

    /// <summary>Shapes and images that touch form one figure. An image that stands alone is saved as
    /// the file holds it; a drawing, or an image with shapes or a little text on it, is cut from the
    /// page render with that text in it; a region with a lot of text gives up its images only.</summary>
    private void AddFlowFigures(FlowPage fp, List<FlowRun> runs, List<FlowBlock> blocks, FlowResources resources,
        List<FlowBox> obstacles)
    {
        var parts = new List<FigurePart>();
        foreach (var shape in fp.Shapes)
            if (!shape.Used && !shape.Thin) parts.Add(new FigurePart { Box = shape.Box, Shape = shape });
        foreach (var (box, placement) in fp.Images)
            if (box.W >= 1 && box.H >= 1 && (box.Area < BackdropShare * fp.Box.Area || FlowTextOn(runs, box) == 0))
                parts.Add(new FigurePart { Box = box, Image = placement });
        for (var i = 0; i < parts.Count; i++) parts[i].Group = i;
        var merged = true;
        while (merged)
        {
            merged = false;
            for (var i = 0; i < parts.Count; i++)
                for (var j = i + 1; j < parts.Count; j++)
                {
                    if (parts[i].Group == parts[j].Group || !parts[i].Box.Touches(parts[j].Box, FigureReach)) continue;
                    var from = parts[j].Group;
                    foreach (var p in parts)
                        if (p.Group == from) p.Group = parts[i].Group;
                    merged = true;
                }
        }
        foreach (var group in parts.GroupBy(p => p.Group))
        {
            var members = group.ToList();
            var box = members[0].Box;
            foreach (var member in members) box = box.Union(member.Box);
            foreach (var shape in fp.Shapes)
                if (!shape.Used && shape.Thin && box.Holds(shape.Box, 1)) shape.Used = true;
            foreach (var member in members)
                if (member.Shape is not null) member.Shape.Used = true;
            if (box.W < FigureReach || box.H < FigureReach) continue;
            AddFlowFigure(fp, runs, blocks, resources, obstacles, members, box);
        }
    }

    private static int FlowTextOn(List<FlowRun> runs, FlowBox box) =>
        runs.Where(r => OnShape(box, r)).Sum(r => r.Text.Length);

    private void AddFlowFigure(FlowPage fp, List<FlowRun> runs, List<FlowBlock> blocks, FlowResources resources,
        List<FlowBox> obstacles, List<FigurePart> members, FlowBox box)
    {
        var textOn = FlowTextOn(runs, box);
        var images = members.Where(m => m.Image is not null).ToList();
        var alone = images.Count == 1 && members.Count == 1 && textOn == 0;
        if (alone && NativeFlowImage(images[0].Image!) is { } native)
        {
            PlaceFlowPicture(fp, runs, blocks, obstacles, box, resources.AddImage(native.Bytes, native.Extension, fp.Page.Number));
            return;
        }
        if (textOn <= FigureTextLimit && CutFlowFigure(fp, box) is { } cut)
        {
            runs.RemoveAll(r => OnShape(box, r));
            PlaceFlowPicture(fp, runs, blocks, obstacles, box, resources.AddImage(cut, "png", fp.Page.Number));
            return;
        }
        foreach (var member in images)
        {
            var bytes = NativeFlowImage(member.Image!) is { } own ? own
                : textOn == 0 && CutFlowFigure(fp, member.Box) is { } part ? (part, "png") : ((byte[], string)?)null;
            if (bytes is { } b)
                PlaceFlowPicture(fp, runs, blocks, obstacles, member.Box, resources.AddImage(b.Item1, b.Item2, fp.Page.Number));
        }
    }

    /// <summary>A small picture that stands in a line of text joins that line; any other picture
    /// is a block of its own.</summary>
    private static void PlaceFlowPicture(FlowPage fp, List<FlowRun> runs, List<FlowBlock> blocks, List<FlowBox> obstacles,
        FlowBox box, string? src)
    {
        if (src is null) return;
        if (box.H <= InlinePictureHeight)
        {
            var neighbour = runs.FirstOrDefault(r => r.Picture is null
                && Math.Min(r.Box.T, box.T) - Math.Max(r.Box.B, box.B) >= box.H / 2
                && r.Box.L <= box.R + InlineReachEm * r.Style.Size && r.Box.R >= box.L - InlineReachEm * r.Style.Size);
            if (neighbour is not null)
            {
                runs.Add(new FlowRun { Style = neighbour.Style, Picture = src, Box = box });
                return;
            }
        }
        obstacles.Add(box);
        blocks.Add(new FlowPicture { Box = box, Src = src });
    }

    /// <summary>A long thin horizontal shape that underlines no text is a separator.</summary>
    private static void AddFlowRules(FlowPage fp, List<FlowRun> runs, List<FlowBlock> blocks)
    {
        foreach (var shape in fp.Shapes)
        {
            if (shape.Used || !shape.Thin || shape.Paint is null) continue;
            shape.Used = true;
            if (shape.Box.H >= ThinShapeExtent || shape.Box.W < RuleShare * fp.Box.W || IsWhite(shape.Paint)) continue;
            var underlines = runs.Any(r => r.Box.L - NearPt <= shape.Box.L && shape.Box.R <= r.Box.R + NearPt
                && shape.Box.CenterY >= r.Box.B - NearPt && shape.Box.CenterY <= r.Box.B + UnderlineRiseShare * r.Box.H);
            if (underlines) continue;
            blocks.Add(new FlowRule
            {
                Box = new FlowBox(shape.Box.L, shape.Box.B, shape.Box.R, Math.Max(shape.Box.T, shape.Box.B + MinRulePt)),
                Color = shape.Paint,
            });
        }
    }
}
