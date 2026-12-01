using System.Text;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Shading;
using Aspose.Pdf.Text;

namespace Aspose.Pdf;

public sealed partial class Page
{
    /// <summary>The underline-removal predicate: true for a content operator that belongs to a
    /// removed underline (its paint, or a rule matched to a doomed fragment). A path operand is
    /// compared where it lies on the page (<paramref name="pageGeometry"/>): a rectangle by its
    /// box, a stroked rule's <c>m</c>/<c>l</c> point by the rule's line and either end.</summary>
    private static bool IsRemovedUnderlineOp(Operator op, System.Collections.Generic.HashSet<Operator> doomedPaint,
        List<(double Llx, double Lly, double Urx, double Ury)> targets, System.Collections.Generic.Dictionary<Operator, Operator> paintOfRe,
        System.Collections.Generic.Dictionary<Operator, (double X1, double Y1, double X2, double Y2)> pageGeometry)
    {
        if (doomedPaint.Remove(op)) return true;
        if (!pageGeometry.TryGetValue(op, out var g)) return false;
        if (double.IsNaN(g.X2))
        {
            // A stroked-line underline ("x1 y m x2 y l S") was captured as the thin box round its
            // stroke. Splice both path points that sit on the captured line at either of its ends
            // (a rule under turned text stands upright: its ends are the box's top and bottom);
            // the leftover S strokes an empty path and paints nothing.
            foreach (var t in targets)
            {
                if (Math.Abs(g.Y1 - (t.Lly + t.Ury) / 2) < 0.75 &&
                    (Math.Abs(g.X1 - t.Llx) < 0.75 || Math.Abs(g.X1 - t.Urx) < 0.75))
                    return true;
                if (Math.Abs(g.X1 - (t.Llx + t.Urx) / 2) < 0.75 &&
                    (Math.Abs(g.Y1 - t.Lly) < 0.75 || Math.Abs(g.Y1 - t.Ury) < 0.75))
                    return true;
            }
            return false;
        }
        if (targets.Any(t => Math.Abs(g.X1 - t.Llx) < 0.5 && Math.Abs(g.Y1 - t.Lly) < 0.5 &&
                Math.Abs(g.X2 - t.Urx) < 0.5 && Math.Abs(g.Y2 - t.Ury) < 0.5))
        {
            if (paintOfRe.TryGetValue(op, out var paint)) doomedPaint.Add(paint);
            return true;
        }
        return false;
    }

