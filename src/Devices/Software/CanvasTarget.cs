using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.Text;

namespace Aspose.Pdf.Devices;

public sealed partial class SoftwarePageRenderer
{
    /// <summary>
    /// The drawing surface a page is played onto, where there is one, and whether the page's own
    /// pixels hold something that surface has not been given yet.
    /// </summary>
    /// <remarks>
    /// What the surface can draw itself - a path filled or stroked in one colour, a clip - goes
    /// to it as drawing calls. Everything else is still drawn by this renderer, into its pixel
    /// buffer, which starts clear and stands for a layer above the surface: before the surface
    /// draws or clips anything more, and at the end, what the layer holds is handed over as a
    /// picture and the layer is cleared, so the page's order is kept.
    /// </remarks>
    private sealed class CanvasTarget(ICanvasContext canvas)
    {
        public ICanvasContext Canvas => canvas;

        public bool Pending { get; set; }
    }

    /// <summary>The size in pixels a page takes at a resolution: what a surface must measure for
    /// <see cref="RenderPage(Page, ICanvasContext, int)"/> to fill it.</summary>
    public (int Width, int Height) PagePixelSize(Page page, int dpi)
    {
        var crop = EffectiveCropRect(page);
        var rot = ((page.RotateDegrees % 360) + 360) % 360;
        var sideways = rot == 90 || rot == 270;
        return (PagePixels(sideways ? crop.Height : crop.Width, dpi), PagePixels(sideways ? crop.Width : crop.Height, dpi));
    }

    /// <summary>
    /// Plays a page onto a drawing surface at a resolution. The surface fills, strokes and clips
    /// the page's paths itself; what it has no call for is drawn by this renderer and handed over
    /// as pictures. The surface is taken to be clear and <see cref="PagePixelSize"/> large.
    /// </summary>
    public void RenderPage(Page page, ICanvasContext canvas, int dpi)
    {
        if (page is null) throw new ArgumentNullException(nameof(page));
        if (canvas is null) throw new ArgumentNullException(nameof(canvas));
        RenderPage(page, dpi, dpi, canvas);
    }

    /// <summary>Paints the paper on the surface, as the pixel buffer is painted white.</summary>
    private static void PaintCanvasPaper(ICanvasContext canvas, int pixelW, int pixelH)
    {
        canvas.SetFillColor(255, 255, 255, 255);
        canvas.BeginPath();
        canvas.MoveTo(0, 0);
        canvas.LineTo(pixelW, 0);
        canvas.LineTo(pixelW, pixelH);
        canvas.LineTo(0, pixelH);
        canvas.ClosePath();
        canvas.Fill(false);
    }

    /// <summary>The surface's name for a blend mode of the page: source-over for Normal and for
    /// any name the renderer itself takes as Normal.</summary>
    private static string CanvasBlendName(string? blendMode) => Rasterizer.BlendModes.Parse(blendMode) switch
    {
        Rasterizer.BlendMode.Multiply => "multiply",
        Rasterizer.BlendMode.Screen => "screen",
        Rasterizer.BlendMode.Overlay => "overlay",
        Rasterizer.BlendMode.Darken => "darken",
        Rasterizer.BlendMode.Lighten => "lighten",
        Rasterizer.BlendMode.ColorDodge => "color-dodge",
        Rasterizer.BlendMode.ColorBurn => "color-burn",
        Rasterizer.BlendMode.HardLight => "hard-light",
        Rasterizer.BlendMode.SoftLight => "soft-light",
        Rasterizer.BlendMode.Difference => "difference",
        Rasterizer.BlendMode.Exclusion => "exclusion",
        Rasterizer.BlendMode.Hue => "hue",
        Rasterizer.BlendMode.Saturation => "saturation",
        Rasterizer.BlendMode.Color => "color",
        Rasterizer.BlendMode.Luminosity => "luminosity",
        _ => SourceOver,
    };

    /// <summary>The surface's name for laying what is drawn over what is there.</summary>
    private const string SourceOver = "source-over";

