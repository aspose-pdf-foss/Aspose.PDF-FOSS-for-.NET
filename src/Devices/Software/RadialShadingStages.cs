using System.Runtime.InteropServices;
using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.Devices.Rasterizer;
using Aspose.Pdf.IO;
using Aspose.Pdf.Shading;
using Aspose.Pdf.Text;

namespace Aspose.Pdf.Devices;

public sealed partial class SoftwarePageRenderer : IPageRenderer
{
    /// <summary>The stages of the radial shading draw: one device row at a time.</summary>
    private static void DrawRadialRow(RadialShadingState rs, int py, int xStart, int xEnd, double x0u, double y0u)
    {
        var uy = rs.mbLly + (rs.ctx.PixelH - py - 0.5) * rs.invScale;
        var rowBase = py * rs.ctx.PixelW;
        for (var px = xStart; px < xEnd; px++)
        {
            if (rs.ctx.ClipMask is { } mask && mask[rowBase + px] == 0) continue;

            var ux = rs.mbLlx + (px + 0.5) * rs.invScale;

            if (rs.bboxLocal is not null && rs.inv is not null)
            {
                var (lx, ly) = TransformPoint(rs.inv, ux, uy);
                if (lx < rs.bboxLocal[0] || lx > rs.bboxLocal[2] ||
                    ly < rs.bboxLocal[1] || ly > rs.bboxLocal[3])
                    continue;
            }

            var fx = ux - x0u;
            var fy = uy - y0u;

            // (fx - t*cdx)^2 + (fy - t*cdy)^2 = (r0 + t*dr)^2
            // qa*t^2 - 2*qb*t + qc = 0, pick the larger root in [0, 1].
            var qa = rs.cdx * rs.cdx + rs.cdy * rs.cdy - rs.dr * rs.dr;
            var qb = fx * rs.cdx + fy * rs.cdy + rs.r0 * rs.dr;
            var qc = fx * fx + fy * fy - rs.r0 * rs.r0;

            double larger, smaller;
            if (Math.Abs(qa) < 1e-12)
            {
                if (Math.Abs(qb) < 1e-12) continue;
                larger = smaller = qc / (2 * qb);
            }
            else
            {
                var disc = qb * qb - qa * qc;
                if (disc < 0) continue;
                var sq = Math.Sqrt(disc);
                var t1 = (qb + sq) / qa;
                var t2 = (qb - sq) / qa;
                (larger, smaller) = t1 >= t2 ? (t1, t2) : (t2, t1);
            }

            // Of the circles through the pixel the one painted last is its colour: the larger root
            // while the shading reaches it - past an end only when that end is extended - else the
            // smaller. Taking the larger root alone left the far side of a cone's end circle open,
            // where that root lies beyond the end and the smaller one is the circle that paints.
            var t = double.NaN;
            for (var pick = 0; pick < 2 && double.IsNaN(t); pick++)
            {
                var candidate = pick == 0 ? larger : smaller;
                if (double.IsNaN(candidate) || rs.r0 + candidate * rs.dr < 0) continue;
                if (candidate > 1) { if (rs.extendAfter) t = 1; }
                else if (candidate < 0) { if (rs.extendBefore) t = 0; }
                else t = candidate;
            }
            if (double.IsNaN(t)) continue;

            rs.input[0] = rs.domLo + t * rs.domLen;
            var col = EvaluateInPlace(rs.radial.Function!, rs.input, ref rs.output);
            if (col is null) continue;

            var (r, g, b) = ComponentsToRgb(col, rs.csName, rs.radial.TintTransform, rs.radial.AltSpaceName);
            SetPixel(rs.ctx, px, py, r, g, b, rs.alpha);
        }
    }
}
