using System;
using System.Collections.Generic;

namespace Aspose.Pdf.Converters;

// AN INLINE ELEMENT'S FRAME (the column and positioned claims'): an inline element with a border, or
// a ground with padding or rounded corners (a label `<strong>` on a gold ground, 8px of padding, a 1px
// frame with 5px corners), is drawn across the lines it runs over as the browsers draw it - each
// line's fragment fills the element's content area out by its padding and border above and below
// (the line keeps its height: the ground overlaps the lines next to it, a later line's ground over an
// earlier one's), its first fragment carries the left padding, border and corners, its last the right
// ones, and the fragments between are open at both ends (`box-decoration-break: slice`).
internal static partial class HtmlToPdfConverter
{
    /// <summary>A framed inline element: its box properties and its own text style (the content area's face).</summary>
    private sealed class FbInlineFrame
    {
#pragma warning disable S3218 // data-only nested type: its members are always reached through an instance
        public FbBoxProps P = null!;
        public FbStyle St = null!;
#pragma warning restore S3218
    }

    /// <summary>One line's piece of a framed element: its extent in the line and whether it holds the element's start or end.</summary>
    private sealed class FbFrameFragment
    {
#pragma warning disable S3218 // data-only nested type: its members are always reached through an instance
        public FbInlineFrame F = null!;
        public double X0 = double.MaxValue, X1 = double.MinValue;
        public bool Start, End;
#pragma warning restore S3218
    }

    /// <summary>The frame of an inline element the column claims draw, or null: one with a visible
    /// border, or a ground with padding or rounded corners.</summary>
    private static FbInlineFrame? FbInlineFrameOf(FbState fb, FbBoxProps p, FbStyle st)
    {
        if (!fb.columns) return null;
        var grounded = p.BgRgb is not null && (p.Pad.V > 0 || p.Pad.H > 0 || p.Radii is not null);
        return p.HasVisibleBorder || grounded ? new FbInlineFrame { P = p, St = st } : null;
    }

    /// <summary>The spacer an inline element's margin, padding and border stand off its content by,
    /// marking where its frame starts (or ends).</summary>
    private static FbItem FbInlineEdge(double adv, FbStyle st, FbInlineFrame? frame, bool start)
    {
        var edge = FbItem.Spacer(adv, st);
        if (frame is null) return edge;
        edge.Frame = frame;
        edge.FrameStart = start;
        edge.FrameEnd = !start;
        return edge;
    }

    /// <summary>Paint the frames of the line's framed fragments, before the line's text.</summary>
    private static void FbPaintInlineFrames(FbState fb, FbLine line)
    {
        List<FbFrameFragment>? frags = null;
        foreach (var it in line.Items)
        {
            var f = it.Frame ?? it.St.Frame;
            // (a space at either end of a fragment hangs outside it)
            if (f is null || it.IsBreak || it.IsSpace) continue;
            frags ??= new List<FbFrameFragment>();
            var frag = frags.Find(g => ReferenceEquals(g.F, f));
            if (frag is null)
            {
                frag = new FbFrameFragment { F = f };
                frags.Add(frag);
            }
            double x0 = it.X, x1 = it.X + it.Adv;
            if (it.FrameStart) { frag.Start = true; x0 = x1 = it.X + f.P.Margin.L; }
            else if (it.FrameEnd) { frag.End = true; x0 = x1 = it.X + it.Adv - f.P.Margin.R; }
            frag.X0 = Math.Min(frag.X0, x0);
            frag.X1 = Math.Max(frag.X1, x1);
        }
        if (frags is null) return;
        foreach (var g in frags) FbPaintFrameFragment(fb, line, g);
    }

    private static void FbPaintFrameFragment(FbState fb, FbLine line, FbFrameFragment g)
    {
        var p = g.F.P;
        var b = p.Border;
        var m = FbStyleMetrics(fb, g.F.St);
        double left = line.X + g.X0, right = line.X + g.X1;
        var top = line.Y + line.Above - m.asc * g.F.St.Pt - p.Pad.T - b.T;
        var h = (m.asc + m.desc) * g.F.St.Pt + p.Pad.V + b.V;
        if (right - left <= FbEpsilon || h <= 0) return;
        var (page, py) = FbPageOf(fb, top);
        var y = fb.pageH - py - h;
        var w = right - left;
        // (an open end reaches past the fragment and is cut off at its edge: no side, no corners there)
        var reach = Math.Max(b.L, b.R) + (p.Radii is null ? 0 : h) + 1;
        double x = left - (g.Start ? 0 : reach), wx = w + (g.Start ? 0 : reach) + (g.End ? 0 : reach);
        var r = p.Radii is { } radii ? FbCornerRadii(radii, wx, h) : new double[4];
        var uniform = p.BorderSideRgb is null && b.T > 0 && Math.Abs(b.T - b.R) <= FbEpsilon && Math.Abs(b.T - b.B) <= FbEpsilon && Math.Abs(b.T - b.L) <= FbEpsilon;
        var sb = FbOps(fb, page);
        sb.Append(Compat.Format(fb.invc, $"q {left:0.###} {y:0.###} {w:0.###} {h:0.###} re W n "));
        if (p.BgRgb is { } bg)
        {
            sb.Append(Compat.Format(fb.invc, $"{bg} rg "));
            FbRoundedPath(fb, sb, x, y, wx, h, r);
            sb.Append("f ");
        }
        if (uniform)
        {
            var half = b.T / 2;
            sb.Append(Compat.Format(fb.invc, $"{p.BorderRgb} RG {b.T:0.###} w "));
            FbRoundedPath(fb, sb, x + half, y + half, wx - b.T, h - b.T, Array.ConvertAll(r, v => Math.Max(0, v - half)));
            sb.Append("S ");
        }
        sb.Append("Q\n");
        if (uniform || !p.HasVisibleBorder) return;
        // (sides of their own widths or colours: straight, the open ends without theirs)
        string? Side(int i) => p.BorderSideRgb is { } sides ? sides[i] switch { "" => null, null => p.BorderRgb, var s => s } : p.BorderRgb;
        if (Side(0) is { } t) FbStrokeH(fb, left, right, top + b.T / 2, t, b.T);
        if (Side(2) is { } bt) FbStrokeH(fb, left, right, top + h - b.B / 2, bt, b.B);
        if (g.Start && Side(3) is { } l) FbStrokeV(fb, left + b.L / 2, top, top + h, l, b.L);
        if (g.End && Side(1) is { } rt) FbStrokeV(fb, right - b.R / 2, top, top + h, rt, b.R);
    }
}
