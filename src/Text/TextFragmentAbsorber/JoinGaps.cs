namespace Aspose.Pdf.Text;

public sealed partial class TextFragmentAbsorber
{
    /// <summary>The baselines of two runs of one line differ by less than this, in points.</summary>
    private const double SameBaselinePt = 2.0;

    /// <summary>The runs as the search reads them: a blank run drawn somewhere else on the page between two runs
    /// of one line - a producer's stray space, set at the text origin each time the face changes - is no part of
    /// that line and does not break it, so a phrase is found across the change of style ("as told in the
    /// first", the stray space, "Book of Tides"). Such a run reads as the block boundary it is.</summary>
    private static List<RawTextRun> WithoutStrayBlanks(List<RawTextRun> runs)
    {
        List<RawTextRun>? cleaned = null;
        for (int i = 0; i < runs.Count; i++)
        {
            if (runs[i].Text == LineSentinel || !string.IsNullOrWhiteSpace(runs[i].Text)) continue;
            int before = InkedNeighbour(runs, i, -1), after = InkedNeighbour(runs, i, 1);
            if (before < 0 || after < 0) continue;
            double lineY = PageY(runs[before]);
            if (Math.Abs(PageY(runs[after]) - lineY) >= SameBaselinePt || Math.Abs(PageY(runs[i]) - lineY) < SameBaselinePt) continue;
            cleaned ??= new List<RawTextRun>(runs);
            cleaned[i] = runs[i] with { Text = LineSentinel, Drawn = null };
        }
        return cleaned ?? runs;
    }

    private const string LineSentinel = "\r\n";

    /// <summary>The nearest run before or after that draws ink (no line sentinel, no blank), or -1.</summary>
    private static int InkedNeighbour(List<RawTextRun> runs, int from, int step)
    {
        for (int i = from + step; i >= 0 && i < runs.Count; i += step)
            if (runs[i].Text != LineSentinel && !string.IsNullOrWhiteSpace(runs[i].Text)) return i;
        return -1;
    }

    private static double PageY(RawTextRun run) => ApplyCtm(run.X, run.Y, run.Ctm).y;

    /// <summary>Two glyph origins are one place when they lie within this, in points.</summary>
    private const double SameOriginPt = 0.5;

    /// <summary>The runs in the order a line reads where a page sets its text in clipped pieces - a column at a
    /// time, the glyph that straddles a column's edge drawn once in each piece, each copy clipped to its side.
    /// The copy that closes a piece is that same glyph, not a second letter: it is dropped, and the piece that
    /// opens with it follows the line it continues, so "Societ" + "e" and, a column later, "e" + " Florales" read
    /// "Societe Florales". Only a glyph that closes its piece's part of the line, drawn again where the next piece's
    /// part opens, another line between them, is such a glyph: a page drawn twice over glyph by glyph is a stack of
    /// duplicates, whose copies the occlusion test reads. Returns the runs so
    /// ordered and, for each, its index in the given list; the list itself and no map when the page has no such piece.</summary>
    private static (List<RawTextRun> runs, int[]? source) InPieceOrder(List<RawTextRun> runs)
    {
        Dictionary<(char, long, long), List<int>>? openers = null;
        Dictionary<int, int>? continuation = null;
        for (int d = 0; d < runs.Count; d++)
        {
            if (runs[d].Text.Length != 1 || char.IsWhiteSpace(runs[d].Text[0])) continue;
            int before = InkedNeighbour(runs, d, -1);
            if (before < 0 || Math.Abs(PageY(runs[before]) - PageY(runs[d])) >= SameBaselinePt) continue;
            openers ??= OpenersByOrigin(runs);
            if (!openers.TryGetValue(OriginKey(runs[d]), out var candidates)) continue;
            foreach (int opener in candidates)
                if (opener > d && SameOrigin(runs[opener], runs[d]) && EndsItsLine(runs, d) && StartsItsLine(runs, opener) && AnotherLineBetween(runs, d, opener)) { (continuation ??= new())[d] = opener; break; }
        }
        if (continuation is null) return (runs, null);

        var ordered = new List<RawTextRun>(runs.Count);
        var source = new List<int>(runs.Count);
        var moved = new bool[runs.Count];
        void Emit(int i)
        {
            source.Add(i);
            if (!continuation.TryGetValue(i, out int opener) || moved[opener])
            {
                ordered.Add(runs[i]);
                return;
            }
            // (the closing copy reads as the block boundary it stands at; the piece that opens with the glyph follows)
            ordered.Add(runs[i] with { Text = LineSentinel, Drawn = null });
            for (int k = opener; k < runs.Count && runs[k].Text != LineSentinel; k++)
            {
                if (moved[k]) break;
                moved[k] = true;
                Emit(k);
            }
        }
        for (int i = 0; i < runs.Count; i++)
            if (!moved[i]) Emit(i);
        return (ordered, source.ToArray());
    }