    /// <summary>Whether a blend mode mixes what is drawn with what is under it.</summary>
    private static bool Blends(string? blendMode) => CanvasBlendName(blendMode) != SourceOver;

    /// <summary>
    /// Before this renderer draws something into the pixel layer: a blended thing must be drawn
    /// on a clear layer, since the layer holds no backdrop for it to mix with, so what the layer
    /// holds already is handed over first.
    /// </summary>
    private static void BeginLayerDraw(RenderContext ctx, string? blendMode)
    {
        if (ctx.Target is not null && Blends(blendMode)) FlushPending(ctx);
    }

    /// <summary>
    /// After this renderer drew something into the pixel layer: the layer holds something the
    /// surface has not been given, and a blended thing is handed over at once, for the surface
    /// to mix with what is under it.
    /// </summary>
    private static void EndLayerDraw(RenderContext ctx, string? blendMode)
    {
        if (ctx.Target is not { } target) return;
        target.Pending = true;
        if (Blends(blendMode)) FlushPending(ctx, blendMode);
    }

    /// <summary>
    /// Hands the surface what the pixel layer holds - the rows from the first to the last one
    /// that holds anything, as one picture, mixed with what is under it by a blend mode - and
    /// clears the layer.
    /// </summary>
    private static void FlushPending(RenderContext ctx, string? blendMode = null)
    {
        if (ctx.Target is not { Pending: true } target) return;
        target.Pending = false;
        var pixels = ctx.Pixels;
        var first = Compat.IndexOfNonZero(pixels, 0, pixels.Length);
        if (first < 0) return;
        var rowBytes = ctx.PixelW * 4;
        var top = first / rowBytes;
        var rows = Compat.LastIndexOfNonZero(pixels, 0, pixels.Length) / rowBytes - top + 1;
        var picture = new byte[rows * rowBytes];
        Array.Copy(pixels, top * rowBytes, picture, 0, picture.Length);
        Array.Clear(pixels, top * rowBytes, picture.Length);
        target.Canvas.SetTransform(1, 0, 0, 1, 0, top);
        var blended = SetCanvasBlend(target.Canvas, blendMode);
        target.Canvas.DrawPixels(picture, ctx.PixelW, rows);
        if (blended) target.Canvas.SetBlendMode(SourceOver);
        target.Canvas.SetTransform(1, 0, 0, 1, 0, 0);
    }

    /// <summary>Sets the surface's blend mode for what is drawn next, where it is not Normal;
    /// whether it set one, to be undone after.</summary>
    private static bool SetCanvasBlend(ICanvasContext canvas, string? blendMode)
    {
        var name = CanvasBlendName(blendMode);
        if (name == SourceOver) return false;
        canvas.SetBlendMode(name);
        return true;
    }

    /// <summary>
    /// Whether the surface can paint a path itself: a plain colour, laid over or blended with
    /// what is there. A pattern, a soft mask or a knockout group is this renderer's to draw.
    /// </summary>
    private static bool CanvasPaintsPath(RenderContext ctx, string op, GraphicsState state)
    {
        if (ctx.Target is null || ctx.IsKnockoutGroup || state.SoftMask is not null) return false;
        var fills = op is "f" or "F" or "f*" or "B" or "B*" or "b" or "b*";
        var strokes = op is "S" or "s" or "B" or "B*" or "b" or "b*";
        return (!fills || state.FillPatternName is null) && (!strokes || state.StrokePatternName is null);
    }

    /// <summary>Paints a path: on the drawing surface where there is one and it can, else into
    /// the pixels, which then hold something the surface has not been given.</summary>
    private static void PaintPath(RenderContext ctx, IReadOnlyList<PathCommand> segments, string op, GraphicsState state)
    {
        if (CanvasPaintsPath(ctx, op, state))
        {
            PaintPathOnCanvas(ctx, segments, op, state);
            return;
        }
        var blend = ctx.Target is null ? null : PathBlend(ctx, op, state);
        BeginLayerDraw(ctx, blend);
        DrawPath(ctx, segments, op, state);
        EndLayerDraw(ctx, blend);
    }