    /// <summary>One walk over the page operators for the removal pass: the paint operator each
    /// <c>re</c> takes with it, the rectangles that only set a clip, and where every <c>re</c>,
    /// <c>m</c> and <c>l</c> lies on the PAGE - its operands put through the CTM in force where it
    /// stands (a rectangle as its box, a point with no second corner). A rule drawn as
    /// <c>0 0 m W 0 l</c> under its own <c>cm</c> shares its raw operands with every other rule
    /// drawn that way, so raw operands cannot tell the captured one from the rest.</summary>
    private static System.Collections.Generic.Dictionary<Operator, (double X1, double Y1, double X2, double Y2)> LocateRemovalCandidates(
        List<Operator> scan, System.Collections.Generic.Dictionary<Operator, Operator> paintOfRe, System.Collections.Generic.HashSet<Operator> clipRects)
    {
        var geometry = new System.Collections.Generic.Dictionary<Operator, (double X1, double Y1, double X2, double Y2)>();
        var ctm = new Matrix(1, 0, 0, 1, 0, 0);
        var saved = new Stack<Matrix>();
        for (var i = 0; i < scan.Count; i++)
        {
            var op = scan[i];
            var cmd = op.CommandName;
            if (op is GSave || cmd == "q") { saved.Push(ctm); continue; }
            if (op is GRestore || cmd == "Q") { if (saved.Count > 0) ctm = saved.Pop(); continue; }
            if (op is ConcatenateMatrix cmOp) { ctm = cmOp.Matrix.Multiply(ctm); continue; }
            if (cmd == "cm")
            {
                if (ParseLeadingNumbers(op.ToString()) is { Length: >= 6 } m)
                    ctm = new Matrix(m[0], m[1], m[2], m[3], m[4], m[5]).Multiply(ctm);
                continue;
            }
            if (op is Re || cmd == "re")
            {
                if (RectOperands(op) is not { } r) continue;
                var (x1, y1) = OnPage(r.X, r.Y, ctm);
                var (x2, y2) = OnPage(r.X + r.W, r.Y, ctm);
                var (x3, y3) = OnPage(r.X + r.W, r.Y + r.H, ctm);
                var (x4, y4) = OnPage(r.X, r.Y + r.H, ctm);
                geometry[op] = (Math.Min(Math.Min(x1, x2), Math.Min(x3, x4)), Math.Min(Math.Min(y1, y2), Math.Min(y3, y4)),
                    Math.Max(Math.Max(x1, x2), Math.Max(x3, x4)), Math.Max(Math.Max(y1, y2), Math.Max(y3, y4)));
                // A spliced `re` takes its PAINT operator with it. Removing the rectangle alone left
                // a bare `f*` behind, which fills whatever path happens to be current - an operator
                // list that reads as valid but is not what the page draws. A rectangle that sets a
                // clip paints nothing: a cell clip sharing the geometry of a captured cell background
                // stays, or every run drawn under it loses its clip.
                for (var j = i + 1; j < scan.Count && j <= i + 2; j++)
                {
                    var next = scan[j].CommandName;
                    if (next is "f" or "F" or "f*" or "b" or "b*" or "B" or "B*" or "n" or "s" or "S")
                    { paintOfRe[op] = scan[j]; break; }
                    if (next is not ("W" or "W*")) break;
                    clipRects.Add(op);
                }
                continue;
            }
            if (op is MoveTo || op is LineTo || cmd is "m" or "l")
            {
                if (PointOperands(op) is not { } p) continue;
                var (px, py) = OnPage(p.X, p.Y, ctm);
                geometry[op] = (px, py, double.NaN, double.NaN);
            }
        }
        return geometry;
    }

    private static (double X, double Y) OnPage(double x, double y, Matrix ctm)
        => (ctm.A * x + ctm.C * y + ctm.E, ctm.B * x + ctm.D * y + ctm.F);

    /// <summary>The box <paramref name="box"/> carried by <paramref name="m"/>: the bounds of its four corners there.</summary>
    private static (double Llx, double Lly, double Urx, double Ury) Carried((double Llx, double Lly, double Urx, double Ury) box, Matrix m)
    {
        var (x1, y1) = OnPage(box.Llx, box.Lly, m);
        var (x2, y2) = OnPage(box.Urx, box.Lly, m);
        var (x3, y3) = OnPage(box.Urx, box.Ury, m);
        var (x4, y4) = OnPage(box.Llx, box.Ury, m);
        return (Math.Min(Math.Min(x1, x2), Math.Min(x3, x4)), Math.Min(Math.Min(y1, y2), Math.Min(y3, y4)),
            Math.Max(Math.Max(x1, x2), Math.Max(x3, x4)), Math.Max(Math.Max(y1, y2), Math.Max(y3, y4)));
    }

    /// <summary>Content operators materialize lazily as generic operators, so the operands are read
    /// from the typed class when there is one and parsed from the serialized form otherwise.</summary>
    private static (double X, double Y, double W, double H)? RectOperands(Operator op)
    {
        if (op is Re re) return (re.X, re.Y, re.Width, re.Height);
        var nums = ParseLeadingNumbers(op.ToString());
        return nums is { Length: >= 4 } ? (nums[0], nums[1], nums[2], nums[3]) : null;
    }

    private static (double X, double Y)? PointOperands(Operator op)
    {
        if (op is MoveTo mv) return (mv.X, mv.Y);
        if (op is LineTo lt) return (lt.X, lt.Y);
        var nums = ParseLeadingNumbers(op.ToString());
        return nums is { Length: >= 2 } ? (nums[0], nums[1]) : null;
    }
}
