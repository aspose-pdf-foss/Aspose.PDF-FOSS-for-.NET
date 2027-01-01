using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // Rules this near (points) stand at one place: an edge drawn in pieces, a rule meeting another's end.
    private const double FrameRuleTolerance = 3.0;

    // Running text stands over a frame, or under it, in this many lines or more, each as wide as most of the frame.
    private const int RunningLines = 2;

    /// <summary>The rules of two frames set side by side over running text, when a page's rules are those: a rule down the
    /// right side of one and a rule down the left side of the other with a gap between them, the two standing level over
    /// some height where no rule across the page runs over the gap, each closed on its own (see <see cref="FarSide"/>),
    /// the one both starting and ending at another height than the other, and the shorter with lines of running text over
    /// or under it beside the taller - a box of contents under an article's opening lines, beside the fact sheet set at
    /// their right. Each is ruled for itself: read as one grid, the box's edges and the sheet's rows cut the text beside
    /// the sheet into rows of a table it is no part of. (The cells of a table drawn apart, each with its own edges, start
    /// and end level; the bars of a chart stand on one foot; charts set side by side have their labels round them, no
    /// lines of text as wide as they are.) Null for any other page; a rule running over both - a title's rule above
    /// them - is left to each.</summary>
    private static (List<PageContentScan.Rule> Left, List<PageContentScan.Rule> Right)? SideBySideFrames(List<PageContentScan.Rule> rules, List<Line> lines)
    {
        var across = rules.Where(r => r.Horizontal && r.To - r.From >= MinRuleLength).ToList();
        var down = rules.Where(r => !r.Horizontal && r.To - r.From >= MinRuleLength).ToList();
        var sides = ClusterValues(down.Select(r => r.At), FrameRuleTolerance);
        if (sides.Count < 2) return null;
        // How far down the page the rules at each side reach, read once.
        var reach = sides.Select(at => (Low: double.MaxValue, High: double.MinValue)).ToArray();
        foreach (var r in down)
        {
            for (var k = 0; k < sides.Count; k++)
            {
                if (Math.Abs(r.At - sides[k]) > FrameRuleTolerance) continue;
                reach[k] = (Math.Min(reach[k].Low, r.From), Math.Max(reach[k].High, r.To));
            }
        }
        for (var i = 0; i + 1 < sides.Count; i++)
        {
            var (left, right) = (sides[i] + FrameRuleTolerance, sides[i + 1] - FrameRuleTolerance);
            if (right <= left) continue;
            var (one, other) = (reach[i], reach[i + 1]);
            var (low, high) = (Math.Max(one.Low, other.Low), Math.Min(one.High, other.High));
            if (high <= low || Math.Abs(one.Low - other.Low) <= FrameRuleTolerance || Math.Abs(one.High - other.High) <= FrameRuleTolerance) continue;
            // (two boxes within a frame round both - a slide's chart and its photograph inside the slide's border - are that
            // frame's)
            var (foot, head) = (Math.Min(one.Low, other.Low), Math.Max(one.High, other.High));
            bool Encloses((double Low, double High) side) => side.Low <= foot + FrameRuleTolerance && side.High >= head - FrameRuleTolerance;
            if (reach.Take(i).Any(Encloses) && reach.Skip(i + 2).Any(Encloses)) continue;
            if (across.Any(r => r.From < right && r.To > left && r.At >= low - FrameRuleTolerance && r.At <= high + FrameRuleTolerance)) continue;
            if (FarSide(across, down, sides[i], one.Low, one.High, leftward: true) is not { } start
                || FarSide(across, down, sides[i + 1], other.Low, other.High, leftward: false) is not { } end) continue;
            // Lines of running text over or under a frame, level with the other one.
            bool Running(double from, double to, (double Low, double High) frame)
                => lines.Count(l => l.Frags.Count > 0 && (l.Y > frame.High && l.Y < head || l.Y < frame.Low && l.Y > foot)
                                    && l.MinX >= from - FrameRuleTolerance && l.Frags[^1].R <= to + FrameRuleTolerance
                                    && l.Frags[^1].R - l.MinX >= GridRuleShare * (to - from)) >= RunningLines;
            if (!Running(start, sides[i], one) && !Running(sides[i + 1], end, other)) continue;
            var before = rules.Where(r => (r.Horizontal ? r.To : r.At) <= left).ToList();
            var after = rules.Where(r => (r.Horizontal ? r.From : r.At) >= right).ToList();
            var over = rules.Where(r => r.Horizontal && r.From < right && r.To > left).ToList();
            return (before.Concat(over).ToList(), after.Concat(over).ToList());
        }
        return null;
    }

    /// <summary>Where the far side of a closed frame stands whose near side is the rule down the page at
    /// <paramref name="side"/>, reaching from <paramref name="low"/> to <paramref name="high"/>, the frame on its
    /// <paramref name="leftward"/> (or other) hand: the side ruled end to end, a rule across at each of its ends running
    /// from it to one place, and a rule down there as long as it - a table's outline, a box round a list. Null for a
    /// side closing none: the parts of a diagram, its boxes joined by strokes that end at one another.</summary>
    private static double? FarSide(List<PageContentScan.Rule> across, List<PageContentScan.Rule> down, double side, double low, double high, bool leftward)
    {
        bool Ruled(double at) => Union(down.Where(r => Math.Abs(r.At - at) <= FrameRuleTolerance).Select(r => (L: Math.Max(r.From, low), R: Math.Min(r.To, high))).Where(iv => iv.R > iv.L))
            .Sum(iv => iv.R - iv.L) >= high - low - 2 * FrameRuleTolerance;
        // (a rule across drawn in pieces, one a cell, runs on as far as its pieces meet)
        double? Far(double at)
        {
            var run = Union(across.Where(r => Math.Abs(r.At - at) <= FrameRuleTolerance).Select(r => (L: r.From - FrameRuleTolerance, R: r.To + FrameRuleTolerance)))
                .Where(iv => iv.L <= side && iv.R >= side && (leftward ? iv.L < side - MinRuleLength : iv.R > side + MinRuleLength)).ToList();
            return run.Count == 0 ? null : leftward ? run[0].L + FrameRuleTolerance : run[0].R - FrameRuleTolerance;
        }
        return Ruled(side) && Far(low) is { } foot && Far(high) is { } head && Math.Abs(foot - head) <= FrameRuleTolerance && Ruled(foot) ? foot : null;
    }
}