    /// <summary>Whether the next inked run after this one is on another baseline, or there is none.</summary>
    private static bool EndsItsLine(List<RawTextRun> runs, int i)
    {
        int next = InkedNeighbour(runs, i, 1);
        return next < 0 || Math.Abs(PageY(runs[next]) - PageY(runs[i])) >= SameBaselinePt;
    }

    /// <summary>Whether the inked run before this one is on another baseline, or there is none.</summary>
    private static bool StartsItsLine(List<RawTextRun> runs, int i)
    {
        int before = InkedNeighbour(runs, i, -1);
        return before < 0 || Math.Abs(PageY(runs[before]) - PageY(runs[i])) >= SameBaselinePt;
    }

    /// <summary>Whether text of another baseline is drawn between two runs: the two lie in different pieces.</summary>
    private static bool AnotherLineBetween(List<RawTextRun> runs, int from, int to)
    {
        double y = PageY(runs[from]);
        for (int i = from + 1; i < to; i++)
            if (runs[i].Text != LineSentinel && !string.IsNullOrWhiteSpace(runs[i].Text) && Math.Abs(PageY(runs[i]) - y) >= SameBaselinePt)
                return true;
        return false;
    }

    /// <summary>The inked runs, by their first glyph and the half-point cell its origin lies in.</summary>
    private static Dictionary<(char, long, long), List<int>> OpenersByOrigin(List<RawTextRun> runs)
    {
        var openers = new Dictionary<(char, long, long), List<int>>();
        for (int i = 0; i < runs.Count; i++)
        {
            if (runs[i].Text == LineSentinel || string.IsNullOrWhiteSpace(runs[i].Text)) continue;
            var key = OriginKey(runs[i]);
            if (!openers.TryGetValue(key, out var list)) openers[key] = list = new List<int>();
            list.Add(i);
        }
        return openers;
    }

    private static (char, long, long) OriginKey(RawTextRun run)
    {
        var (x, y) = ApplyCtm(run.X, run.Y, run.Ctm);
        return (run.Text[0], (long)Math.Round(x / SameOriginPt), (long)Math.Round(y / SameOriginPt));
    }

    private static bool SameOrigin(RawTextRun a, RawTextRun b)
    {
        var (ax, ay) = ApplyCtm(a.X, a.Y, a.Ctm);
        var (bx, by) = ApplyCtm(b.X, b.Y, b.Ctm);
        return Math.Abs(ax - bx) < SameOriginPt && Math.Abs(ay - by) < SameOriginPt
            && Math.Abs(a.FontSize * a.TmA - b.FontSize * b.TmA) < SameOriginPt;
    }

    /// <summary>How many of its own ems a line drawn first must stand below everything drawn after it to be the
    /// page's foot - a page number or a running foot set apart from the text.</summary>
    private const double FootDrawnFirstGapEm = 3.0;

    /// <summary>A page that draws its foot first - the page number at the bottom, then the text from the top -
    /// reads it last: the leading runs of one line standing at least <see cref="FootDrawnFirstGapEm"/> of their
    /// ems below every run drawn after them move behind those runs, so a phrase looked for from the text's first
    /// line does not open on the page number. Returns null when the page draws no such foot first.</summary>
    private static (List<RawTextRun> runs, int[]? source) FootReadLast(List<RawTextRun> runs)
    {
        var first = InkedNeighbour(runs, -1, 1);
        if (first < 0) return (runs, null);
        var footY = PageY(runs[first]);
        var lead = first + 1;
        while (lead < runs.Count && (!Inked(runs[lead]) || Math.Abs(PageY(runs[lead]) - footY) < SameBaselinePt))
            lead++;
        if (lead >= runs.Count) return (runs, null);
        var em = Enumerable.Range(first, lead - first).Where(i => Inked(runs[i])).Max(i => EmOnPage(runs[i]));
        for (var i = lead; i < runs.Count; i++)
            if (Inked(runs[i]) && PageY(runs[i]) - footY < FootDrawnFirstGapEm * em)
                return (runs, null);
        var source = Enumerable.Range(lead, runs.Count - lead).Concat(Enumerable.Range(0, lead)).ToArray();
        return (source.Select(i => runs[i]).ToList(), source);
    }

    private static bool Inked(RawTextRun run) => run.Text != LineSentinel && !string.IsNullOrWhiteSpace(run.Text);

    /// <summary>A run's em on the page: its font size through its text matrix and the page's.</summary>
    private static double EmOnPage(RawTextRun run)
    {
        var tm = Math.Sqrt(run.TmA * run.TmA + run.TmB * run.TmB);
        var det = Math.Abs(run.Ctm.A * run.Ctm.D - run.Ctm.B * run.Ctm.C);
        return run.FontSize * (tm > 1e-9 ? tm : 1.0) * (det > 1e-12 ? Math.Sqrt(det) : 1.0);
    }
}
