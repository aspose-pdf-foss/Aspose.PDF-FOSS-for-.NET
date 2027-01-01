using System.Runtime.InteropServices;
using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.Devices.Rasterizer;
using Aspose.Pdf.IO;
using Aspose.Pdf.Shading;
using Aspose.Pdf.Text;

namespace Aspose.Pdf.Devices;

public sealed partial class SoftwarePageRenderer
{
    private static void DrawPath(RenderContext ctx, IReadOnlyList<PathCommand> segments,
        string op, GraphicsState state)
    {
        var dp = new DrawPathState();
        dp.ctx = ctx;
        dp.segments = PenGeometry.ClosedForStroke(op, segments);
        dp.op = op;
        dp.state = state;
        if (dp.segments.Count == 0) return;

        dp.doFill = dp.op is "f" or "F" or "f*" or "B" or "B*" or "b" or "b*";
        dp.doStroke = dp.op is "S" or "s" or "B" or "B*" or "b" or "b*";
        dp.evenOdd = dp.op is "f*" or "B*" or "b*";

        if (!dp.doFill && !dp.doStroke) return;
        if (!PathGeometrySane(dp.segments, dp.state.Ctm, dp.ctx)) return;
        if (PathMissesCanvas(dp.ctx, dp.segments, dp.state, dp.doStroke)) return;

        // Inherit the active blend mode for the fill/stroke pixels.
        dp.ctx.CurrentBlendMode = dp.state.BlendMode;
        dp.ctx.SoftMaskAlpha = dp.state.SoftMask is { } sm__ ? ResolveSoftMaskAlpha(dp.ctx, sm__) : null;

        dp.ctm = dp.state.Ctm;

        dp.edgeTable = BuildPathEdgeTable(dp.segments, dp.ctm, dp.ctx);

        dp.clip = dp.state.ClipMask;

        if (dp.doFill)
        {
            dp.ctx.CurrentBlendMode = PaintBlend(dp.ctx, dp.state.BlendMode, dp.state.OverprintFill, dp.state.FillColorSpace);
            FillPathInterior(dp);
        }

        if (dp.doStroke)
        {
            dp.ctx.CurrentBlendMode = PaintBlend(dp.ctx, dp.state.BlendMode, dp.state.OverprintStroke, dp.state.StrokeColorSpace);
            StrokePath(dp);
        }
    }

    /// <summary>Whether a path, with the reach of its stroke, lies wholly off the canvas and so
    /// paints nothing on it. A page drawn in strips shows each strip all of its figures, and most
    /// of them lie in another strip.</summary>
    private static bool PathMissesCanvas(RenderContext ctx, IReadOnlyList<PathCommand> segments,
        GraphicsState state, bool stroked)
    {
        if (ctx.Target is not null) return false;
        var (left, top, right, bottom) = PathDeviceBounds(segments, state.Ctm, ctx);
        if (right < left) return false;
        var reach = stroked ? StrokeReach(ctx, state) : 0;
        return MissesCanvas(ctx, (left - reach, top - reach, right + reach, bottom + reach));
    }

    /// <summary>The farthest a stroke can paint from its path, in pixels: half the pen's width at
    /// the matrix's largest stretch, drawn out by a mitre or a square cap. No less than a pixel, as
    /// the thinnest line is still drawn.</summary>
    private static double StrokeReach(RenderContext ctx, GraphicsState state)
    {
        const double SquareCapReach = 2;
        var ctm = state.Ctm;
        var stretch = Math.Abs(ctm[0]) + Math.Abs(ctm[1]) + Math.Abs(ctm[2]) + Math.Abs(ctm[3]);
        var half = Math.Max(1, state.LineWidth / 2 * stretch * ctx.Scale);
        return half * Math.Max(SquareCapReach, state.MiterLimit);
    }
}
