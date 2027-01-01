using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A copy of a text set at most this many of its size off it, either way, is its shadow.
    private const double ShadowEms = 0.15;
    // ... and at least this far (points): a text drawn over itself at its very place is one text drawn twice.
    private const double ShadowLeast = 0.5;

    /// <summary>A drop shadow - a slide's text drawn first in a dark copy set a little off where the text stands, then the
    /// text itself over it - is no text of the page: each copy standing under its text, lower than it, is taken out of
    /// <paramref name="glyphs"/> and returned as a line of its own marked as an artifact (a copy level with its text is
    /// a face made bold by drawing it twice: text, as it was). Read with the text, every line of a slide's table stood twice among its rows, and the rows
    /// were no table. The copy is the same text in the same size and of the same width, off its text by no more than
    /// <see cref="ShadowEms"/> of the size; a copy of a copy (a shadow drawn twice) is a shadow as well. A shadow falls
    /// under a whole line: every text on a shadow's baseline, in its size, is a shadow too, or the text one of them lies
    /// under - letters of two texts drawn over each other, which meet here and there, are no shadows. (The shadows on a
    /// baseline may stand off their texts by different amounts: a text's far shadow level with the near one of a text set a
    /// little lower.)</summary>
    private static List<Line> Shadows(List<Glyph> glyphs)
    {
        // Each copy standing under its text: the text it lies under, and how far off it.
        var under = new Dictionary<int, (int Text, double Dx, double Dy)>();
        foreach (var same in Enumerable.Range(0, glyphs.Count).Where(i => glyphs[i].text.Trim().Length > 0)
                     .GroupBy(i => (glyphs[i].text.Trim(), Math.Round(glyphs[i].size))).Where(g => g.Count() > 1))
        {
            var copies = same.ToList();
            foreach (var i in copies)
            {
                var g = glyphs[i];
                foreach (var k in copies)
                {
                    var t = glyphs[k];
                    var (dx, dy) = (g.x - t.x, g.baseline - t.baseline);
                    var off = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    if (k == i || off < ShadowLeast || off > ShadowEms * g.size || Math.Abs(g.size - t.size) >= 0.5
                        || Math.Abs((g.r - g.x) - (t.r - t.x)) > ShadowLeast) continue;
                    // (the lower of the two: a shadow falls under its text)
                    if (dy > -ShadowLeast) continue;
                    under[i] = (k, dx, dy);
                    break;
                }
            }
        }
        if (under.Count == 0) return [];
        var texts = under.Values.Select(u => u.Text).ToHashSet();
        var onBaseline = Enumerable.Range(0, glyphs.Count).Where(i => glyphs[i].text.Trim().Length > 0).ToLookup(i => Math.Floor(glyphs[i].baseline));
        bool Whole(int i)
        {
            var g = glyphs[i];
            var row = Math.Floor(g.baseline);
            foreach (var j in onBaseline[row - 1].Concat(onBaseline[row]).Concat(onBaseline[row + 1]))
            {
                var o = glyphs[j];
                if (j == i || Math.Abs(o.baseline - g.baseline) >= ShadowLeast || Math.Abs(o.size - g.size) >= 0.5) continue;
                if (!under.ContainsKey(j) && !texts.Contains(j)) return false;
            }
            return true;
        }
        var shadows = new List<Line>();
        var taken = under.Keys.Where(Whole).OrderByDescending(i => i).ToList();
        foreach (var i in taken)
        {
            var (g, (_, dx, dy)) = (glyphs[i], under[i]);
            shadows.Add(new Line
            {
                Y = g.y, Baseline = g.baseline, Size = g.size, MinX = g.x, Running = ContentMarker.Artifact, Shadow = true, Over = (dx, dy),
                Frags = [(g.x, g.r, g.text, g.y, g.baseline, g.size, g.font)],
            });
        }
        foreach (var i in taken) glyphs.RemoveAt(i);
        return shadows;
    }

    /// <summary>The shadow a text show draws (see <see cref="Shadows"/>): the shadow of its size standing where the show
    /// starts, nearer to it than the text the shadow lies under is - the two are shown a point or two apart, each from its
    /// own place. Null for a show that draws no shadow.</summary>
    private static Line? ShadowOf(List<Line> lines, ContentOp op)
    {
        Line? best = null;
        var least = FragmentMatch;
        foreach (var l in lines)
        {
            if (!l.Shadow || Math.Abs(l.Size - op.Size) >= 0.5) continue;
            var off = Math.Max(Math.Abs(op.X0 - l.MinX), Math.Abs(op.Y - l.Baseline));
            var offText = Math.Max(Math.Abs(op.X0 - (l.MinX - l.Over.X)), Math.Abs(op.Y - (l.Baseline - l.Over.Y)));
            if (off > least || off >= offText) continue;
            (best, least) = (l, off);
        }
        return best;
    }
}
