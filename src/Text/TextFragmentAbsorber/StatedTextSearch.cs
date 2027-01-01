using System.Text.RegularExpressions;

namespace Aspose.Pdf.Text;

public sealed partial class TextFragmentAbsorber
{
    /// <summary>A span's stated text (/ActualText), shared by the runs drawn inside it.</summary>
    private sealed class StatedSpan(string text)
    {
        public string Text { get; } = text;
    }

    /// <summary>How far apart, in text space, the baselines of a span's runs may stand and still be one line.</summary>
    private const double StatedLineTolerance = 0.5;

    /// <summary>
    /// The matches the page holds in the texts its spans state: the page is searched once more with those spans read
    /// as stated, and a match is taken where it reads such a span and the search by the glyphs found nothing in it.
    /// What both readings find is reported once, by its glyphs.
    /// </summary>
    private void EmitStatedMatches(SearchFragmentState sf, Func<string, MatchCollection> search, int before)
    {
        if (!sf.rawFragments.Exists(run => run.Span is not null)) return;
        var byGlyphs = _fragments.Count;
        var stated = ReadSpansAsStated(sf);
        EmitMatches(stated, search(stated.concatenated), byGlyphs);
        if (byGlyphs == before || _fragments.Count == byGlyphs) return;
        // (the two searches' results stand in the order of the page's runs, as one search's do)
        var found = _fragments.Inner.GetRange(before, _fragments.Count - before)
            .OrderBy(fragment => stated.matchOrder.TryGetValue(fragment, out var run) ? run : int.MaxValue).ToList();
        for (var i = 0; i < found.Count; i++) _fragments.Inner[before + i] = found[i];
    }

    private SearchFragmentState ReadSpansAsStated(SearchFragmentState sf)
    {
        var runs = new List<RawTextRun>();
        var source = new List<int>();
        for (int i = 0, next; i < sf.rawFragments.Count; i = next)
        {
            next = i + 1;
            var run = sf.rawFragments[i];
            source.Add(i);
            if (run.Span is not { } span)
            {
                runs.Add(run);
                continue;
            }
            for (var k = next; k < sf.rawFragments.Count && (sf.rawFragments[k].Span == span || !Inked(sf.rawFragments[k])); k++)
                if (sf.rawFragments[k].Span == span) next = k + 1;
            var parts = sf.rawFragments.GetRange(i, next - i).FindAll(part => part.Span == span);
            if (JoinStatedRuns(parts, span) is { } joined) runs.Add(joined);
            else
            {
                next = i + 1;
                runs.Add(run with { Span = null });
            }
        }
        var stated = new SearchFragmentState
        {
            rawFragments = runs,
            laterInk = source.Select(i => sf.laterInk[i]).ToArray(),
            clippedAway = source.Select(i => sf.clippedAway[i]).ToArray(),
            runBoxArea = source.Select(i => sf.runBoxArea[i]).ToArray(),
            pageIndex = sf.pageIndex,
            sourcePage = sf.sourcePage,
            sourceForm = sf.sourceForm,
            fillRects = sf.fillRects,
            fillIndex = sf.fillIndex,
            statedReading = true,
            readSpans = sf.readSpans,
            matchOrder = sf.matchOrder,
            sourceRuns = source.ToArray(),
        };
        (stated.concatenated, stated.charToRun, stated.runStartChar, stated.bidiPerm, stated.foldMap) = BuildConcatenatedText(runs);
        return stated;
    }

    /// <summary>One run in the place of a span's runs, reading as the span states; null where the runs stand on several
    /// lines and the text is more than one word, which has no one place.</summary>
    private static RawTextRun? JoinStatedRuns(List<RawTextRun> parts, StatedSpan span)
    {
        var first = parts[0];
        var onLine = parts.FindAll(part => part.Ctm.Equals(first.Ctm) && part.TmA == first.TmA && part.TmB == first.TmB
            && Math.Abs(part.Y - first.Y) <= StatedLineTolerance);
        if (onLine.Count < parts.Count && span.Text.Any(char.IsWhiteSpace)) return null;
        var joined = ReadAsStated(first, span.Text, string.Concat(parts.Select(GlyphsOf)));
        var scale = first.TmA * first.HScaling;
        if (onLine.Count == 1 || first.TmB != 0 || scale <= 0) return joined;
        var start = onLine.Min(part => part.X);
        return joined with { X = start, Width = (onLine.Max(part => part.X + part.Width * part.TmA * part.HScaling) - start) / scale };
    }

    /// <summary>Notes which spans a match of the search by the glyphs reads and where it stands among the runs. Of the
    /// search by the stated texts it keeps the matches that read a span the other search found nothing in.</summary>
    private static bool TakesStatedMatch(SearchFragmentState sf, EmitMatchState em)
    {
        em.matchOrder = sf.sourceRuns is { } source ? source[em.firstRunIdx] : em.firstRunIdx;
        var spans = new HashSet<StatedSpan>();
        for (var c = em.startCharIdx; c <= em.endCharIdx && c < sf.charToRun.Count; c++)
            if (sf.charToRun[c] is >= 0 and var ri && sf.rawFragments[ri].Span is { } span) spans.Add(span);
        if (sf.statedReading) return spans.Count > 0 && !spans.Overlaps(sf.readSpans);
        sf.readSpans.UnionWith(spans);
        return true;
    }

    /// <summary>What a segment of a run read as stated stands for in the content: the run's whole glyph text, and the
    /// stated text before and after the segment, which an edit has to keep.</summary>
    private static void NoteStatedSource(TextSegment segment, RawTextRun run, int start, int end)
    {
        if (run.Glyphs is not { } glyphs) return;
        var length = run.Text.Length;
        // (a right-to-left text is counted in drawing order: its start stands at the segment's end)
        if (run.Drawn is not null) (start, end) = (length - 1 - end, length - 1 - start);
        segment.StatedSource = new StatedSource(glyphs, run.Text[..start], run.Text[(end + 1)..]);
        if (run.Drawn is not null && end - start + 1 < length) segment.SetTextQuiet(run.Text.Substring(start, end - start + 1));
    }
}