    /// <summary>The blend mode a path is painted in: the state's, or the multiply an overprinted
    /// spot colour is drawn with - its fill's where it fills, else its stroke's.</summary>
    private static string PathBlend(RenderContext ctx, string op, GraphicsState state) =>
        op is "f" or "F" or "f*" or "B" or "B*" or "b" or "b*"
            ? PaintBlend(ctx, state.BlendMode, state.OverprintFill, state.FillColorSpace)
            : PaintBlend(ctx, state.BlendMode, state.OverprintStroke, state.StrokeColorSpace);

    /// <summary>
    /// Whether the surface fills the glyphs of the text being shown itself, as outlines: text
    /// laid over or blended with what is there. Text that is gathered into a clip, masked or
    /// part of a knockout group is this renderer's to draw.
    /// </summary>
    private static bool CanvasFillsGlyphs(RenderContext ctx) =>
        ctx.Target is not null && ctx.TextClipAccum is null && ctx.ClipMask is null && !ctx.IsKnockoutGroup
        && ctx.SoftMaskAlpha is null;

    /// <summary>Fills one glyph on the surface: its outline, through the map its rasterised mask
    /// would take, as a path in the text's colour. A glyph of text that does not fill draws nothing.</summary>
    private static void FillGlyphOnCanvas(RenderContext ctx, GlyphOutline outline, int unitsPerEm,
        double effectiveSize, double hScale, double penX, double penY, byte r, byte g, byte b, byte a)
    {
        if (!ctx.TextFills || outline.Contours.Length == 0) return;
        var (ma, mb, mc, md, ox, oy) = GlyphDeviceMap(ctx, unitsPerEm, effectiveSize, hScale, penX, penY);
        var segments = new List<PathCommand>();
        foreach (var contour in outline.Contours)
            AddGlyphContour(segments, contour, p => (ox + p.X * ma + p.Y * mc, oy + p.X * mb + p.Y * md));
        if (segments.Count == 0) return;
        FlushPending(ctx);
        var canvas = ctx.Target!.Canvas;
        canvas.BeginPath();
        foreach (var seg in segments)
        {
            switch (seg.Op)
            {
                case PathOp.MoveTo: canvas.MoveTo(seg.X1, seg.Y1); break;
                case PathOp.LineTo: canvas.LineTo(seg.X1, seg.Y1); break;
                case PathOp.CurveTo: canvas.BezierCurveTo(seg.X1, seg.Y1, seg.X2, seg.Y2, seg.X3, seg.Y3); break;
                case PathOp.Close: canvas.ClosePath(); break;
            }
        }
        canvas.SetFillColor(r, g, b, a);
        var blended = SetCanvasBlend(canvas, ctx.CurrentBlendMode);
        canvas.Fill(false);
        if (blended) canvas.SetBlendMode(SourceOver);
    }

    /// <summary>Fills and strokes a path on the surface as the operator says.</summary>
    private static void PaintPathOnCanvas(RenderContext ctx, IReadOnlyList<PathCommand> segments, string op, GraphicsState state)
    {
        var path = PenGeometry.ClosedForStroke(op, segments);
        if (path.Count == 0 || !PathGeometrySane(path, state.Ctm, ctx)) return;
        FlushPending(ctx);
        var canvas = ctx.Target!.Canvas;
        var fills = op is "f" or "F" or "f*" or "B" or "B*" or "b" or "b*";
        var strokes = op is "S" or "s" or "B" or "B*" or "b" or "b*";
        // A path only stroked with a one-pixel pen is laid on the pixel grid as this renderer hints
        // its rules: a one-pixel line at a fraction of a pixel would come out as two rows of grey.
        if (!strokes || fills || !IsOnePixelPen(ctx, state) || !TryAddHintedPath(ctx, canvas, path, state.Ctm, PenPixels(ctx, state)))
            AddCanvasPath(ctx, canvas, path, state.Ctm);
        if (fills)
        {
            canvas.SetFillColor(ColorByte.Of(state.FillR), ColorByte.Of(state.FillG), ColorByte.Of(state.FillB), ColorByte.Of(state.FillAlpha));
            var blended = SetCanvasBlend(canvas, PaintBlend(ctx, state.BlendMode, state.OverprintFill, state.FillColorSpace));
            canvas.Fill(op is "f*" or "B*" or "b*");
            if (blended) canvas.SetBlendMode(SourceOver);
        }
        if (strokes)
        {
            var blended = SetCanvasBlend(canvas, PaintBlend(ctx, state.BlendMode, state.OverprintStroke, state.StrokeColorSpace));
            StrokeCanvasPath(ctx, canvas, state);
            if (blended) canvas.SetBlendMode(SourceOver);
        }
    }

