using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Text;

public sealed partial class TextFragmentAbsorber
{
    /// <summary>Two neighbours of a printed line further apart than this many ems belong to different columns.</summary>
    private const double RowJoinGapEm = 2.0;

    /// <summary>A run that starts further than this many ems inside its left neighbour is drawn over it, not after it.</summary>
    private const double RowOverlapEm = 0.3;

    /// <summary>Searches the page and, where the text in the order it is drawn holds no match, the printed lines whose
    /// parts are drawn apart: a form's label is drawn with the form and the value beside it with the data, so "NUMBER:
    /// 1234" is one line on the page and two places in its content.</summary>
    private void EmitMatchesOrRowMatches(SearchFragmentState sf, Func<string, MatchCollection> search)
    {
        var before = _fragments.Count;
        EmitMatches(sf, search(sf.concatenated), before);
        EmitStatedMatches(sf, search, before);
        if (_fragments.Count > before) return;
        foreach (var row in RowsDrawnApart(sf.rawFragments))
        {
            var part = new SearchFragmentState
            {
                rawFragments = row.Select(i => sf.rawFragments[i]).ToList(),
                laterInk = row.Select(i => sf.laterInk[i]).ToArray(),
                clippedAway = row.Select(i => sf.clippedAway[i]).ToArray(),
                runBoxArea = row.Select(i => sf.runBoxArea[i]).ToArray(),
                pageIndex = sf.pageIndex,
                sourcePage = sf.sourcePage,
                sourceForm = sf.sourceForm,
                fillRects = sf.fillRects,
                fillIndex = sf.fillIndex,
            };
            (part.concatenated, part.charToRun, part.runStartChar, part.bidiPerm, part.foldMap) = BuildConcatenatedText(part.rawFragments);
            EmitMatches(part, search(part.concatenated), _fragments.Count);
        }
        if (_fragments.Count == before && sf.rawFragments.Exists(run => run.Drawn is not null))
            EmitMatchesOrRowMatches(ReadAsMapped(sf), search);
    }

    /// <summary>The same runs without their drawing order: a glyph of several right-to-left characters then reads back to
    /// front in its line, as such text was long extracted, so a phrase copied from there is still found where the right
    /// spelling is not.</summary>
    private SearchFragmentState ReadAsMapped(SearchFragmentState sf)
    {
        var mapped = new SearchFragmentState
        {
            rawFragments = sf.rawFragments.ConvertAll(run => run with { Drawn = null }),
            laterInk = sf.laterInk,
            clippedAway = sf.clippedAway,
            runBoxArea = sf.runBoxArea,
            pageIndex = sf.pageIndex,
            sourcePage = sf.sourcePage,
            sourceForm = sf.sourceForm,
            fillRects = sf.fillRects,
            fillIndex = sf.fillIndex,
        };
        (mapped.concatenated, mapped.charToRun, mapped.runStartChar, mapped.bidiPerm, mapped.foldMap) = BuildConcatenatedText(mapped.rawFragments);
        return mapped;
    }

    /// <summary>The printed lines, top to bottom, whose neighbouring runs do not follow one another in the content:
    /// each as the indexes of its runs from left to right, cut where a column's gap or an overprint parts them.</summary>
    private static List<int[]> RowsDrawnApart(List<RawTextRun> runs)
    {
        var level = new List<(int index, int order, double x, double end, double y, double em)>();
        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            if (!Inked(run) || run.TmA <= 0 || run.Ctm.A <= 0 || !IsUprightCtm(run)
                || Math.Abs(run.TmB) > UprightSlope * run.TmA) continue;
            var (x, y) = ApplyCtm(run.X, run.Y, run.Ctm);
            level.Add((i, level.Count, x, x + run.Width * run.HScaling * run.TmA * run.Ctm.A, y, EmOnPage(run)));
        }
        var rows = new List<int[]>();
        var byLine = level.OrderByDescending(r => r.y).ToList();
        for (int start = 0, end; start < byLine.Count; start = end)
        {
            end = start + 1;
            while (end < byLine.Count && byLine[start].y - byLine[end].y < SameBaselinePt) end++;
            var line = byLine.GetRange(start, end - start).OrderBy(r => r.x).ToList();
            var from = 0;
            for (var k = 1; k <= line.Count; k++)
            {
                if (k < line.Count)
                {
                    var gap = line[k].x - line[k - 1].end;
                    var em = Math.Max(line[k].em, line[k - 1].em);
                    if (gap <= RowJoinGapEm * em && gap >= -RowOverlapEm * em) continue;
                }
                var part = line.GetRange(from, k - from);
                if (Enumerable.Range(1, part.Count - 1).Any(n => part[n].order != part[n - 1].order + 1))
                    rows.Add(part.Select(r => r.index).ToArray());
                from = k;
            }
        }
        return rows;
    }

    /// <summary>The slope up to which a baseline counts as level.</summary>
    private const double UprightSlope = 1e-4;

    /// <summary>The first character of the last private plane: a viewer copies a glyph the file gives no character for
    /// as this plus the glyph's code.</summary>
    private const int UnknownGlyphPlane = 0x100000;

    /// <summary>A phrase copied out of a viewer, its characters that stand for unknown glyphs read as the page's text
    /// reads such a glyph.</summary>
    private static string WithUnknownGlyphsAsRead(string phrase)
    {
        StringBuilder? read = null;
        for (var i = 0; i < phrase.Length; i++)
        {
            if (i + 1 < phrase.Length && char.IsSurrogatePair(phrase[i], phrase[i + 1])
                && char.ConvertToUtf32(phrase[i], phrase[i + 1]) >= UnknownGlyphPlane)
            {
                read ??= new StringBuilder(phrase, 0, i, phrase.Length);
                read.Append(TextAbsorber.UnknownCharacter);
                i++;
            }
            else read?.Append(phrase[i]);
        }
        return read?.ToString() ?? phrase;
    }
}
