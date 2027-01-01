using System.Text;

namespace Aspose.Pdf.Text;

public sealed partial class ParagraphAbsorber
{
// The stages of the horizontal section split: one region's recursive split.
    private void SplitRegion(SectionSplitState sh, List<TextFragment> frags, bool byRows, int depth)
    {
        if (frags.Count == 0) return;
        List<double> cuts = new();
        if (byRows)
        {
            CollectRowCuts(sh, frags, cuts);
        }
        else
        {
            // The column floor rides the PAGE-wide average font size — the
            // reference computes it once per markup, so a band whose own average
            // is dragged down by superscript-citation runs keeps the page floor
            // (the 9.5 pt gap before an author's citation digit must NOT
            // split at the page's 10 pt floor, while the 12.4 pt gap between a
            // heading number and its text still does).
            var hRun = Math.Max((int)Math.Round(sh.pageW * sh.hOv, MidpointRounding.ToEven) + 2,
                                (int)Math.Round(0.8 * (sh.avgFontSize + 2), MidpointRounding.ToEven));
            var cols = new HashSet<int>();
            int colMin = int.MaxValue, colMax = int.MinValue;
            foreach (var rectangle in frags.Select(f => f.Rectangle))
            {
                var r = rectangle;
                if (r is null) continue;
                for (var c = (int)Math.Floor(r.LLX); c < r.URX; c++)
                {
                    if (c + 1 <= r.LLX) continue;
                    cols.Add(c);
                    if (c < colMin) colMin = c;
                    if (c > colMax) colMax = c;
                }
            }
            if (colMin <= colMax)
            {
                var emptyStart = int.MinValue; // rows/columns may be negative in a text frame
                for (var c = colMin; c <= colMax + 1; c++)
                {
                    var empty = c <= colMax && !cols.Contains(c);
                    if (empty && emptyStart == int.MinValue) emptyStart = c;
                    else if (!empty && emptyStart != int.MinValue)
                    {
                        if (c - emptyStart >= hRun)
                            cuts.Add(emptyStart + (c - emptyStart) / 2.0);
                        emptyStart = int.MinValue;
                    }
                }
            }
        }

        if (GridDebug) Console.Error.WriteLine($"[grid] byRows={byRows} depth={depth} cuts={string.Join(",", cuts)}");
        if (cuts.Count == 0)
        {
            // Try the other axis before emitting (rows -> columns -> rows ...); a
            // two-column page with no full-width band splits on its gutter first.
            if (byRows) { SplitRegion(sh, frags, byRows: false, depth); return; }
            var lines = GroupIntoLines(frags);
            lines.Sort(TopToBottomThenLeft);
            if (lines.Count > 0)
                sh.sections.Add(BuildSection(lines, sh.pageBodyRight));
            return;
        }

        var groups = new Dictionary<int, List<TextFragment>>();
        foreach (var f in frags)
        {
            var key = byRows ? (f.PositionOrNull?.YIndent ?? f.Rectangle?.LLY ?? 0)
                             : (f.Rectangle?.LLX ?? 0);
            var g = 0;
            if (byRows) { foreach (var c in cuts.Where(c => key < c)) g++; }
            else { foreach (var c in cuts.Where(c => key >= c)) g++; }
            if (!groups.TryGetValue(g, out var list)) groups[g] = list = [];
            list.Add(f);
        }
        foreach (var kv in groups)
            SplitRegion(sh, kv.Value, byRows: !byRows, depth + 1);
    }

    /// <summary></summary>
    private static void CollectRowCuts(SectionSplitState sh, List<TextFragment> frags, List<double> cuts)
    {
        var rows = new HashSet<int>();
        int rowMin = int.MaxValue, rowMax = int.MinValue;
        foreach (var f in frags)
        {
            var b = f.PositionOrNull?.YIndent ?? f.Rectangle?.LLY ?? 0;
            var fs = f.FontSize > 0 ? f.FontSize : 12;
            var top = b + 1.1 * fs;
            for (var r = (int)Math.Floor(b); r < top; r++)
            {
                if (r + 1 <= b) continue;
                rows.Add(r);
                if (r < rowMin) rowMin = r;
                if (r > rowMax) rowMax = r;
            }
        }
        if (GridDebug) Console.Error.WriteLine($"[grid] rows {rowMin}..{rowMax} n={frags.Count} vRun={sh.vRun} filled={rows.Count}");
        if (rowMin <= rowMax)
        {
            var gaps = new List<int>();
            var emptyStart = int.MinValue; // rows/columns may be negative in a text frame
            for (var r = rowMin; r <= rowMax + 1; r++)
            {
                var empty = r <= rowMax && !rows.Contains(r);
                if (empty && emptyStart == int.MinValue) emptyStart = r;
                else if (!empty && emptyStart != int.MinValue)
                {
                    if (r - emptyStart >= sh.vRun)
                    {
                        cuts.Add(emptyStart + (r - emptyStart) / 2.0);
                        gaps.Add(r - emptyStart);
                    }
                    emptyStart = int.MinValue;
                }
            }
            KeepSpacedLinesTogether(frags, cuts, gaps);
        }
    }

    /// <summary>How many line gaps of one width make a page's line spacing.</summary>
    private const int SpacedLinesMinGaps = 3;

    /// <summary>How far, in points, a gap may stray from the line spacing and still be it.</summary>
    private const double SpacedLineGapTolerance = 1.0;

    /// <summary>Prose set with wide line spacing - double spacing, or the grid of a CJK document - leaves a band of
    /// white under every line wide enough to cut a section at. Such a gap is the spacing of a paragraph's lines,
    /// not a break, when the band above it is one line running to the region's right edge (a line that stops
    /// short ends its paragraph) and the same gap stands under at least two other such lines: no cut there.</summary>
    private static void KeepSpacedLinesTogether(List<TextFragment> frags, List<double> cuts, List<int> gaps)
    {
        if (cuts.Count < SpacedLinesMinGaps) return;
        var right = frags.Max(f => f.Rectangle?.URX ?? 0);
        var full = new bool[cuts.Count];
        for (var i = 0; i < cuts.Count; i++)
        {
            var above = i + 1 < cuts.Count ? cuts[i + 1] : double.MaxValue; // the cuts run up the page
            var cut = cuts[i];
            var band = frags.Where(f => Baseline(f) > cut && Baseline(f) < above).ToList();
            if (band.Count == 0) continue;
            var fs = band.Max(f => f.FontSize > 0 ? f.FontSize : 12);
            var oneLine = band.Max(Baseline) - band.Min(Baseline) < 0.5 * fs;
            full[i] = oneLine && right - band.Max(f => f.Rectangle?.URX ?? 0) <= ShortLineGapEm * fs;
        }
        // The line spacing: the gap under a full line that the most such gaps match within the tolerance (a
        // line's box is its face's, so one spacing leaves gaps a point or two apart).
        var fullGaps = Enumerable.Range(0, cuts.Count).Where(i => full[i]).Select(i => gaps[i]).ToList();
        var spacing = fullGaps.Select(g => (gap: g, count: fullGaps.Count(o => Math.Abs(o - g) <= SpacedLineGapTolerance)))
            .OrderByDescending(g => g.count).FirstOrDefault();
        if (spacing.count < SpacedLinesMinGaps) return;
        for (var i = cuts.Count - 1; i >= 0; i--)
            if (full[i] && Math.Abs(gaps[i] - spacing.gap) <= SpacedLineGapTolerance)
                cuts.RemoveAt(i);
    }

    private static double Baseline(TextFragment f) => f.PositionOrNull?.YIndent ?? f.Rectangle?.LLY ?? 0;
}