    /// <summary>The widest pen, in pixels, this renderer draws as a line one pixel wide: one
    /// that rounds to a pixel, or is thinner.</summary>
    private const double OnePixelPenLimitPx = 1.5;

    /// <summary>How near, in pixels, a one-pixel rule must lie to the half-pixel grid for this
    /// renderer to lay it there: just under a quarter, so a rule midway between stays where it is.</summary>
    private const double RuleSnapBandPx = 0.24;

    /// <summary>How wide the state's pen is on the page, in pixels.</summary>
    private static double PenPixels(RenderContext ctx, GraphicsState state)
    {
        var ctm = state.Ctm;
        return state.LineWidth * Math.Sqrt(Math.Abs(ctm[0] * ctm[3] - ctm[1] * ctm[2])) * ctx.Scale;
    }

    /// <summary>Whether the state's pen is drawn one pixel wide, as this renderer draws a pen that
    /// rounds to a pixel or is thinner.</summary>
    private static bool IsOnePixelPen(RenderContext ctx, GraphicsState state)
    {
        var pen = PenPixels(ctx, state);
        return !(pen > 0) || pen < OnePixelPenLimitPx;
    }

    /// <summary>
    /// Where this renderer lays a one-pixel rule across its run: the rule's own place moved by
    /// half the pen (the path is the rule's top or left edge, unless pixels are read from their
    /// centres), then onto the half-pixel grid where it lies near it - on a pixel's middle it
    /// fills one row, on a pixel's edge it shares two.
    /// </summary>
    private static double RulePosition(double position, double penPixels)
    {
        var shifted = PixelCentreOrigin ? position : position + Math.Max(1, penPixels) / 2;
        var onGrid = Math.Round(shifted * 2) / 2;
        return Math.Abs(shifted - onGrid) < RuleSnapBandPx ? onGrid : shifted;
    }

    /// <summary>A figure of a path of straight lines, in pixels.</summary>
    private sealed class LineFigure
    {
        public List<(double X, double Y)> Points { get; } = [];

        public bool Closed { get; set; }
    }

    /// <summary>
    /// Builds on the surface a path of straight lines a one-pixel pen strokes, its level and
    /// upright runs laid where this renderer lays such rules (see <see cref="RulePosition"/>): a
    /// point on a level run takes the rule's row, one on an upright run its column, a corner
    /// both. A path with a curve is not hinted, and false says so.
    /// </summary>
    private static bool TryAddHintedPath(RenderContext ctx, ICanvasContext canvas, IReadOnlyList<PathCommand> segments,
        double[] ctm, double penPixels)
    {
        var figures = new List<LineFigure>();
        LineFigure? current = null;
        LineFigure StartFigure((double X, double Y) point)
        {
            var figure = new LineFigure();
            figure.Points.Add(point);
            figures.Add(figure);
            return figure;
        }

        foreach (var seg in segments)
        {
            switch (seg.Op)
            {
                case PathOp.MoveTo:
                    current = StartFigure(DevicePoint(ctx, ctm, seg.X1, seg.Y1));
                    break;
                case PathOp.LineTo:
                    current ??= StartFigure(DevicePoint(ctx, ctm, seg.X1, seg.Y1));
                    current.Points.Add(DevicePoint(ctx, ctm, seg.X1, seg.Y1));
                    break;
                case PathOp.Rect:
                {
                    var corner = DevicePoint(ctx, ctm, seg.X1, seg.Y1);
                    var rect = StartFigure(corner);
                    rect.Points.Add(DevicePoint(ctx, ctm, seg.X1 + seg.X2, seg.Y1));
                    rect.Points.Add(DevicePoint(ctx, ctm, seg.X1 + seg.X2, seg.Y1 + seg.Y2));
                    rect.Points.Add(DevicePoint(ctx, ctm, seg.X1, seg.Y1 + seg.Y2));
                    rect.Closed = true;
                    current = StartFigure(corner);
                    break;
                }
                case PathOp.Close:
                    if (current is null) break;
                    current.Closed = true;
                    current = StartFigure(current.Points[0]);
                    break;
                default:
                    return false;
            }
        }

        canvas.BeginPath();
        foreach (var figure in figures) AddHintedFigure(canvas, figure, penPixels);
        return true;
    }

