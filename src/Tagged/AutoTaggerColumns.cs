using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A gutter between text columns is at least this many body sizes wide (and at least
    // MinGutter points): word gaps and table-cell gaps are narrower (two-column pages set in
    // 10 pt text run gutters of 10 to 15 pt; a cover's display title reaches to 8 pt of the
    // column beside it). A gutter is a channel every row of the band keeps clear, which a word
    // gap in running text does not.
    private const double MinGutterEms = 0.8;
    private const double MinGutter = 8.0;
    // A column band needs at least this many rows keeping the gutter clear.
    private const int MinColumnRows = 3;
    // Each column of a band holds text on at least this many rows.
    private const int MinColumnLines = 2;
    // A band may open with up to this many rows of one column only (a column going on above
    // the heading that opens the other), each at most this share of the page's text width.
    private const int MaxLeadRows = 6;
    private const double NarrowRowShare = 0.6;

    /// <summary>Split rows that belong to a multi-column band into one line per column and
    /// put the page in reading order: rows outside any band as they come, then each band's
    /// columns left to right, each column top to bottom. A band is a run of rows (no running
    /// line, no table row) whose combined text leaves an empty vertical channel at least a
    /// gutter wide; a row that crosses the channel (a title across the columns) ends it.</summary>
    // A glossary's terms fill less than this share of their side, as a rule.
    private const double TermFillShare = 0.6;
    // A sheet of labels and values holds at least this many labels with a value beside them, none of more lines than this,
    // the labels starting at no more edges than this; a heading between its entries is set this many times their size.
    private const int MinSheetEntries = 2;
    private const int MaxSheetLabelLines = 3;
    private const int MaxLabelEdges = 3;
    private const double HeadingSizeFactor = 1.1;
    // Lines of a text stand at least this many of their size apart, and at most this many where nothing sets them
    // apart; a block set apart stands this many of the sheet's line pitches under the text over it, or more.
    private const double MinLinePitchEms = 0.8;
    private const double LinePitchEms = 1.35;
    private const double SetApartFactor = 1.15;
    // A term within this share of the size of the text beside it is set in that size.
    private const double SameSizeEms = 0.05;

    /// <summary>Whether rows parted at one channel are a glossary's: every row holding text on the left holds text on the
    /// right too (a term and its definition's first line), some rows hold text on the right only (the definitions going
    /// on), and most terms fill less than <see cref="TermFillShare"/> of their side - or, however wide the terms, no term
    /// stands on the row under another (each opens an entry its text goes on under: a list of references' labels; a column
    /// of running text has text on row after row). Rows that are a sheet of labels and values (<see cref="LabelSheet"/>),
    /// parted at one channel or more, are read as a glossary's too.</summary>
    private static bool Glossary(List<List<(int Col, Line Piece)>> rows, int channels)
    {
        static bool Texted(Line l) => l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text));
        List<Line?> Side(bool first) => rows.Select(r => r.Where(x => x.Col == 0 == first && Texted(x.Piece)).Select(x => x.Piece).FirstOrDefault()).ToList();
        if (LabelSheet(Side(true), Side(false))) return true;
        if (channels > 1) return false;
        var left = rows.Where(r => r.Any(x => x.Col == 0 && Texted(x.Piece))).ToList();
        if (left.Count < 2 || left.Any(r => !r.Any(x => x.Col == 1 && Texted(x.Piece)))) return false;
        if (!rows.Any(r => !r.Any(x => x.Col == 0 && Texted(x.Piece)) && r.Any(x => x.Col == 1 && Texted(x.Piece)))) return false;
        // (each term set in the size of the text beside it: a display title beside a smaller line is two columns)
        var termRows = rows.Select((r, k) => r.Any(x => x.Col == 0 && Texted(x.Piece)) ? k : -1).Where(k => k >= 0).ToList();
        if (termRows.Zip(termRows.Skip(1), (a, b) => b - a).All(step => step > 1)
            && left.All(r => Math.Abs(r.First(x => x.Col == 0).Piece.Size - r.First(x => x.Col == 1).Piece.Size) < SameSizeEms * r.First(x => x.Col == 1).Piece.Size))
            return true;
        var terms = left.Select(r => r.First(x => x.Col == 0).Piece).ToList();
        var side = rows.SelectMany(r => r.Where(x => x.Col == 1 && Texted(x.Piece))).Min(x => x.Piece.MinX) - terms.Min(t => t.MinX);
        if (side <= 0) return false;
        var fills = terms.Select(t => (t.Frags[^1].R - t.MinX) / side).OrderBy(f => f).ToList();
        return fills[fills.Count / 2] < TermFillShare;
    }

    /// <summary>Whether rows parted at one channel are a list's entries set after their codes: every row holds a line at
    /// the left and a line at the right, in one size, and no line at the left is as long as a line of prose - codes of
    /// one length, the titles after them starting under one another. A column of running text holds lines of prose,
    /// and its paragraphs end where the column beside it goes on.</summary>
    private static bool CodedEntries(List<List<(int Col, Line Piece)>> rows, int channels)
    {
        static bool Texted(Line l) => l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text));
        if (channels > 1 || rows.Count < MinColumnRows) return false;
        return rows.All(r => r.Where(x => Texted(x.Piece)).ToList() is [{ Col: 0, Piece: var code }, { Col: 1, Piece: var title }]
                             && code.Frags[^1].R - code.MinX < ProseRunEms * code.Size && Math.Abs(code.Size - title.Size) < SameSizeEms * title.Size);
    }

    // A sheet of entries and what is set beside them holds at least this many stretches of rows with text at the right.
    private const int MinSheetStretches = 3;
    // The parts of its entries start at no more edges than this, past the entries' own.
    private const int MaxEntryPartEdges = 3;

    /// <summary>Whether rows parted at one channel are a sheet of entries with a value set beside some of them - a notice's
    /// actions, what they are taken on and the positions they are taken at: the values start at one edge, in stretches of
    /// rows each opening level with an entry's line, rows of entries alone between them, at least
    /// <see cref="MinSheetStretches"/> of them; as many entries open with an action set apart from its text (a label
    /// and its value alone are a form's); and
    /// most entries fill less than <see cref="TermFillShare"/> of their side (a column of running text fills its side, and
    /// the column beside it runs on down the page).</summary>
    private static bool PositionSheet(List<List<(int Col, Line Piece)>> rows, int channels, bool reaching = true)
    {
        if (channels != 1) return false;
        static bool Texted(Line l) => l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text));
        List<Line?> Side(bool first) => rows.Select(r => r.Where(x => x.Col == 0 == first && Texted(x.Piece)).Select(x => x.Piece).FirstOrDefault()).ToList();
        var (left, right) = (Side(true), Side(false));
        var values = right.Where(l => l != null).Select(l => l!).ToList();
        var entries = left.Where(l => l != null).Select(l => l!).ToList();
        if (values.Count == 0 || entries.Count == 0 || values.Max(l => l.MinX) - values.Min(l => l.MinX) > AlignTolerance) return false;
        var opening = Enumerable.Range(0, right.Count).Where(k => right[k] != null && (k == 0 || right[k - 1] == null)).ToList();
        if (opening.Count < MinSheetStretches || opening.Any(k => left[k] == null)) return false;
        // (an entry opens with its action, set apart from its text at a tab stop)
        static bool Parted(Line l) => l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList() is var texts
                                      && texts.Zip(texts.Skip(1), (a, b) => b.X - a.R).Any(gap => gap >= MinGutter);
        if (entries.Count(Parted) < MinSheetStretches) return false;
        // (a table's cells stand at an edge each, row after row: an entry's parts start at its text, at what is set in under
        // it and at a label before its value, at most)
        var starts = entries.SelectMany(l => l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList() is var texts
            ? texts.Skip(1).Where((f, k) => f.X - texts[k].R >= MinGutter).Select(f => f.X) : []).OrderBy(x => x).ToList();
        var edges = new List<(double At, int Count)>();
        foreach (var x in starts)
            if (edges.Count > 0 && x - edges[^1].At <= AlignTolerance) edges[^1] = (edges[^1].At, edges[^1].Count + 1);
            else edges.Add((x, 1));
        if (edges.Count(e => e.Count > 1) > MaxEntryPartEdges) return false;
        var side = values.Min(l => l.MinX) - entries.Min(l => l.MinX);
        if (side <= 0) return false;
        var fills = entries.Select(t => (t.Frags[^1].R - t.MinX) / side).OrderBy(f => f).ToList();
        // (or the sheet is a long one - a few lines beside a few lines are two blocks - every value stands beside an entry
        // and few entries reach the values, the label an entry ends with before its value aside: running text fills its
        // side line after line, and a column beside it has lines of its own)
        return fills[fills.Count / 2] < TermFillShare
               || (reaching && values.Count >= MinReachingSheetValues && Enumerable.Range(0, right.Count).All(k => right[k] == null || left[k] != null)
                   && entries.Count(t => (TextReach(t) - t.MinX) / side >= FilledEntryShare) <= FilledEntriesShare * entries.Count);
    }

    /// <summary>The edges of rows parted at one channel, were they a sheet: where the entries at its left start and the
    /// one edge the values at its right start at; none where a side holds no text or the values start at more than one
    /// edge.</summary>
    private static (double Entries, double Values)? SheetEdges(List<List<(int Col, Line Piece)>> rows)
    {
        static bool Texted(Line l) => l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text));
        var entries = rows.SelectMany(r => r.Where(x => x.Col == 0 && Texted(x.Piece)).Select(x => x.Piece.MinX)).ToList();
        var values = rows.SelectMany(r => r.Where(x => x.Col == 1 && Texted(x.Piece)).Select(x => x.Piece.MinX)).ToList();
        return entries.Count == 0 || values.Count == 0 || values.Max() - values.Min() > AlignTolerance ? null : (entries.Min(), values.Min());
    }

    // An entry fills its side when its text reaches this share of it; a sheet's entries are ragged when at most this share
    // of them do.
    private const double FilledEntryShare = 0.9;
    // The letters before a sheet's positions stand on at most this share of its rows.
    private const double SheetLetterRowsShare = 0.5;
    // A sheet whose entries reach far across it holds at least this many values.
    private const int MinReachingSheetValues = 6;
    private const double FilledEntriesShare = 0.25;

    /// <summary>Where a sheet of entries and their positions, read in rows <paramref name="start"/> to
    /// <paramref name="end"/>, ends: it goes on through the rows under it whose parts start at its own edges - a title
    /// across the positions' edge, which ended the band, and the entries under that title, standing where the entries
    /// over it stand - and they are read row by row with it.</summary>
    private static int SheetEnd(List<Line> rows, int start, int end, Func<Line, bool> plain)
    {
        static IEnumerable<double> PartStarts(Line l) => l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList() is var texts
            ? texts.Where((f, k) => k == 0 || f.X - texts[k - 1].R >= MinGutter).Select(f => f.X) : [];
        var edges = rows.Skip(start).Take(end - start).SelectMany(PartStarts).Distinct().ToList();
        while (end < rows.Count && plain(rows[end]) && PartStarts(rows[end]).All(x => edges.Any(e => Math.Abs(e - x) <= AlignTolerance))) end++;
        return end;
    }

    /// <summary>How far right a line's text reaches, a label set apart at its end aside: a last part narrower than the gap
    /// that sets it apart - the letter of a position, before the position - is no text of the entry.</summary>
    private static double TextReach(Line line)
    {
        var texts = line.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList();
        var last = Enumerable.Range(1, Math.Max(texts.Count - 1, 0)).LastOrDefault(k => texts[k].X - texts[k - 1].R >= MinGutter);
        return last > 0 && texts[^1].R - texts[last].X < texts[last].X - texts[last - 1].R ? texts[last - 1].R : line.Frags[^1].R;
    }

    /// <summary>How far the line a side holds on row <paramref name="k"/> stands under the line over it on that side,
    /// where it starts where that line starts - a line going on from it, or a block of its own set apart from it; none
    /// where the side holds no line over it, or the line starts elsewhere.</summary>
    private static double? Under(List<Line?> side, int k)
        => side[k] is { } line && side.Take(k).LastOrDefault(l => l != null) is { } above && Math.Abs(line.MinX - above.MinX) <= AlignTolerance
            ? above.Y - line.Y : null;

    /// <summary>Whether the two sides of a channel are a sheet of labels and values. The values start at one edge and the
    /// labels at a few (the margin, and set in under a label); at least <see cref="MinSheetEntries"/> labels open level
    /// with a value's first line, in its size, each such value set apart from the text over it - further under it than
    /// the sheet's lines stand under each other (a column of running text opens its paragraphs where its own text brings
    /// them, not level with the column beside it); no label runs to more than <see cref="MaxSheetLabelLines"/> lines, and
    /// some value goes on under itself. A label may stand with no value beside it; a line set larger than the values,
    /// nothing beside it, is a heading between the entries and no label.</summary>
    private static bool LabelSheet(List<Line?> left, List<Line?> right)
    {
        var values = right.Where(l => l != null).Select(l => l!).ToList();
        if (values.Count == 0 || values.Max(l => l.MinX) - values.Min(l => l.MinX) > AlignTolerance) return false;
        var body = values.Select(l => l.Size).OrderBy(v => v).ElementAt(values.Count / 2);
        bool Label(int k) => left[k] != null && (right[k] != null || left[k]!.Size <= HeadingSizeFactor * body);
        var edges = new List<double>();
        foreach (var x in Enumerable.Range(0, left.Count).Where(Label).Select(k => left[k]!.MinX))
            if (!edges.Any(e => Math.Abs(e - x) <= AlignTolerance)) edges.Add(x);
        if (edges.Count > MaxLabelEdges) return false;
        // The sheet's lines stand a pitch apart: the least any line of a side stands under the one over it, and no less
        // than lines of their size do.
        var gaps = new[] { left, right }.SelectMany(side => Enumerable.Range(0, side.Count).Select(k => (Gap: Under(side, k), side[k]?.Size))
            .Where(g => g.Gap >= MinLinePitchEms * g.Size).Select(g => g.Gap!.Value)).ToList();
        if (gaps.Count == 0) return false;
        bool GoesOn(List<Line?> side, int k) => Under(side, k) <= Math.Max(SetApartFactor * gaps.Min(), LinePitchEms * side[k]!.Size);
        var (entries, run) = (0, 0);
        for (var k = 0; k < left.Count; k++)
        {
            if (!Label(k)) continue;
            run = GoesOn(left, k) ? run + 1 : 1;
            if (run > MaxSheetLabelLines) return false;
            if (run > 1 || right[k] == null) continue;
            if (GoesOn(right, k) || Math.Abs(left[k]!.Size - right[k]!.Size) >= SameSizeEms * right[k]!.Size) return false;
            entries++;
        }
        return entries >= MinSheetEntries && Enumerable.Range(0, left.Count).Any(k => left[k] == null && right[k] != null);
    }

    private static List<Line> SplitColumns(List<Line> rows, List<(Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY)> tables,
        List<(double y, double x, double w, double h, int op)> figures, double bodySize, IReadOnlyList<PageContentScan.Rule>? rules = null,
        List<(double Entries, double Values)>? sheets = null)
    {
        var gutter = Math.Max(MinGutterEms * bodySize, MinGutter);
        var withText = rows.Where(l => l.Running == 0 && l.Frags.Count > 0).ToList();
        var span = withText.Count > 0 ? withText.Max(l => l.Frags[^1].R) - withText.Min(l => l.MinX) : 0;
        // A row crossing a table is plain when it also holds text beside the table (a column of
        // text next to a table in the other column), so the two split apart.
        // An entry of a table of contents is read whole: no column band runs through it - but through a row of a table of
        // contents set in columns, which holds an entry of each.
        bool Plain(Line l) => l.Running == 0 && (!l.Toc || l.TocAcross) && tables.Where(t => InRegion(l, t.region))
            .All(t => l.Frags.Any(f => f.R < t.region.LLX - gutter / 2 || f.X > t.region.URX + gutter / 2));
        // A row lying inside a table is the table's: it covers the table's width, whatever its cells - and as far as its
        // own text reaches past the table's edge (the names of a diagram's rows, set close beside the grid the table was
        // read from), which a band takes only once its channel shows, see ColumnBand.
        (double L, double R, bool Within)? TableCover(Line l)
        {
            if (l.Running != 0) return null;
            var inside = tables.Where(t => InRegion(l, t.region)).ToList();
            if (inside.Count == 0) return null;
            var text = l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList();
            return (text.Select(f => f.X).Append(inside.Min(t => t.region.LLX)).Min(), text.Select(f => f.R).Append(inside.Max(t => t.region.URX)).Max(),
                l.Frags.All(f => inside.Any(t => f.X >= t.region.LLX - 1 && f.R <= t.region.URX + 1)));
        }
        var result = new List<Line>();
        var i = 0;
        while (i < rows.Count)
        {
            // Rows running through tables or boxes side by side (the two halves of a wrapped table, boxes set beside one
            // another) split at their edges and read region by region, the left first, each as a column of its own.
            if (tables.Count(t => InRegion(rows[i], t.region)) >= 2)
            {
                var regions = tables.Where(t => InRegion(rows[i], t.region)).Select(t => t.region).OrderBy(r => r.LLX).ToList();
                var edges = regions.SelectMany(r => new[] { r.LLX - 1, r.URX + 1 }).OrderBy(x => x).ToList();
                var last = i;
                while (last < rows.Count && regions.Any(r => InRegion(rows[last], r))
                       && rows[last].Frags.All(f => string.IsNullOrWhiteSpace(f.Text) || regions.Any(r => f.X >= r.LLX - 1 && f.R <= r.URX + 1)))
                    last++;
                last = Math.Max(last, i + 1);
                var sides = regions.Select(_ => new List<Line>()).ToList();
                for (var r = i; r < last; r++)
                {
                    // (a line that is no content - a stamp across the page, a text's shadow - is no row of a region: it
                    // stays the line it is, where a piece cut from it was a line of the region's text)
                    if (rows[r].Running != 0)
                    {
                        result.Add(rows[r]);
                        continue;
                    }
                    foreach (var (col, piece) in SplitRow(rows[r], edges))
                        sides[Math.Min(Math.Max((col - 1) / 2, 0), regions.Count - 1)].Add(piece);
                }
                for (var c = 0; c < sides.Count; c++)
                {
                    // A region's text stands as far in from its right edge as from its left.
                    var inset = sides[c].Where(l => l.Frags.Count > 0).Select(l => l.MinX - regions[c].LLX).DefaultIfEmpty(0).Min();
                    for (var k = 0; k < sides[c].Count; k++)
                    {
                        sides[c][k].ColumnRight = regions[c].URX - Math.Max(0, inset);
                        sides[c][k].ColumnStart = c > 0 && k == 0;
                        result.Add(sides[c][k]);
                    }
                }
                i = last;
                continue;
            }
            var (end, channels, lead, ruled) = Plain(rows[i]) ? ColumnBand(rows, i, gutter, span, Plain, TableCover, figures, rules ?? []) : (i, new List<(double L, double R)>(), i, false);
            // A table's own gaps between its columns are no gutter.
            channels = channels.Where(c => !tables.Any(t => (c.L + c.R) / 2 > t.region.LLX && (c.L + c.R) / 2 < t.region.URX
                && rows.Skip(i).Take(end - i).Any(l => InRegion(l, t.region)))).ToList();
            // The rows before the channel showed were taken to hold one column's text: one that
            // crosses the channel (a title above the columns) is no row of the band, which
            // starts after it.
            var crossing = -1;
            for (var r = i; r < lead; r++)
                if (channels.Any(c => rows[r].Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text) && f.X < c.R && f.R > c.L))) crossing = r;
            if (crossing >= i)
            {
                for (var r = i; r <= crossing; r++) result.Add(rows[r]);
                i = crossing + 1;
                continue;
            }
            // A band a rule across its channel closes may be shorter when its sides are set in sizes of their own (a heading
            // beside a note, over the rule): rows set apart at tab stops keep one size across.
            var closed = ruled && channels.Count > 0 && SidesDiffer(rows.Skip(i).Take(end - i).ToList(), (channels[0].L + channels[0].R) / 2);
            if ((end - i < MinColumnRows && !closed) || channels.Count == 0)
            {
                // A lone row holding a table's text and text beside the table splits at the table's
                // edges, the table's piece first (the text beside it reads on after it).
                var edges = tables.Where(t => InRegion(rows[i], t.region)).SelectMany(t => new[] { t.region.LLX - 1, t.region.URX + 1 }).OrderBy(x => x).ToList();
                if (edges.Count > 0 && Plain(rows[i]))
                {
                    result.AddRange(SplitRow(rows[i], edges).Select(p => p.Piece)
                        .OrderBy(p => tables.Any(t => InRegion(p, t.region)) ? 0 : 1));
                    i++;
                    continue;
                }
                result.Add(rows[i]);
                i++;
                continue;
            }
            var bounds = channels.Select(c => (c.L + c.R) / 2).ToList();
            var columns = Enumerable.Range(0, bounds.Count + 1).Select(_ => new List<Line>()).ToList();
            static bool Texted(Line l) => l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text));
            var pieces = Enumerable.Range(i, end - i).Select(r => SplitRow(rows[r], bounds).ToList()).ToList();
            // Columns share rows: where no row holds text on both sides of a channel, and no line on one side stands
            // level with a line on the other (a display title beside a block of smaller lines, on baselines of its
            // own), the text beside it is blocks set at different heights (a release note at the right between a
            // title and a heading), read top to bottom.
            if (Enumerable.Range(0, bounds.Count).Any(b => !pieces.Any(p => p.Any(x => x.Col <= b && Texted(x.Piece))
                                                                      && p.Any(x => x.Col > b && Texted(x.Piece)))
                                                           && !StandLevel(pieces.SelectMany(p => p).Where(x => Texted(x.Piece)).ToList(), b)))
            {
                result.Add(rows[i]);
                i++;
                continue;
            }
            // A first column holding only a section's number, on one row, is no column: the number stands apart at the left
            // of its title (under the indented lines of a list item), and reads on with its row - the rows read as they come.
            if (bounds.Count == 1 && pieces.Where(p => p.Any(x => x.Col == 0 && Texted(x.Piece))).ToList() is [var numbered]
                && numbered.Where(x => x.Col == 0 && Texted(x.Piece)).ToList() is [var number]
                && SafeRegex.IsMatch(SectionNumber, string.Concat(number.Piece.Frags.Select(f => f.Text)).Trim())
                && numbered.Any(x => x.Col == 1 && Texted(x.Piece)))
            {
                result.Add(rows[i]);
                i++;
                continue;
            }
            // Numbered clauses a line each are no columns either ("4.1.7", "4.1.8", "4.1.9", each before its text): every row
            // holding text at the left holds a section's number there and its text after it, one at least numbered in parts.
            if (bounds.Count == 1 && pieces.Where(p => p.Any(x => x.Col == 0 && Texted(x.Piece))).ToList() is { Count: > 1 } clauses
                && clauses.Select(row => row.Where(x => x.Col == 0 && Texted(x.Piece)).ToList() is [var opening]
                                         && string.Concat(opening.Piece.Frags.Select(f => f.Text)).Trim() is var number && SafeRegex.IsMatch(SectionNumber, number)
                                         && row.Any(x => x.Col == 1 && string.Concat(x.Piece.Frags.Select(f => f.Text)).TrimStart() is { Length: > 0 } text && char.IsLetter(text[0]))
                    ? number : null).ToList() is var numbers
                && numbers.All(n => n is not null) && numbers.Any(InParts))
            {
                for (var r = i; r < end; r++) result.Add(rows[r]);
                i = end;
                continue;
            }
            // A glossary is no columns: each term stands level with its definition's first line, the definition going on
            // under itself - rows holding text at the right only - and the terms leave most of their side empty.
            // (a sheet whose entries end with a letter before some positions shows a channel before the letters too: it is
            // a sheet by its last channel, the positions', what stands left of that its entries - the letters standing
            // on few rows, where a table's column holds a cell on most, and a table of more columns shows more channels)
            var sheet = bounds.Count == 1 ? PositionSheet(pieces, 1)
                : bounds.Count == 2 && pieces.Count(p => p.Any(x => x.Col == 1 && Texted(x.Piece))) <= SheetLetterRowsShare * pieces.Count
                  && PositionSheet(Enumerable.Range(i, end - i).Select(r => SplitRow(rows[r], [bounds[^1]]).ToList()).ToList(), 1, reaching: false);
            // (a band too short to show a sheet - an entry or two and their positions between two notices' titles - set at
            // the edges of a sheet the document has shown already is that sheet going on)
            var sheetAt = SheetEdges(Enumerable.Range(i, end - i).Select(r => SplitRow(rows[r], [bounds[^1]]).ToList()).ToList());
            if (sheet && sheetAt is { } shown) sheets?.Add(shown);
            var known = !sheet && sheetAt is { } set && sheets is not null
                        && sheets.Any(e => Math.Abs(e.Entries - set.Entries) <= AlignTolerance && Math.Abs(e.Values - set.Values) <= AlignTolerance);
            if (Glossary(pieces, bounds.Count) || sheet || known || CodedEntries(pieces, bounds.Count))
            {
                if (sheet) end = SheetEnd(rows, i, end, Plain);
                for (var r = i; r < end; r++) result.Add(rows[r]);
                i = end;
                continue;
            }
            // A last column holding text on one row only is no column: text standing apart at the right of a row (a
            // running head's page label at the right of its title) reads on with the rest of its row.
            var lone = pieces.Where(p => p.Any(x => x.Col == bounds.Count && Texted(x.Piece))).ToList();
            if (bounds.Count > 0 && lone.Count < MinColumnLines && lone.Count > 0)
            {
                var at = pieces.IndexOf(lone[0]);
                pieces[at] = SplitRow(rows[i + at], bounds.Take(bounds.Count - 1).ToList()).ToList();
            }
            foreach (var (col, piece) in pieces.SelectMany(p => p))
                columns[col].Add(piece);
            for (var c = 0; c < columns.Count; c++)
            {
                var right = columns[c].Where(l => l.Frags.Count > 0).Select(l => l.Frags[^1].R).DefaultIfEmpty(0).Max();
                for (var k = 0; k < columns[c].Count; k++)
                {
                    columns[c][k].ColumnRight = right;
                    columns[c][k].ColumnStart = c > 0 && k == 0;
                    result.Add(columns[c][k]);
                }
            }
            i = end;
        }
        return result;
    }

    /// <summary>Grow a column band from row <paramref name="start"/>: rows join while the
    /// union of their text still leaves at least one interior channel a gutter wide. Returns
    /// the end (exclusive), the channels, and the row the channel first showed at (the rows
    /// before it held one column's text only).</summary>
    private static (int End, List<(double L, double R)> Channels, int Lead, bool Ruled) ColumnBand(
        List<Line> rows, int start, double gutter, double span, Func<Line, bool> plain,
        Func<Line, (double L, double R, bool Within)?> tableCover,
        List<(double y, double x, double w, double h, int op)> figures, IReadOnlyList<PageContentScan.Rule> rules)
    {
        var cover = new List<(double L, double R)>();
        var text = new List<(double L, double R)>();
        var channels = new List<(double L, double R)>();
        var lead = start;
        var j = start;
        for (; j < rows.Count; j++)
        {
            // An image beside the row counts as covered: text flowing around a figure is not
            // two columns. A gutter has text on both sides, not text and a picture. A row of a
            // table is the table's width (a table standing in one column beside text).
            var row = rows[j];
            // A rule drawn across the band's text between the rows ends the band: the rows under it are set apart from it (a
            // short rule within one side - a sum's - parts nothing).
            if (channels.Count > 0 && text.Count > 0 && rules.Any(r => r.Horizontal && r.Drawn && r.At < rows[j - 1].Y && r.At > row.Y + row.Size
                                                                       && r.From <= text.Min(t => t.L) + gutter && r.To >= text.Max(t => t.R) - gutter))
                return (j, channels, lead, true);
            List<(double L, double R)> rowText;
            if (plain(row)) rowText = row.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).Select(f => (L: f.X, R: f.R)).ToList();
            // (a table's row whose text reaches past the table's edge - no text a column's distance clear of it - goes on
            // in a band that has shown a channel reaching out of the table which the row's text keeps clear of: the
            // table stands in one of the band's columns)
            else if (tableCover(row) is { } table && (table.Within || channels.Any(c => (c.R > table.R || c.L < table.L)
                         && row.Frags.All(f => string.IsNullOrWhiteSpace(f.Text) || f.R <= c.L || f.X >= c.R))))
                rowText = [(table.L, table.R)];
            else break;
            var nextText = Union(text.Concat(rowText));
            var next = Union(cover.Concat(rowText)
                .Concat(figures.Where(f => f.y <= row.Y + row.Size && f.y + f.h >= row.Y).Select(f => (f.x, f.x + f.w))));
            bool HasText((double L, double R) iv) => nextText.Any(t => t.R > iv.L && t.L < iv.R);
            // A side has text when its nearest stretch does, or a picture standing beside text on that side, as near as text beside a picture stands (an
            // icon at the start of a note is the note's column's).
            bool TextLeft(int k) => HasText(next[k]) || (k > 0 && HasText(next[k - 1]) && next[k].L - next[k - 1].R <= PictureGap);
            bool TextRight(int k) => HasText(next[k]) || (k + 1 < next.Count && HasText(next[k + 1]) && next[k + 1].L - next[k].R <= PictureGap);
            var gaps = new List<(double L, double R)>();
            for (var k = 1; k < next.Count; k++)
                if (next[k].L - next[k - 1].R >= gutter && TextLeft(k - 1) && TextRight(k))
                    gaps.Add((next[k - 1].R, next[k].L));
            // The gap after a list's labels is no gutter: on every row with text on both sides of it, the text left of
            // it is the row's label and the row's body starts where the gap ends - or it is the row's heading label,
            // set apart from the title at a tab stop (2. Titel:  Strafbehörden; Art. 13  Gerichte). A row with text on
            // one side only - a paragraph's short last line over the labels, a label alone at the foot of a page, the
            // item's text on the next - tells nothing of the gap; rows on one side each (a title beside a block of
            // lines on baselines of their own) keep it.
            gaps.RemoveAll(gap =>
            {
                bool Left(Line l) => l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text) && (f.X + f.R) / 2 < gap.L);
                bool Right(Line l) => l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text) && (f.X + f.R) / 2 > gap.R);
                bool Labelled(Line l) => (ListBodyX(l) is { } bodyX && Math.Abs(bodyX - gap.R) <= AlignTolerance) || LabelledLeft(l, gap.L);
                var band = Enumerable.Range(start, j - start + 1).Select(r => rows[r]).ToList();
                return band.Any(l => Left(l) && Right(l)) && band.All(l => !Left(l) || !Right(l) || Labelled(l));
            });
            if (gaps.Count == 0)
            {
                // Before the channel shows, the first rows may hold one column's text only
                // (columns rarely start on the same baseline); a wide row ends the band. Once
                // it shows, a row keeping to one side of every channel stays in the band: text
                // beside a figure, or one column going on after the other ended.
                var width = rowText.Count > 0 ? rowText.Max(t => t.R) - rowText.Min(t => t.L) : 0;
                var aside = channels.Count > 0 && rowText.Count > 0
                            && channels.All(c => rowText.All(t => t.R <= c.L || t.L >= c.R));
                // (the band's first row may be wide: rows before the channel that cross it are no rows of the band)
                if (!aside && (channels.Count > 0 || j - start >= MaxLeadRows || (width > NarrowRowShare * span && j > start))) break;
                cover = next;
                text = nextText;
                continue;
            }
            if (channels.Count == 0) lead = j;
            cover = next;
            text = nextText;
            channels = gaps;
        }
        return (j, channels, lead, false);
    }

    // A heading's label set apart from its title at a tab stop: a few words ending in a colon (a chapter's kind and
    // number - "2. Titel:"), or a number with a word before or after it (an article's - "Art. 13", "2 Satz").
    private static readonly System.Text.RegularExpressions.Regex HeadingLabel = new(
        @"^(?:\S+\s+){0,2}\S+:$|^(?:\p{L}{1,4}\.?\s*)?\d{1,3}[a-z]?\.?(?:\s+\p{L}+)?$",
        System.Text.RegularExpressions.RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>Whether the text of <paramref name="row"/> left of <paramref name="x"/> is a heading's label (see
    /// <see cref="HeadingLabel"/>) or a clause's number in parts ("4.5.2.6.3.1"), its text set apart after it.</summary>
    private static bool LabelledLeft(Line row, double x)
        => string.Join(" ", row.Frags.Where(f => (f.X + f.R) / 2 < x).Select(f => f.Text)).Trim() is var label
           && (SafeRegex.IsMatch(HeadingLabel, label) || (SafeRegex.IsMatch(SectionNumber, label) && InParts(label)));

    // Two sides are set in sizes of their own when their largest sizes differ by this much (points).
    private const double SizeApart = 1.0;

    /// <summary>Whether the text left of <paramref name="bound"/> and the text right of it are set in sizes of their own.</summary>
    private static bool SidesDiffer(List<Line> rows, double bound)
    {
        var frags = rows.SelectMany(l => l.Frags).Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList();
        var (left, right) = (frags.Where(f => f.R <= bound).ToList(), frags.Where(f => f.X >= bound).ToList());
        return left.Count > 0 && right.Count > 0 && Math.Abs(left.Max(f => f.Size) - right.Max(f => f.Size)) >= SizeApart;
    }

    // A line's glyphs stand from this share of its size under its baseline to this share over it.
    private const double GlyphsUnder = 0.2;
    private const double GlyphsOver = 0.75;
    // Two lines stand level when their glyphs share at least this share of the smaller one's size in height.
    private const double LevelShare = 0.25;

    /// <summary>Whether a line left of column bound <paramref name="b"/> stands level with one right of it: their
    /// glyphs share part of their height.</summary>
    private static bool StandLevel(List<(int Col, Line Piece)> pieces, int b)
    {
        static (double Low, double High) Glyphs(Line l) => (l.Baseline - GlyphsUnder * l.Size, l.Baseline + GlyphsOver * l.Size);
        return pieces.Where(x => x.Col <= b).Any(l => pieces.Where(x => x.Col > b).Any(r =>
        {
            var (a, c) = (Glyphs(l.Piece), Glyphs(r.Piece));
            return Math.Min(a.High, c.High) - Math.Max(a.Low, c.Low) >= LevelShare * Math.Min(l.Piece.Size, r.Piece.Size);
        }));
    }

    /// <summary>Merge intervals into disjoint ones, left to right.</summary>
    private static List<(double L, double R)> Union(IEnumerable<(double L, double R)> intervals)
    {
        var result = new List<(double L, double R)>();
        foreach (var iv in intervals.OrderBy(v => v.L))
        {
            if (result.Count > 0 && iv.L <= result[^1].R) result[^1] = (result[^1].L, Math.Max(result[^1].R, iv.R));
            else result.Add(iv);
        }
        return result;
    }

    /// <summary>A row's fragments split at the column bounds: one line per column it has text in.</summary>
    private static IEnumerable<(int Col, Line Piece)> SplitRow(Line row, List<double> bounds)
    {
        foreach (var group in row.Frags.GroupBy(f => bounds.Count(b => b < (f.X + f.R) / 2)).OrderBy(g => g.Key))
        {
            var frags = group.OrderBy(f => f.X).ToList();
            var size = DominantSize(frags.Select(f => (f.Size, f.Text)));
            var baseline = TextBaseline(frags.Select(f => (f.Size, f.Base, f.Text)), size);
            // The piece stands where its text does: a mark raised over it is no part of its place.
            var at = frags.OrderBy(f => Math.Abs(f.Base - baseline)).First();
            var piece = new Line { Y = at.Y, Baseline = baseline, Size = size, MinX = frags[0].X, Frags = frags };
            // (a piece of a row of a table of contents set in columns is an entry where it ends as one)
            piece.Toc = row.TocAcross && EndsAsTocEntry(piece);
            yield return (group.Key, piece);
        }
    }

    // Lines whose sizes differ by more than this share of the larger are set in different type.
    private const double OtherTypeShare = 0.2;

    /// <summary>At the top of a column the previous line is the bottom of the column before:
    /// the paragraph goes on only when the text visibly continues there
    /// (<see cref="ContinuesAfterBreak"/>, the column's right edge being the edge its lines run to) - and never from a line
    /// set in another size: a figure's label standing last in its column goes on in no paragraph of the next column's
    /// text, however that text starts (a paragraph going on from the page before starts in lower case).</summary>
    private static bool ContinuesInNextColumn(Line last, Line first)
        => ContinuesAfterBreak(last, first, last.ColumnRight);
}
