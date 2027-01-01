using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // Bars at one place across are revision marks from this many on.
    private const int MinChangeBars = 3;
    // The bars of one margin stand at the same place across within this (points).
    private const double ChangeBarDrift = 0.5;

    /// <summary>Marks a page's revision bars as layout artifacts: upright strokes set as text - a "|" alone, or a few on end -
    /// down a margin or a gutter beside the lines changed since the last edition, three or more at one place across,
    /// in a strip of the page no other text enters (left of a column's text: the page's margin, or the gutter before
    /// its second column). They are no part of the lines they stand beside: read with them, a bar opened each line, a
    /// table's head started a column early, and the bars made a column of a table with the text beside them.</summary>
    private static void MarkChangeBars(List<Line> lines)
    {
        static bool Bar(string text) => text.Trim() is { Length: > 0 } t && t.All(c => c == '|');
        var texted = lines.Where(l => l.Running == 0).SelectMany(l => l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text))).ToList();
        var bars = texted.Where(f => Bar(f.Text)).ToList();
        if (bars.Count < MinChangeBars) return;
        // (the places across where bars stand, each with the strip its bars start in, as tall as they stand: text may start right after
        // a bar, and a footer may run under them)
        var strips = ClusterValues(bars.Select(f => f.X), ChangeBarDrift)
            .Select(at => bars.Where(f => Math.Abs(f.X - at) <= ChangeBarDrift).ToList())
            .Where(at => at.Count >= MinChangeBars)
            .Select(at => (L: at.Min(f => f.X) - ChangeBarDrift, R: at.Max(f => f.X) + ChangeBarDrift, Low: at.Min(f => f.Y), High: at.Max(f => f.Y)))
            .Where(strip => !texted.Any(f => !Bar(f.Text) && f.X < strip.R && f.R > strip.L && f.Y >= strip.Low && f.Y <= strip.High)).ToList();
        if (strips.Count == 0) return;
        bool Marks((double X, double R, string Text, double Y, double Base, double Size, string? Font) f)
            => Bar(f.Text) && strips.Any(strip => f.X >= strip.L && f.X <= strip.R);
        foreach (var line in lines.Where(l => l.Running == 0 && l.Frags.Any(Marks)).ToList())
        {
            var own = line.Frags.Where(Marks).ToList();
            if (own.Count == line.Frags.Count(f => !string.IsNullOrWhiteSpace(f.Text)))
            {
                line.Running = ContentMarker.LayoutArtifact;
                continue;
            }
            line.Frags = line.Frags.Where(f => !Marks(f)).ToList();
            line.MinX = line.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).Min(f => f.X);
            // (a line of their own for the bars of each margin: one line of the bars of two margins would span the text
            // between them, and take that text's shows for its own)
            foreach (var margin in own.GroupBy(f => strips.FindIndex(strip => f.X >= strip.L && f.X <= strip.R)).Select(g => g.ToList()))
                lines.Add(new Line
                {
                    Y = margin.Min(f => f.Y), Baseline = margin[0].Base, Size = margin[0].Size, MinX = margin[0].X, Running = ContentMarker.LayoutArtifact, Frags = margin,
                });
        }
    }
}