    /// <summary>Adds one figure of straight lines to the surface's path, its level and upright
    /// runs laid as this renderer lays one-pixel rules.</summary>
    private static void AddHintedFigure(ICanvasContext canvas, LineFigure figure, double penPixels)
    {
        const double LevelTolerancePx = 0.001;
        var points = figure.Points;
        var count = points.Count;
        var rowOf = new bool[count];
        var columnOf = new bool[count];
        var runs = figure.Closed ? count : count - 1;
        for (var i = 0; i < runs; i++)
        {
            var j = (i + 1) % count;
            var dx = Math.Abs(points[j].X - points[i].X);
            var dy = Math.Abs(points[j].Y - points[i].Y);
            if (dy < LevelTolerancePx && dx > LevelTolerancePx) rowOf[i] = rowOf[j] = true;
            else if (dx < LevelTolerancePx && dy > LevelTolerancePx) columnOf[i] = columnOf[j] = true;
        }
        for (var i = 0; i < count; i++)
        {
            var x = columnOf[i] ? RulePosition(points[i].X, penPixels) : points[i].X;
            var y = rowOf[i] ? RulePosition(points[i].Y, penPixels) : points[i].Y;
            if (i == 0) canvas.MoveTo(x, y);
            else canvas.LineTo(x, y);
        }
        if (figure.Closed) canvas.ClosePath();
    }

    /// <summary>
    /// Strokes the surface's path with the state's pen. The pen is shaped by the page's own
    /// transform, set for the stroke alone, so a pen under a skewed transform is skewed with it;
    /// a pen that rounds to a pixel or is thinner is drawn one pixel wide, as this renderer draws it.
    /// </summary>
    private static void StrokeCanvasPath(RenderContext ctx, ICanvasContext canvas, GraphicsState state)
    {
        var ctm = state.Ctm;
        var scale = ctx.Scale;
        var penScale = Math.Sqrt(Math.Abs(ctm[0] * ctm[3] - ctm[1] * ctm[2])) * scale;
        canvas.SetStrokeColor(ColorByte.Of(state.StrokeR), ColorByte.Of(state.StrokeG), ColorByte.Of(state.StrokeB),
            (byte)Math.Round(Compat.Clamp(state.StrokeAlpha, 0, 1) * 255));
        if (IsOnePixelPen(ctx, state))
        {
            canvas.SetLine(1, state.LineCap, state.LineJoin, state.MiterLimit);
            canvas.SetLineDash(state.DashArray.Select(d => d * penScale).ToArray(), state.DashPhase * penScale);
            canvas.Stroke();
            return;
        }
        canvas.SetTransform(ctm[0] * scale, -ctm[1] * scale, ctm[2] * scale, -ctm[3] * scale,
            (ctm[4] - ctx.MediaBox.LLX) * scale, ctx.PixelH - (ctm[5] - ctx.MediaBox.LLY) * scale);
        canvas.SetLine(state.LineWidth, state.LineCap, state.LineJoin, state.MiterLimit);
        canvas.SetLineDash(state.DashArray, state.DashPhase);
        canvas.Stroke();
        canvas.SetTransform(1, 0, 0, 1, 0, 0);
    }

