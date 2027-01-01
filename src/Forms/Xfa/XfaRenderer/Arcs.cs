using System.Globalization;
using System.Xml;

namespace Aspose.Pdf.Forms.Xfa;

internal static partial class XfaRenderer
{
    /// <summary>The thickness of an arc's edge that names none.</summary>
    private const double DefaultEdgeThickness = 0.5;

    /// <summary>
    /// A draw whose value is an arc: the ellipse inscribed in the draw's box - a circle of the box's shorter side
    /// when it says <c>circular</c> - filled when the arc has a fill and it sweeps the whole way round, and stroked
    /// along its sweep unless its edge is hidden. A designer's numbered marks are such draws: a filled disc under a
    /// white digit, which came out as nothing and left the digit white on white.
    /// </summary>
    /// <returns>Whether the draw's value is an arc.</returns>
    private static bool PaintArc(Ctx ctx, XmlElement e, double x, double y, double w, double h)
    {
        var arc = FirstChild(e, "value") is { } value
            ? value.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == "arc")
            : null;
        if (arc is null) return false;
        if (w <= 0 || h <= 0) return true;
        if (arc.GetAttribute("circular") == "1")
        {
            // A circle of the shorter side, in the middle of the box.
            var side = Math.Min(w, h);
            x += (w - side) / 2;
            y += (h - side) / 2;
            w = h = side;
        }

        var start = Angle(arc.GetAttribute("startAngle"), 0);
        var sweep = Angle(arc.GetAttribute("sweepAngle"), FullTurn);
        var whole = Math.Abs(sweep) >= FullTurn;
        if (whole && ColorOf(FirstChild(arc, "fill")) is { } fill)
            ctx.Items.Add(new Item { Kind = "ellipse", X = x, Y = ctx.PageH - (y + h), W = w, H = h, Color = fill });
        var edge = FirstChild(arc, "edge");
        if (edge is not null && edge.GetAttribute("presence") is "hidden" or "invisible") return true;
        var thickness = edge is null ? DefaultEdgeThickness : Len(edge.GetAttribute("thickness"), DefaultEdgeThickness);
        if (thickness <= 0) return true;
        ctx.Items.Add(new Item
        {
            Kind = "arc", X = x, Y = ctx.PageH - (y + h), W = w, H = h, Color = ColorOf(edge) ?? new double[] { 0, 0, 0 },
            FontSize = thickness, Start = start, Sweep = whole ? FullTurn : sweep,
        });
        return true;
    }

    private static double Angle(string text, double otherwise) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var degrees) ? degrees : otherwise;

    /// <summary>Fills an ellipse item or strokes an arc item: the curve runs counter-clockwise from its start
    /// angle, three o'clock being zero, in cubics of a quarter turn at most.</summary>
    private static void EmitArc(Content.ContentStreamBuilder b, Item it)
    {
        double rx = it.W / 2, ry = it.H / 2, cx = it.X + rx, cy = it.Y + ry;
        var sweep = it.Kind == "ellipse" ? FullTurn : it.Sweep;
        var pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / QuarterTurn));
        var step = sweep / pieces * Math.PI / 180;
        // The control points of a cubic over an angle t lie 4/3 tan(t/4) along the tangents.
        var reach = 4.0 / 3 * Math.Tan(step / 4);
        var angle = it.Kind == "ellipse" ? 0 : it.Start * Math.PI / 180;
        b.SaveState();
        if (it.Kind == "ellipse") b.SetFillColor(it.Color[0], it.Color[1], it.Color[2]);
        else b.SetStrokeColor(it.Color[0], it.Color[1], it.Color[2]).SetLineWidth(it.FontSize);
        b.MoveTo(cx + rx * Math.Cos(angle), cy + ry * Math.Sin(angle));
        for (var piece = 0; piece < pieces; piece++)
        {
            var next = angle + step;
            b.CurveTo(
                cx + rx * (Math.Cos(angle) - reach * Math.Sin(angle)), cy + ry * (Math.Sin(angle) + reach * Math.Cos(angle)),
                cx + rx * (Math.Cos(next) + reach * Math.Sin(next)), cy + ry * (Math.Sin(next) - reach * Math.Cos(next)),
                cx + rx * Math.Cos(next), cy + ry * Math.Sin(next));
            angle = next;
        }
        if (it.Kind == "ellipse") b.Fill();
        else b.Stroke();
        b.RestoreState();
    }
}