    /// <summary>Narrows the surface's clip to a path.</summary>
    private static void ClipOnCanvas(RenderContext ctx, IReadOnlyList<PathCommand> segments, GraphicsState state, bool evenOdd)
    {
        if (segments.Count == 0 || !PathGeometryFinite(segments, state.Ctm, ctx)) return;
        FlushPending(ctx);
        var canvas = ctx.Target!.Canvas;
        AddCanvasPath(ctx, canvas, segments, state.Ctm);
        canvas.Clip(evenOdd);
    }

    /// <summary>Builds a path on the surface, its points taken through a transform to pixels.</summary>
    private static void AddCanvasPath(RenderContext ctx, ICanvasContext canvas, IReadOnlyList<PathCommand> segments, double[] ctm)
    {
        void Curve(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            var (ax, ay) = DevicePoint(ctx, ctm, x1, y1);
            var (bx, by) = DevicePoint(ctx, ctm, x2, y2);
            var (cx, cy) = DevicePoint(ctx, ctm, x3, y3);
            canvas.BezierCurveTo(ax, ay, bx, by, cx, cy);
        }

        canvas.BeginPath();
        double currentX = 0, currentY = 0;
        foreach (var seg in segments)
        {
            switch (seg.Op)
            {
                case PathOp.MoveTo:
                {
                    var (x, y) = DevicePoint(ctx, ctm, seg.X1, seg.Y1);
                    canvas.MoveTo(x, y);
                    (currentX, currentY) = (seg.X1, seg.Y1);
                    break;
                }
                case PathOp.LineTo:
                {
                    var (x, y) = DevicePoint(ctx, ctm, seg.X1, seg.Y1);
                    canvas.LineTo(x, y);
                    (currentX, currentY) = (seg.X1, seg.Y1);
                    break;
                }
                case PathOp.CurveTo:
                    Curve(seg.X1, seg.Y1, seg.X2, seg.Y2, seg.X3, seg.Y3);
                    (currentX, currentY) = (seg.X3, seg.Y3);
                    break;
                // `v`: the first control point is the current point.
                case PathOp.CurveToV:
                    Curve(currentX, currentY, seg.X1, seg.Y1, seg.X2, seg.Y2);
                    (currentX, currentY) = (seg.X2, seg.Y2);
                    break;
                // `y`: the second control point is the end point.
                case PathOp.CurveToY:
                    Curve(seg.X1, seg.Y1, seg.X2, seg.Y2, seg.X2, seg.Y2);
                    (currentX, currentY) = (seg.X2, seg.Y2);
                    break;
                case PathOp.Rect:
                {
                    var (x0, y0) = DevicePoint(ctx, ctm, seg.X1, seg.Y1);
                    var (x1, y1) = DevicePoint(ctx, ctm, seg.X1 + seg.X2, seg.Y1);
                    var (x2, y2) = DevicePoint(ctx, ctm, seg.X1 + seg.X2, seg.Y1 + seg.Y2);
                    var (x3, y3) = DevicePoint(ctx, ctm, seg.X1, seg.Y1 + seg.Y2);
                    canvas.MoveTo(x0, y0);
                    canvas.LineTo(x1, y1);
                    canvas.LineTo(x2, y2);
                    canvas.LineTo(x3, y3);
                    canvas.ClosePath();
                    (currentX, currentY) = (seg.X1, seg.Y1);
                    break;
                }
                case PathOp.Close:
                    canvas.ClosePath();
                    break;
            }
        }
    }



    /// <summary>Clips the surface to a form's bounding box under the form's transform, where the
    /// form states one.</summary>
    private static void ClipCanvasToFormBox(RenderContext ctx, PdfDictionary formDict, double[] effectiveCtm)
    {
        if (formDict.Get("BBox") is not PdfArray bbox || bbox.Count < 4) return;
        double x0 = NumFrom(bbox[0]), y0 = NumFrom(bbox[1]), x1 = NumFrom(bbox[2]), y1 = NumFrom(bbox[3]);
        var box = new List<PathCommand> { new(PathOp.Rect, Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0), Math.Abs(y1 - y0)) };
        AddCanvasPath(ctx, ctx.Target!.Canvas, box, effectiveCtm);
        ctx.Target.Canvas.Clip(false);
    }
}
