using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LS = Aspose.Pdf.LogicalStructure;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A paragraph ends where the gap to the next line exceeds this many usual line pitches.
    private const double ParagraphGapFactor = 1.4;
    // The usual pitch is never taken as more than this many body sizes (a page of one-line
    // paragraphs has only paragraph gaps to measure).
    private const double MaxPitchFactor = 1.3;
    // A line this much further right than the previous one opens a paragraph (first-line indent).
    private const double IndentStep = 8.0;
    // ... but at most this many ems further right, and at least this share of a pitch lower.
    private const double MaxIndentEms = 4.0;
    private const double MinLineStepFactor = 0.6;
    // Two list labels, or a continuation line and its item's body, align within this distance.
    private const double AlignTolerance = 3.0;
    // Fragments further apart than this fraction of the text size are separate table cells.
    private const double CellGapFactor = 0.2;
    // A line ending within this many ems of the page's text margin is a full line.
    private const double FullLineEms = 3.0;
    // The next line of a wrapped heading sits within this many heading sizes below it.
    private const double HeadingWrapFactor = 1.6;
    // A line ending this many ems before its column's right edge is short of it.
    private const double ShortLineEms = 1.0;
    // A column is justified when at least this share of its body lines (and at least this many)
    // run from its left edge to its right: there a line short of the edge is its paragraph's
    // last. A short ragged paragraph has two lines of one length by chance.
    private const double JustifiedColumnShare = 0.7;
    private const int JustifiedColumnMinLines = 4;
    // Two lines in a row each narrower than this share of their column are lines of their own
    // (names, an address, entries), not one paragraph's wrapped lines.
    private const double ShortLineShare = 0.6;
    // A heading line wraps to the next only when it runs at least this share of its column: a
    // list of short lines at heading size is a heading per line.
    private const double HeadingWrapShare = 0.4;
    // Prose columns fill their width; a table has short cells somewhere.
    private const double ProseFill = 0.7;
    // Columns each filled to this share of their width, each at least this many text sizes
    // wide, whose cells mostly end mid-sentence, are columns of running prose.
    private const double ProseColumnsFill = 0.9;
    private const double ProseColumnMinEms = 10;
    private const double ProseOpenEnds = 0.5;
    // Cells centred on their column within this share of the text size (their starts spread
    // more) are a grid of centred text, not a table.
    private const double CentreTolEms = 0.5;
    // ... and at least this share of its lines start in lower case (a sentence carried over).
    private const double ProseContinuation = 0.3;

    // A list label on its own: a bullet glyph, or a number / letter / roman numeral with . or ) - a number may
    // carry a letter, as a form's lines do (7a., 12b)) - or a number in brackets, as a list of references labels its entries.
    private static readonly Regex LabelOnly = new(
        @"^\s*([•◦▪▫‣⁃●○■□◆◇➢➤►▸–—\-\*·]|\(?(\d{1,3}[a-z]?|[a-zA-Z]|[ivxlcdmIVXLCDM]{1,6})[.)]|\[\d{1,3}\])\s*$", RegexOptions.Compiled, RegexLimits.Timeout);
    // What a numbered label's pieces spell so far: a number, a letter after it, its stop, a bracket round it.
    private static readonly Regex LabelStart = new(@"^\s*(\(?\d{1,3}[a-z]?[.)]?|\[\d{1,3}\]?)\s*$", RegexOptions.Compiled, RegexLimits.Timeout);
    // Pieces of one label are of one size and stand on one line within this (points).
    private const double SameSizeTolerance = 0.5;
    // The pieces of one label follow one another within this share of the text's size (a space is wider).
    private const double LabelPieceEms = 0.1;
    // A label that starts a fragment followed by the item's text.
    private static readonly Regex LabelLead = new(
        @"^\s*([•◦▪▫‣⁃●○■□◆◇➢➤►▸·]|\d{1,3}[a-z]?[.)]|\[\d{1,3}\])\s+\S", RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>Whether a line at the body's size, all bold, is the bold lead of a paragraph running on into the next
    /// line: the next line of its column opens with bold words, then turns to the body's type - a run-in heading, no
    /// heading of its own.</summary>
    private static bool RunInLead(PageAnalysisState pa, Line line)
    {
        if (Math.Abs(line.Size - pa.bodySize) > 0.6) return false;
        var at = pa.lines.IndexOf(line);
#pragma warning disable S1244 // both sides copy one stored value - exact equality is the grouping
        var next = pa.lines.Skip(at + 1).FirstOrDefault(l => l.Running == 0 && l.Frags.Count > 0 && l.ColumnRight == line.ColumnRight);
#pragma warning restore S1244
        if (next is null || line.Y - next.Y > MaxPitchFactor * pa.bodySize) return false;
        var words = next.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList();
        return words.Count >= 2 && IsBold(words[0].Font) && words.Skip(1).Any(f => !IsBold(f.Font));
    }

    private static void ClassifyLine(PageAnalysisState pa, Line line, HeadingRule headingRule)
    {
        if (line.Running != 0) return; // a running header or footer: an artifact, not content
        if (line.Toc)
        {
            // An entry of a table of contents is one of its own, whatever the lines around it.
            FlushParagraph(pa);
            FlushList(pa);
            line.BlockId = pa.run.NextBlockId++;
            Emit(pa, new Block { Id = line.BlockId, Kind = BlockKind.Paragraph, Toc = true, Y = line.Y, SortTop = line.Y + line.Size, Lines = [line] }, [line]);
            pa.prev = null;
            pa.heading = null;
            return;
        }
        var level = headingRule.LevelOf(line, pa.page.Number);
        // (a formula's line set larger than the page's other text - its indices and exponents - is the formula's)
        if (level > 0 && (RunInLead(pa, line) || InFormulas(pa.formulas, line))) level = 0;
        if (level == 0) pa.heading = null;
        if (line.ColumnStart)
        {
            // A new column: the lines above belong to another column, so gaps and indents
            // against them mean nothing; the paragraph goes on only if the text does, and never
            // into a table.
            if (pa.paraLines is null || pa.prev is null || pa.tables.Any(t => InRegion(line, t.region))
                || !ContinuesInNextColumn(pa.prev, line))
            {
                FlushParagraph(pa);
                FlushList(pa);
                pa.prev = null;
            }
            else
            {
                pa.paraLines.Add(line);
                pa.prev = line;
                return;
            }
        }

        var inTable = -1;
        for (var t = 0; t < pa.tables.Count; t++)
            if (InRegion(line, pa.tables[t].region)) { inTable = t; break; }

        if (inTable >= 0)
        {
            // A paragraph in a column beside the table goes on past the table's rows.
            var region = pa.tables[inTable].region;
            var beside = pa.paraLines is { Count: > 0 } pending
                         && pending.All(l => l.Frags.Count > 0 && (l.Frags[^1].R < region.LLX || l.MinX > region.URX));
            if (!beside)
            {
                FlushParagraph(pa);
                pa.prev = null;
            }
            FlushList(pa);
            if (!pa.tableEmitted[inTable])
            {
                pa.tableIds[inTable] = pa.run.NextBlockId++;
                Emit(pa, new Block { Id = pa.tableIds[inTable], Kind = BlockKind.Table, TableIndex = inTable, Rows = pa.tables[inTable].rows, Cols = pa.tables[inTable].cols, Y = line.Y, SortTop = line.Y + line.Size }, null);
                pa.tableEmitted[inTable] = true;
            }
            line.BlockId = pa.tableIds[inTable];
            return; // the table's cell text doesn't form paragraphs
        }

        var headingIdx = level - 1;
        if (headingIdx >= 0)
        {
            FlushParagraph(pa);
            FlushList(pa);
            // A heading wrapped over lines: the same size right below the heading line before.
            if (pa.heading is { } above && pa.result.Count > 0 && pa.result[^1].Kind == BlockKind.Heading
                && pa.result[^1].Level == Math.Min(level, 6)
                && Math.Abs(above.Size - line.Size) < 0.5 && above.Y - line.Y > 0 && above.Y - line.Y < HeadingWrapFactor * line.Size
                && RunsWide(pa, above))
            {
                var h = pa.result[^1];
                line.BlockId = h.Id;
                h.Y = line.Y;
                pa.result[^1] = h;
                pa.blockLines[^1]!.Add(line);
                pa.heading = line;
                return;
            }
            line.BlockId = pa.run.NextBlockId++;
            Emit(pa, new Block { Id = line.BlockId, Kind = BlockKind.Heading, Level = Math.Min(headingIdx + 1, 6), Y = line.Y, SortTop = line.Y + line.Size, TextMinX = line.MinX }, new List<Line> { line });
            pa.prev = null;
            pa.heading = line;
            return;
        }

        if (ListBodyX(line) is { } bodyX && !IsFootLine(pa, line) && !NumberRunningOn(pa, line))
        {
            FlushParagraph(pa);
            // A list's labels stand in one place and are of one kind: a number after bullets opens another.
            if (pa.listItems is not null && (Math.Abs(line.MinX - pa.listLabelX) > AlignTolerance
                                             || NumberLabelled(line) != NumberLabelled(pa.listItems[0].Lines[0]))) FlushList(pa);
            if (pa.listItems is null) { pa.listItems = []; pa.listLabelX = line.MinX; }
            pa.item = new ListItem { LabelX = line.MinX, BodyX = bodyX };
            pa.item.Lines.Add(line);
            pa.listItems.Add(pa.item);
            pa.prev = line;
            return;
        }
        if (pa.item is not null && !IsGap(pa, line)
            && (Math.Abs(line.MinX - pa.item.BodyX) <= AlignTolerance || HangsBackToLabel(pa, line) || UnderDashedLine(pa.item, line)
                // (an item whose first line's text is set a blank further in wraps to where the list's items have their text)
                || (line.MinX < pa.item.BodyX && pa.listItems is { Count: > 1 } items && items.Any(i => !ReferenceEquals(i, pa.item) && Math.Abs(i.BodyX - line.MinX) <= AlignTolerance))
                || WrapsUnderWhatOpensItsLine(pa.item, line)))
        {
            pa.item.Lines.Add(line);
            pa.prev = line;
            return;
        }
        FlushList(pa, goesOn: true);

        // Consecutive body lines form one paragraph until a gap, a first-line indent, an outdent
        // from a hanging indent, or a line that ends its paragraph.
        // (and until a numbered clause under a paragraph that opened with one: clauses a line each are paragraphs each)
        if (pa.paraLines is not null && (IsGap(pa, line) || IsIndent(pa, line) || IsOutdent(pa, line) || EndsParagraph(pa, line) || EndsNote(pa, line)
                                         || (InParts(ClauseNumber(line)) && InParts(ClauseNumber(pa.paraLines[0])))
                                         // (and a dashed line under a paragraph that opened with one: dashed items a line each)
                                         || (Dashed(line) && Dashed(pa.paraLines[0]))
                                         || (pa.prev is { } before && FrameIndex(pa, before) != FrameIndex(pa, line))))
            FlushParagraph(pa);
        (pa.paraLines ??= []).Add(line);
        pa.prev = line;
    }

    /// <summary>The frame a line stands in, -1 for none: a rule from side to side of a box parts its text into the
    /// paragraphs of each band, as the box's edge parts it from the page's.</summary>
    private static int FrameIndex(PageAnalysisState pa, Line line)
        => pa.frames.FindIndex(f => InsideBox(line, f.LLX, f.LLY, f.URX, f.URY));

    /// <summary>A number ending a sentence at the start of a line ("... a payment with Form" / "941. Mail your
    /// return ...") is the paragraph's text, no label: the line stands under the open paragraph's last line, at its
    /// pitch and where it starts - or back from it, that line the paragraph's first, set in - and that line's text
    /// goes on: it ends no sentence and leads in no list.</summary>
    private static bool NumberRunningOn(PageAnalysisState pa, Line line)
    {
        if (pa.item is not null || pa.paraLines is not { Count: > 0 } || pa.prev is not { Frags.Count: > 0 } prev || line.Frags.Count == 0) return false;
        if (!char.IsDigit(line.Frags[0].Text.TrimStart().FirstOrDefault())) return false;
        var setIn = pa.paraLines.Count == 1 && prev.MinX - line.MinX is var back && back > 0 && back < MaxIndentEms * line.Size;
        if (IsGap(pa, line) || (Math.Abs(line.MinX - prev.MinX) > AlignTolerance && !setIn) || Math.Abs(line.Size - prev.Size) > 0.5) return false;
        var text = string.Concat(prev.Frags.Select(f => f.Text)).TrimEnd();
        return text.Length > 0 && ".!?:;".IndexOf(text[^1]) < 0;
    }

    // A title's type is at least this many times the size of the text under it, and a title has at least this many letters.
    private const double TitleSizeFactor = 1.5;
    private const int MinTitleLetters = 4;

    private static bool IsGap(PageAnalysisState pa, Line line) =>
        pa.prev is { } prev && prev.Y - line.Y > pa.pitch * ParagraphGapFactor;

    /// <summary>A first-line indent: a full line below the previous one, starting a little (at
    /// most a few ems) further right. A fragment raised or lowered part-way along a line forms
    /// a "line" of its own that starts far right and sits close by: that is not an indent. Nor
    /// is the second line of a hanging indent (a bibliography entry): the line before it is the
    /// paragraph's first, and its text goes on - it ends in a hyphen joining a word, or it ran
    /// to its block's edge without ending a sentence.</summary>
    private static bool IsIndent(PageAnalysisState pa, Line line)
    {
        if (pa.prev is not { } prev) return false;
        var step = line.MinX - prev.MinX;
        if (step <= IndentStep || step >= MaxIndentEms * line.Size || prev.Y - line.Y <= MinLineStepFactor * pa.pitch) return false;
        // (nor the line a dashed line wraps to, under its text: the paragraph hangs from its dash)
        if (pa.paraLines is { Count: 1 } && Dashed(prev) && step <= MaxDashHangEms * line.Size) return false;
        return !HangsFrom(pa, prev, line);
    }

    /// <summary>Whether <paramref name="line"/> is the second line of a paragraph hanging from
    /// <paramref name="first"/>: the first is alone in its paragraph and its text goes on.</summary>
    private static bool HangsFrom(PageAnalysisState pa, Line first, Line line)
    {
        if (pa.paraLines is not { Count: 1 } || first.Frags.Count == 0 || line.Frags.Count == 0) return false;
        var text = string.Concat(first.Frags.Select(f => f.Text)).TrimEnd();
        if (text.Length == 0) return false;
        if (text.Length >= 2 && text[^1] == '-' && char.IsLetter(text[^2])) return true;
        if (".!?:".IndexOf(text[^1]) >= 0) return false;
        var (_, right) = ColumnBounds(pa, first);
        var edge = Math.Max(right, line.Frags[^1].R);
        return edge - first.Frags[^1].R <= ShortLineEms * first.Size;
    }

    // A clause's label opening its line: a number, a letter or a roman numeral in brackets, then its text.
    private static readonly Regex ClauseLabel = new(@"^\s*\((\d{1,3}[a-z]?|[a-zA-Z]|[ivxlcdm]{1,6})\)\s+\S", RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>An outdent from a hanging indent: the open paragraph's lines after its first
    /// all start where the previous line does, and this line starts back where the first did
    /// (the next bibliography entry). Or the paragraph's lines - one, or more - are a clause's sub-clause and this line the
    /// next clause: they all start at one place, the last of them ends where this line's label had room after it, and
    /// this line starts further left with a label in brackets - "(b) ", "(iv) ".</summary>
    private static bool IsOutdent(PageAnalysisState pa, Line line)
    {
        if (pa.prev is not { Frags.Count: > 0 } prev || pa.paraLines is not { Count: >= 1 } lines || prev.MinX - line.MinX <= IndentStep) return false;
        if (lines.All(l => Math.Abs(l.MinX - prev.MinX) <= AlignTolerance))
            return SafeRegex.IsMatch(ClauseLabel, string.Concat(line.Frags.Select(f => f.Text)))
                   && prev.Frags[^1].R + SpaceEms * prev.Size + FirstWordWidth(line) <= ColumnBounds(pa, prev).Right;
        return lines.Count >= 2 && Math.Abs(line.MinX - lines[0].MinX) <= AlignTolerance && lines.Skip(1).All(l => Math.Abs(l.MinX - prev.MinX) <= AlignTolerance);
    }

    /// <summary>The column a line stands in: its left edge (where the page's lines of that
    /// column start furthest left) and its right edge (the column's, or the page's text margin).</summary>
    private static (double Left, double Right) ColumnBounds(PageAnalysisState pa, Line line)
    {
        var column = line.ColumnRight;
        var right = column > 0 ? column : pa.margin;
#pragma warning disable S1244 // both sides copy one stored value - exact equality is the grouping
        var left = pa.lines.Where(l => l.Running == 0 && l.Frags.Count > 0 && l.ColumnRight == column)
#pragma warning restore S1244
            .Select(l => l.MinX).DefaultIfEmpty(line.MinX).Min();
        return (left, right);
    }

    private static double Width(Line line) => line.Frags.Count > 0 ? line.Frags[^1].R - line.MinX : 0;

    /// <summary>Whether a heading line runs wide enough of its column for the next line at its
    /// size to be its wrapped continuation rather than a heading of its own.</summary>
    private static bool RunsWide(PageAnalysisState pa, Line line)
    {
        var (left, right) = ColumnBounds(pa, line);
        return right - left <= 0 || Width(line) >= HeadingWrapShare * (right - left);
    }

    // A dash and the blank after it, opening a line.
    private static readonly Regex DashLead = new(@"^\s*[–—\-]\s+\S", RegexOptions.Compiled, RegexLimits.Timeout);
    // A dashed line's text, and so the lines under it, start no further than this many of its size after its dash.
    private const double MaxDashHangEms = 2.5;

    /// <summary>Whether a line under a list item's first is the line that one wraps to, where something that is no text
    /// opens the item - a label's picture after its bullet, the item's words set on after it: the first line's text starts
    /// far from the label, and the item's later lines start a hang's width after the label, where the picture does.</summary>
    private static bool WrapsUnderWhatOpensItsLine(ListItem item, Line line)
    {
        var hang = line.MinX - item.LabelX;
        if (hang <= AlignTolerance || hang > MaxDashHangEms * line.Size || item.BodyX - item.LabelX <= 2 * MaxDashHangEms * line.Size) return false;
        return item.Lines.Count == 1 || item.Lines.Skip(1).All(l => Math.Abs(l.MinX - line.MinX) <= AlignTolerance);
    }

    /// <summary>Whether a line opens with a dash and the blank after it: an item marked by a dash.</summary>
    private static bool Dashed(Line line) => line.Frags.Count > 0 && SafeRegex.IsMatch(DashLead, string.Concat(line.Frags.Select(f => f.Text)));

    /// <summary>Whether a line set in from a list item's text is of the item's own items - lines of its text each opening
    /// with a dash, items within the item, which a list of items a line each knows nothing of: the line a dashed one
    /// wraps to starts under that one's text, not under the item's, and ended the list, the item's later dashed lines
    /// paragraphs after it. Such a line starts a little further in than the dashed line before it - the line that one
    /// wraps to, or a dashed line of its own, an item further in - or where a line after the item's first dashed one
    /// starts already.</summary>
    private static bool UnderDashedLine(ListItem item, Line line)
    {
        var first = item.Lines.FindIndex(1, l => Dashed(l) && Math.Abs(l.MinX - item.BodyX) <= AlignTolerance);
        if (first < 0) return false;
        if (item.Lines.Skip(first).Any(l => Math.Abs(l.MinX - line.MinX) <= AlignTolerance)) return true;
        var set = line.MinX - item.Lines.Last(Dashed).MinX;
        return set > AlignTolerance && set <= MaxDashHangEms * line.Size;
    }

    /// <summary>A list item's wrapped line set back under its label rather than its body (a
    /// list without a hanging indent): it goes on with the item when it carries the sentence on
    /// in lower case, or the item's line before it ran to the column's edge.</summary>
    private static bool HangsBackToLabel(PageAnalysisState pa, Line line)
    {
        if (pa.item is not { Lines.Count: > 0 } item || Math.Abs(line.MinX - item.LabelX) > AlignTolerance) return false;
        var text = string.Concat(line.Frags.Select(f => f.Text)).TrimStart();
        if (text.Length > 0 && char.IsLower(text[0])) return true;
        var last = item.Lines[^1];
        var (_, right) = ColumnBounds(pa, last);
        return last.Frags.Count > 0 && right - last.Frags[^1].R <= ShortLineEms * last.Size;
    }

    /// <summary>Whether the line before <paramref name="line"/> ends its paragraph: in a
    /// justified column a line short of its block's right edge is a paragraph's last - the
    /// block's edge being where its other lines and the next line end, so an abstract set
    /// narrower than its column keeps its lines; and two lines in a row set at the same left
    /// edge, each much narrower than the column and ending well short of its right edge, are
    /// lines of their own (an address, a glossary column), unless the second carries a
    /// sentence on in lower case.</summary>
    private static bool EndsParagraph(PageAnalysisState pa, Line line)
    {
        if (pa.prev is not { Frags.Count: > 0 } prev || line.Frags.Count == 0) return false;
        var (left, right) = ColumnBounds(pa, prev);
        var width = right - left;
        if (width <= 0) return false;
        bool ShortOfEdge(Line l) => right - l.Frags[^1].R > ShortLineEms * l.Size;
        var blockEdge = (pa.paraLines ?? []).Where(l => l != prev && l.Frags.Count > 0).Select(l => l.Frags[^1].R)
            .Append(line.Frags[^1].R).Max();
        var shortOfBlock = blockEdge - prev.Frags[^1].R > ShortLineEms * prev.Size;
        if (ShortOfEdge(prev) && shortOfBlock && IsJustifiedColumn(pa, prev)) return true;
        if (CentredAbove(pa, line, left, right)) return true;
        if (IsIndexPage(pa) && EndsAnIndexEntry(prev, line)) return true;
        var next = string.Concat(line.Frags.Select(f => f.Text)).TrimStart();
        if (next.Length > 0 && char.IsLower(next[0])) return false;
        return Math.Abs(prev.MinX - line.MinX) <= AlignTolerance && ShortOfEdge(prev) && ShortOfEdge(line)
               && Width(prev) < ShortLineShare * width && Width(line) < ShortLineShare * width;
    }

    // A page is an index's when this share of its lines end in the pages they name.
    private const double IndexLinesShare = 0.5;
    private const int MinIndexLines = 10;

    /// <summary>Whether the page is a page of an index: enough lines, a good share of them words closed by page numbers
    /// (the rest are the entries' heads and the lines their text wraps over).</summary>
    private static bool IsIndexPage(PageAnalysisState pa)
    {
        if (pa.indexPage is { } known) return known;
        var lines = pa.lines.Where(l => l.Running == 0 && l.Frags.Count > 0).ToList();
        var index = lines.Count >= MinIndexLines && lines.Count(NamesItsPages) >= IndexLinesShare * lines.Count;
        pa.indexPage = index;
        return index;
    }

    // An entry of an index: words without a figure in them, closed by the pages they name, set apart from them - a number of up to four
    // figures, or several between commas or dashes. (A row of a table of amounts ends in figures too: longer ones, with
    // decimals, or after other figures.)
    private static readonly Regex IndexEntry = new(@"^[^\d]*\p{L}[^\d]*?[\s,]\d{1,4}(?:\s*[,\u2013-]\s*\d{1,4})*\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexLimits.Timeout);

    /// <summary>Whether a line is words closed by the pages they name, as the last line of an index's entry is.</summary>
    // (a page number set as a piece of its own stands apart from the words as one after a space does)
    private static bool NamesItsPages(Line line) => SafeRegex.IsMatch(IndexEntry, string.Join(" ", line.Frags.Select(f => f.Text)));

    /// <summary>Whether <paramref name="prev"/>, a line of an index's page, is the last line of an entry: it ends in a
    /// page number and the line under it starts no further in - the next entry, in lower case as an index sets them,
    /// never the same sentence going on (an entry's own text wraps to lines set further in).</summary>
    private static bool EndsAnIndexEntry(Line prev, Line line)
        => line.MinX <= prev.MinX + AlignTolerance && string.Concat(prev.Frags.Select(f => f.Text)).TrimEnd() is { Length: > 0 } text && char.IsDigit(text[^1]);

    /// <summary>Whether the open paragraph's lines are set centred - two or more of different lengths, each well in from
    /// its column's edges, its middle on the column's - and <paramref name="line"/> starts at the column's left edge: a
    /// heading set centred over the text under it (a box's title over its entries).</summary>
    private static bool CentredAbove(PageAnalysisState pa, Line line, double left, double right)
    {
        if (pa.paraLines is not { Count: >= 2 } lines || lines.Any(l => l.Frags.Count == 0)) return false;
        var tol = Math.Max(EdgeToleranceFloor, EdgeToleranceEms * line.Size);
        var centre = (left + right) / 2;
        bool Centred(Line l) => Math.Abs((l.MinX + l.Frags[^1].R) / 2 - centre) <= tol
                                && l.MinX - left > InsetTolerances * tol && right - l.Frags[^1].R > InsetTolerances * tol;
        // Lines of different lengths: one line's middle falls on the column's by chance.
        return lines.Max(l => l.MinX) - lines.Min(l => l.MinX) > tol
               && lines.All(Centred) && line.MinX - left <= tol && !Centred(line);
    }

    /// <summary>Whether a paragraph's lines are lines of their own: a block set flush right or
    /// centred whose every line is much narrower than the column (a list of names, a title
    /// page's lines) rather than one paragraph wrapped.</summary>
    private static bool LinesOfTheirOwn(PageAnalysisState pa, List<Line> lines)
    {
        if (lines.Count < 2 || lines.Any(l => l.Frags.Count == 0)) return false;
        if (LayoutOf(pa, lines) is not { Align: { } align }
            || (align != LS.AttributeName.TextAlign_End && align != LS.AttributeName.TextAlign_Center)) return false;
        var (left, right) = ColumnBounds(pa, lines[0]);
        return right - left > 0 && lines.All(l => Width(l) < ShortLineShare * (right - left));
    }

    /// <summary>Whether the column a line stands in is justified: most of its body lines run
    /// from its left edge to its right. A line ending a sentence says nothing: a paragraph's last line ends where its
    /// text does in any column. Nor does a line set in from the column's edge (a list's item, an entry): it tells how
    /// the list is set, not the column's paragraphs.</summary>
    private static bool IsJustifiedColumn(PageAnalysisState pa, Line line)
    {
        if (pa.justifiedColumns.TryGetValue(line.ColumnRight, out var known)) return known;
        var (left, right) = ColumnBounds(pa, line);
        var tol = Math.Max(EdgeToleranceFloor, EdgeToleranceEms * pa.bodySize);
#pragma warning disable S1244 // both sides copy one stored value - exact equality is the grouping
        var column = pa.lines.Where(l => l.Running == 0 && l.Frags.Count > 0 && l.ColumnRight == line.ColumnRight).OrderByDescending(l => l.Y).ToList();
#pragma warning restore S1244
        // A line ending a sentence under which a paragraph starts (a gap, an indent, or nothing) is a paragraph's last
        // line, set short however the column is set: no evidence. One the text goes on under at its pitch is a line like
        // any other - short of the edge, it tells the column is ragged.
        bool EndsItsParagraph(Line l)
        {
            var text = string.Concat(l.Frags.Select(f => f.Text)).TrimEnd();
            if (text.Length == 0 || ".!?:".IndexOf(text[^1]) < 0) return false;
            var under = column.FirstOrDefault(o => o.Y < l.Y);
            return under is null || l.Y - under.Y > pa.pitch * ParagraphGapFactor || under.MinX - left > IndentStep;
        }
        var body = column.Where(l => Math.Abs(l.Size - pa.bodySize) <= 0.5 && l.MinX - left <= tol
                                     && !pa.tables.Any(t => InRegion(l, t.region)) && !EndsItsParagraph(l)).ToList();
        var hang = Math.Max(tol, HangingEms * pa.bodySize);
        // A line running from the column's left edge to its right (its punctuation perhaps hanging past it) is the
        // evidence; a line set flush right on its own says nothing about the column.
        var full = body.Count(l => right - l.Frags[^1].R <= hang && l.MinX - left <= tol);
        var justified = full >= JustifiedColumnMinLines && full >= JustifiedColumnShare * body.Count;
        pa.justifiedColumns[line.ColumnRight] = justified;
        return justified;
    }

    /// <summary>An entry of a table of contents runs from where its number starts to the page it names, at the column's
    /// edge: it is set from its start, as far in as its level puts it - never centred or flush right, whatever its ends.</summary>
    private static ParagraphLayout? TocLayout(PageAnalysisState pa, Line line)
    {
        if (line.Frags.Count == 0) return null;
        var (left, _) = ColumnBounds(pa, line);
        var indent = line.Frags[0].X - left;
        return indent > Math.Max(EdgeToleranceFloor, EdgeToleranceEms * line.Size) ? new ParagraphLayout(null, indent, 0) : null;
    }

    private static void Emit(PageAnalysisState pa, Block b, List<Line>? lines)
    {
        double before = 0;
        if (lines is not null && b.Kind is BlockKind.Paragraph or BlockKind.Heading)
        {
            b.Layout = b.Toc ? TocLayout(pa, lines[0]) : LayoutOf(pa, lines);
            before = SpaceBefore(pa, lines);
        }
        else if (lines is not null && b.Kind == BlockKind.List)
        {
            before = SpaceBefore(pa, lines);
        }
        else if (b.Kind == BlockKind.Table)
        {
            var region = pa.tables[b.TableIndex].region;
            before = SpaceAbove(pa, region.URY, pa.bodySize,
                l => l.Frags.Count > 0 && l.MinX < region.URX && l.Frags[^1].R > region.LLX,
                r => r.URX > region.LLX && r.LLX < region.URX);
        }
        if (before > 0) b.Layout = (b.Layout ?? new ParagraphLayout(null, 0, 0)) with { SpaceBefore = before };
        pa.result.Add(b);
        pa.blockLines.Add(lines);
    }

    private static void FlushParagraph(PageAnalysisState pa)
    {
        if (pa.paraLines is not { Count: > 0 } lines) return;
        pa.paraLines = null;
        // Lines of their own keep the alignment the block showed: one name alone says nothing
        // about where the list is set.
        var own = LinesOfTheirOwn(pa, lines);
        var align = own ? LayoutOf(pa, lines)?.Align : null;
        foreach (var block in own ? lines.Select(l => new List<Line> { l }) : [lines])
        {
            var id = pa.run.NextBlockId++;
            foreach (var l in block) l.BlockId = id;
            Emit(pa, new Block { Id = id, Kind = BlockKind.Paragraph, Y = block[^1].Y, SortTop = block[0].Y + block[0].Size, Lines = block }, block);
            if (align is null) continue;
            var emitted = pa.result[^1];
            emitted.Layout = (emitted.Layout ?? new ParagraphLayout(null, 0, 0)) with { Align = align, StartIndent = 0, TextIndent = 0 };
            pa.result[^1] = emitted;
        }
    }

    /// <summary>Closes the open list. Numbered items whose later lines start where their numbers do are no list
    /// but paragraphs opening with a number (a form's line numbers before their run-in titles): each is a
    /// paragraph, the last the open one, which the text after it may go on (<paramref name="goesOn"/>).</summary>
    private static void FlushList(PageAnalysisState pa, bool goesOn = false)
    {
        if (pa.listItems is { Count: > 0 } numbered && pa.paraLines is null && numbered.Any(i => i.Lines.Count > 1)
            && numbered.All(i => NumberLabelled(i.Lines[0])) && numbered.Where(i => i.Lines.Count > 1).All(NumberedParagraph))
        {
            pa.listItems = null;
            pa.item = null;
            for (var i = 0; i < numbered.Count; i++)
            {
                pa.paraLines = numbered[i].Lines;
                if (!goesOn || i < numbered.Count - 1) FlushParagraph(pa);
            }
            return;
        }
        if (pa.listItems is not { Count: > 0 } items) { pa.listItems = null; pa.item = null; return; }
        var id = pa.run.NextBlockId++;
        for (var i = 0; i < items.Count; i++)
            foreach (var l in items[i].Lines) { l.BlockId = id; l.Item = i; }
        var first = items[0].Lines[0];
        var last = items[^1].Lines[^1];
        Emit(pa, new Block { Id = id, Kind = BlockKind.List, Items = items, Y = last.Y, SortTop = first.Y + first.Size },
            items.SelectMany(i => i.Lines).ToList());
        pa.listItems = null;
        pa.item = null;
    }

    /// <summary>Whether a line opening a list item is labelled with a number or a letter, not a bullet.</summary>
    private static bool NumberLabelled(Line line)
        => line.Frags.Count > 0 && char.IsLetterOrDigit(line.Frags[0].Text.TrimStart().FirstOrDefault());

    /// <summary>Whether a list's item is a paragraph opening with a number: its label is a number or a letter
    /// (no bullet), and its lines after the first start where the label does, not where its text does.</summary>
    private static bool NumberedParagraph(ListItem item)
    {
        if (!NumberLabelled(item.Lines[0])) return false;
        return item.BodyX - item.LabelX > AlignTolerance
               && item.Lines.Skip(1).All(l => Math.Abs(l.MinX - item.LabelX) <= AlignTolerance);
    }

    /// <summary>Where a list item's body text starts when the line opens a list item (its first
    /// fragment is a label, or begins with one); null for any other line.</summary>
    private static double? ListBodyX(Line line)
    {
        if (line.Frags.Count == 0) return null;
        var first = line.Frags[0];
        // A line holding its bullet again further along is entries set across it in columns, no list item (a number
        // again at a line's end is the entry's line number).
        if (SafeRegex.IsMatch(LabelOnly, first.Text) && !first.Text.Any(char.IsLetterOrDigit)
            && line.Frags.Skip(1).Any(f => f.Text.Trim() == first.Text.Trim())) return null;
        if (SafeRegex.IsMatch(LabelOnly, first.Text) && line.Frags.Count >= 2 && line.Frags[1].X >= first.R - 1)
        {
            // (a note's number raised after the label - "a.6" - is no text of the item: its body starts after the mark)
            foreach (var f in line.Frags.Skip(1))
                if (!RaisedNoteMark(line, f)) return f.X;
            return line.Frags[1].X;
        }
        var lead = SafeRegex.Match(LabelLead, first.Text);
        if (lead.Success && first.Text.Length > 0)
        {
            // The label and its text share one fragment: estimate the body start by the share
            // of characters before the text.
            var labelChars = lead.Length - 1;
            return first.X + (first.R - first.X) * labelChars / first.Text.Length;
        }
        // A label shown a piece at a time - its number, then its stop, each placed on its own - is read whole: the pieces
        // that follow one another without a space's room, as far as a label goes.
        var (pieces, label) = (1, first.Text);
        // (of one size on one line: a page's number set small before an entry's is no part of its label)
        while (pieces < line.Frags.Count && line.Frags[pieces].X - line.Frags[pieces - 1].R <= LabelPieceEms * line.Size
               && Math.Abs(line.Frags[pieces].Size - first.Size) <= SameSizeTolerance && Math.Abs(line.Frags[pieces].Base - first.Base) <= SameSizeTolerance
               && SafeRegex.IsMatch(LabelStart, label + line.Frags[pieces].Text))
            label += line.Frags[pieces++].Text;
        // (what follows the label stands a space off it: a number going on after the stop - "2.6" - is no label)
        if (pieces > 1 && pieces < line.Frags.Count && SafeRegex.IsMatch(LabelOnly, label) && line.Frags[pieces].X - line.Frags[pieces - 1].R > LabelPieceEms * line.Size)
            return line.Frags[pieces].X;
        return null;
    }

    /// <summary>The usual distance between consecutive body-size lines (their median, capped
    /// so a page of one-line paragraphs still shows its gaps).</summary>
    private static double TypicalPitch(List<Line> lines, double bodySize)
    {
        if (bodySize <= 0) return 12;
        var diffs = new List<double>();
        for (var i = 1; i < lines.Count; i++)
        {
            if (Math.Abs(lines[i].Size - bodySize) > 0.5 || Math.Abs(lines[i - 1].Size - bodySize) > 0.5) continue;
            var d = lines[i - 1].Y - lines[i].Y;
            if (d > 0 && d < 2.5 * bodySize) diffs.Add(d);
        }
        var cap = MaxPitchFactor * bodySize;
        if (diffs.Count == 0) return cap;
        diffs.Sort();
        return Math.Min(diffs[diffs.Count / 2], cap);
    }

    /// <summary>A text table's row edges, bottom to top: below the last row, between rows, above the first. A row whose
    /// label wraps runs from its first line down to its last: the edges beside it stand midway to those, not to the
    /// middle of the row.</summary>
    private static List<double> RowEdges(List<Line> lines, int from, int to, double size)
    {
        static double First(Line l) => double.IsNaN(l.FirstBaseline) ? l.Baseline : l.FirstBaseline;
        static double Last(Line l) => double.IsNaN(l.LastBaseline) ? l.Baseline : l.LastBaseline;
        var rowY = new List<double> { Last(lines[to - 1]) - size };
        for (var r = to - 1; r > from; r--)
            rowY.Add((First(lines[r]) + Last(lines[r - 1])) / 2 + 0.3 * size);
        rowY.Add(TopEdge(lines, from, First(lines[from]) + size));
        return rowY;
    }

    /// <summary>The bottom of a line's last line and of its first: a row joined of the lines its cells wrap over (see
    /// <see cref="JoinWrappedLabels"/>) stands midway between them, its last line under it and its first over it.</summary>
    private static double LastLineY(Line line) => double.IsNaN(line.LastBaseline) ? line.Y : line.Y - (line.Baseline - line.LastBaseline);

    private static double FirstLineY(Line line) => double.IsNaN(line.FirstBaseline) ? line.Y : line.Y + (line.FirstBaseline - line.Baseline);

    // A line stands in a region whose edge its foot is this near (points).
    private const double RegionSlack = 2.0;

    private static bool InRegion(Line line, Aspose.Pdf.Rectangle region) =>
        line.Y >= region.LLY - RegionSlack && line.Y <= region.URY + RegionSlack
        && line.MinX <= region.URX && (line.Frags.Count == 0 || line.Frags[^1].R >= region.LLX);

    // A page gutter: an x-stretch at most this share of the page's lines cross, with text left of it
    // on at least GutterBothSides of them and right of it on as many.
    private const double GutterCrossShare = 0.05;
    private const double GutterBothSides = 0.3;
    // ... and lines with text on one side of it outnumber those with text on both this many times.
    private const double OneSidedFactor = 2.0;
    // A gutter is shown by at least this many lines (a table's title and a page footer show none).
    private const int MinGutterLines = 8;
    // ... and at least this share of the lines beyond it start within this many points of its end.
    private const double AlignedStartShare = 0.6;
    private const double ColumnMarginTolerance = 2.5;
    // A column of cells starting within this many points of a gutter's end is the page's next column of text.
    private const double ColumnStartTolerance = 6.0;
    // The column before a gutter is filled: its typical line reaches this share of the way to the gutter
    // (ragged prose does; a glossary's terms, even long ones, fall short).
    private const double ColumnFill = 0.9;

    /// <summary>The page's gutters between columns of text: x-stretches at least
    /// <see cref="MinGutter"/> wide that almost no line crosses while many lines have text on either side
    /// of it. Two page columns side by side are no table, though their lines line up.</summary>
    private static List<(double L, double R)> PageGutters(List<Line> lines)
    {
        var rows = lines.Select(l => l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).Select(f => (L: f.X, f.R)).ToList())
            .Where(r => r.Count > 0).ToList();
        var gutters = new List<(double L, double R)>();
        if (rows.Count < MinGutterLines) return gutters;
        var left = rows.Min(r => r.Min(f => f.L));
        var right = rows.Max(r => r.Max(f => f.R));
        // A row has text before x when its leftmost fragment ends by x, and after x when its
        // rightmost one starts at x or beyond; the scan below visits every x across the page.
        var rowSpans = rows.Select(r => (Spans: r.ToArray(), MinR: r.Min(f => f.R), MaxL: r.Max(f => f.L))).ToArray();
        double? start = null;
        for (var x = left; x <= right + 1; x += 1)
        {
            int crossed = 0, before = 0, after = 0, both = 0;
            foreach (var (spans, minR, maxL) in rowSpans)
            {
                var hasBefore = minR <= x;
                var hasAfter = maxL >= x;
                if (hasBefore) before++;
                if (hasAfter) after++;
                if (hasBefore && hasAfter) both++;
                foreach (var f in spans)
                    if (f.L < x && f.R > x) { crossed++; break; }
            }
            // Two page columns rarely share a baseline: most of their lines stand on one side only.
            // A table's rows have text on both sides of its gaps.
            var open = x <= right && crossed <= GutterCrossShare * rows.Count
                       && Math.Min(before, after) >= GutterBothSides * rows.Count
                       && before + after - 2 * both >= OneSidedFactor * both;
            if (open) start ??= x;
            else if (start is { } s)
            {
                // A column of text beyond it starts at one margin, where the gutter ends (right-aligned
                // figures of a table start anywhere).
                var starts = rows.Select(r => r.Where(f => f.L >= s).Select(f => f.L).DefaultIfEmpty(double.NaN).Min())
                    .Where(v => !double.IsNaN(v)).ToList();
                var aligned = starts.Count(v => Math.Abs(v - x) <= ColumnMarginTolerance);
                // ... and the column before it is filled: its lines typically run up to the gutter (a
                // glossary's terms leave most of their column empty beside their definitions).
                var ends = rows.Select(r => r.Where(f => f.R <= s).Select(f => f.R).DefaultIfEmpty(double.NaN).Max())
                    .Where(v => !double.IsNaN(v)).OrderBy(v => v).ToList();
                var filled = ends.Count > 0 && (ends[ends.Count / 2] - left) >= ColumnFill * (s - left);
                if (x - s >= MinGutter && aligned >= AlignedStartShare * starts.Count && filled) gutters.Add((s, x));
                start = null;
            }
        }
        return gutters;
    }

    /// <summary>Tables without ruling lines: two or more consecutive lines that each split into
    /// the same number (two or more) of widely spaced cells, whose columns do not overlap. Over
    /// such rows, lines of fewer cells whose gaps fall on the table's column edges are its header
    /// rows with cells over several columns (each with its cells merged so); lines that had made
    /// a table of their own join the table under them.</summary>
    private static List<((Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) Table, (int Row, int Col)[,]? Cells)> DetectTextTables(
        List<Line> lines, List<(double y, double x, double w, double h, int op)> figures)
    {
        var tables = new List<((Aspose.Pdf.Rectangle, int, int, List<double>, List<double>), (int, int)[,]?)>();
        var span = new List<(int First, int Last)>(); // the lines each table takes
        lines = JoinWrappedLabels(lines);
        var cells = lines.Select(Cells).ToList();
        // (a row whose cell is drawn in two pieces a word space apart reads one cell more than the rows beside it)
        for (var r = 0; r < cells.Count; r++)
            cells[r] = WordSpaceJoined(lines[r], cells[r], r >= 2 ? [cells[r - 1], cells[r - 2]] : [], r + 2 < cells.Count ? [cells[r + 1], cells[r + 2]] : []);
        var i = 0;
        while (i < lines.Count)
        {
            // (a line opening with a raised note number - a footnote's - is a note's line, no row)
            var n = OpensWithRaisedMark(lines[i]) ? 1 : cells[i].Count;
            var j = i + 1;
            if (n >= 2 && ListBodyX(lines[i]) is null)
                // (a numbered heading and a row of two cells split alike: neither goes on as the other's rows)
                while (j < lines.Count && cells[j].Count == n && ListBodyX(lines[j]) is null && !OpensWithRaisedMark(lines[j])
                       && (n > 2 || NumberedHeadings(lines, j, j + 1) == NumberedHeadings(lines, i, i + 1))
                       && (RowGap(lines, j) < ParagraphPitchFactor * Math.Max(lines[j].Size, lines[j - 1].Size) || EvenGridRow(lines, cells, i, j)))
                    j++;
            if (n >= 2 && j - i >= 2 && !NumberedHeadings(lines, i, j) && !NumberedClauses(lines, cells, i, j) && !ClauseOverOtherLines(lines, cells, i, j) && !EquationsEach(lines, cells, i, j) && !JustifiedLines(lines, cells, i, j)
                && !SetAfterTheirCodes(lines, cells, i, j)
                && TextTable(lines, cells, i, j, figures) is { } found)
            {
                (Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) table = found;
                // Section labels over the rows and between their groups ("New car loans") are rows of the table.
                var (first, last) = LabelledRows(lines, cells, i, j, table.colX, span.Count > 0 ? span[^1].Last + 1 : 0);
                if (first < i || last > j)
                {
                    table = RowsOf(table, lines, cells, first, last);
                    (i, j) = (first, last);
                }
                // Rows of fewer cells between the table's full rows and under them - a second line of some of a row's
                // columns - are its rows.
                if (ShortRows(lines, cells, i, j, table.cols) is var end && end > j)
                {
                    // (a column's edge is set between the widest of its cells and the next column's start)
                    var edges = new List<double>(table.colX);
                    for (var c = 0; c < table.cols - 1; c++)
                        edges[c + 1] = (Enumerable.Range(i, end - i).SelectMany(r => cells[r]).Where(cell => cell.X < edges[c + 1] - AlignTolerance).Max(cell => cell.R)
                                        + Enumerable.Range(i, j - i).Where(r => cells[r].Count == table.cols).Min(r => cells[r][c + 1].X)) / 2;
                    // (the rows are taken with these edges: a short row's first cell is not the first column's)
                    var grown = RowsOf((table.region, table.rows, table.cols, edges, table.rowY), lines, cells, i, end);
                    table = (grown.region, grown.rows, grown.cols, edges, grown.rowY);
                    j = end;
                }
                var lead = LeadingSpanRows(lines, cells, i, table.colX);
                // The lines of the table before: all of them join, or none.
                if (lead > 0 && span.Count > 0 && i - lead <= span[^1].Last)
                {
                    if (i - lead <= span[^1].First) { tables.RemoveAt(tables.Count - 1); span.RemoveAt(span.Count - 1); }
                    else lead = i - span[^1].Last - 1;
                }
                if (lead > 0)
                {
                    table = RowsOver(table, lines, i - lead, i);
                    tables.Add((table, SpanCells(table, cells, i - lead, lead)));
                }
                else tables.Add((table, null));
                span.Add((i - lead, j - 1));
            }
            // (rows that leave columns empty, where the lines make no table of rows split alike)
            else if (RaggedTextTable(lines, cells, i, figures) is { } ragged && (span.Count == 0 || i > span[^1].Last))
            {
                tables.Add((ragged.Table, null));
                span.Add((i, ragged.End - 1));
                i = ragged.End;
                continue;
            }
            i = n >= 2 && j - i >= 2 ? j : i + 1;
        }
        return tables;
    }

    /// <summary>Whether the lines <paramref name="from"/> to <paramref name="to"/>, split alike, are entries of a
    /// list set after their codes: the title starts one fixed space after its code ends - the code's own words a
    /// narrower space apart ("CC/T 362", "DD/TT 48KM.516") - and a line right over them or under them, starting where
    /// they start and its title the same space after its code, starts the title elsewhere (a longer code moves its
    /// title on). Titles under one another by their codes' equal lengths are no column: the list's lines are lines of
    /// text, each as the next.</summary>
    private static bool SetAfterTheirCodes(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to)
    {
        if (cells[from].Count < 2) return false;
        // (the space before the title: the widest of the first line's, the code's words closer than that)
        var space = Enumerable.Range(1, cells[from].Count - 1).Max(k => cells[from][k].X - cells[from][k - 1].R);
        // Where the title of line r starts: after the first space as wide as that; null where the line has none.
        double? Title(int r)
        {
            if (r < 0 || r >= lines.Count || cells[r].Count < 2 || Math.Abs(cells[r][0].X - cells[from][0].X) > AlignTolerance) return null;
            for (var k = 1; k < cells[r].Count; k++)
            {
                var gap = cells[r][k].X - cells[r][k - 1].R;
                if (Math.Abs(gap - space) <= TouchTolerance) return cells[r][k].X;
                if (gap > space) return null;
            }
            return null;
        }
        if (Title(from) is not { } title) return false;
        bool Beside(int r, int row) => Title(r) is { } other && Math.Abs(other - title) > AlignTolerance
                                       && RowGap(lines, row) < ParagraphPitchFactor * Math.Max(lines[row].Size, lines[row - 1].Size);
        return Enumerable.Range(from, to - from).All(r => Title(r) is not null) && (Beside(from - 1, from) || Beside(to, to));
    }

    /// <summary>The cells of <paramref name="line"/> with its last cell drawn in two pieces made one again: a line one
    /// cell longer than the line over or under it, its last gap no wider than a word space and the words after it running
    /// on in lower case ("small locks gate keeper's" and "notebook"), the gap before that cell a column's gutter, and whose
    /// cells, those two pieces joined, start where the cells of the two lines over it or of the two under it do (rows of
    /// a table already) - otherwise its cells as they are.</summary>
    private static List<(double X, double R)> WordSpaceJoined(Line line, List<(double X, double R)> row,
        List<List<(double X, double R)>> over, List<List<(double X, double R)>> under)
    {
        var k = row.Count - 1;
        if (k < 2 || row[k].X - row[k - 1].R > ThousandsGapEms * line.Size || row[k - 1].X - row[k - 2].R < GutterEms * line.Size
            || Enumerable.Range(1, k - 1).Any(g => row[g].X - row[g - 1].R <= ThousandsGapEms * line.Size)
            || line.Frags.FirstOrDefault(f => f.X >= row[k].X - AlignTolerance).Text?.TrimStart() is not { Length: > 0 } words
            || !char.IsLower(words[0]))
            return row;
        var joined = row.Take(k - 1).Append((row[k - 1].X, row[k].R)).ToList();
        bool Columns(List<(double X, double R)> beside) => beside.Count == joined.Count
                                                           && joined.Select((c, m) => Math.Abs(c.X - beside[m].X) <= AlignTolerance).All(b => b);
        bool Rows(List<List<(double X, double R)>> beside) => beside.Count == 2 && beside.All(Columns);
        return Rows(over) || Rows(under) ? joined : row;
    }

    /// <summary>Whether the lines <paramref name="from"/> to <paramref name="to"/> are lines of a justified paragraph,
    /// their words set apart to fill a narrow column - text between two pictures, a few words to the line: each runs from
    /// the column's one edge to its other, as the line over them and the one under them do, at a paragraph's pitch, and
    /// those two lines each have a word standing in a gap the lines between them share, whose own words start at no common
    /// places. A table's rows stand between no such lines, and its cells start where its columns do.</summary>
    private static bool JustifiedLines(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to)
    {
        if (from == 0 || to >= lines.Count) return false;
        var (left, right) = (cells[from][0].X, cells[from][^1].R);
        if (!Enumerable.Range(from - 1, to - from + 2).All(row => cells[row].Count > 0 && Math.Abs(cells[row][0].X - left) <= AlignTolerance
                                                                  && Math.Abs(cells[row][^1].R - right) <= AlignTolerance)
            || !Enumerable.Range(from, to - from + 1).All(row => RowGap(lines, row) < ParagraphPitchFactor * Math.Max(lines[row].Size, lines[row - 1].Size)))
            return false;
        // (a table's cells start where its columns do, row under row - one column of them is enough to tell it, its
        // numbers set to their right starting unevenly beside it: words set apart start anywhere, every one of them)
        var n = cells[from].Count;
        // (the last word of a line ends at the column's edge, so two of one length start together: it tells only where
        // a line has no other word after its first)
        if (!Enumerable.Range(1, Math.Max(1, n - 2)).All(k => Enumerable.Range(from, to - from).Max(row => cells[row][k].X) - Enumerable.Range(from, to - from).Min(row => cells[row][k].X) > AlignTolerance))
            return false;
        // The gaps every one of the lines leaves: each gap of the first, as far as the others keep it clear.
        var gaps = Enumerable.Range(1, cells[from].Count - 1).Select(k => (L: cells[from][k - 1].R, R: cells[from][k].X)).ToList();
        for (var row = from + 1; row < to; row++)
            gaps = gaps.SelectMany(g => Enumerable.Range(1, cells[row].Count - 1).Select(k => (L: Math.Max(g.L, cells[row][k - 1].R), R: Math.Min(g.R, cells[row][k].X))))
                .Where(g => g.R - g.L > AlignTolerance).ToList();
        bool Crosses(int row, (double L, double R) gap) => cells[row].Any(c => c.X < gap.R - AlignTolerance && c.R > gap.L + AlignTolerance);
        return gaps.Any(g => Crosses(from - 1, g)) && gaps.Any(g => Crosses(to, g));
    }

    /// <summary>Where the table of the rows <paramref name="from"/> to <paramref name="to"/> ends once the rows of fewer
    /// cells under them are read with it: lines following on at a row's pitch, each either a full row or a short one -
    /// two cells or more - every cell starting where a column of the table starts and ending before the next column's
    /// start, no two in one column. Short rows are the table's where a full row follows them - they stand between its
    /// rows - and after its last full row where they fill the columns such rows filled; <paramref name="to"/> where no
    /// short row stands between full ones.</summary>
    private static int ShortRows(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to, int n)
    {
        // (the table's section labels, lines of one cell, say nothing of where its columns start)
        var starts = Enumerable.Range(0, n).Select(c => Enumerable.Range(from, to - from).Where(r => cells[r].Count == n).Min(r => cells[r][c].X)).ToList();
        var end = to;
        var (between, pending) = (new HashSet<string>(), new List<string>());
        for (var r = to; r < lines.Count; r++)
        {
            var c = cells[r];
            if (c.Count < 2 || c.Count > n || ListBodyX(lines[r]) is not null || OpensWithRaisedMark(lines[r])
                || RowGap(lines, r) >= ParagraphPitchFactor * Math.Max(lines[r].Size, lines[r - 1].Size)) break;
            var columns = c.Select(cell => starts.FindIndex(x => Math.Abs(x - cell.X) <= AlignTolerance)).ToList();
            if (columns.Any(k => k < 0) || columns.Distinct().Count() != c.Count
                || Enumerable.Range(0, c.Count).Any(k => columns[k] < n - 1 && c[k].R >= starts[columns[k] + 1] - AlignTolerance)) break;
            if (c.Count < n)
            {
                pending.Add(string.Join(",", columns));
                // (after the last full row: the columns short rows between the full ones filled)
                if (between.Contains(pending[^1]) && pending.All(between.Contains)) end = r + 1;
                continue;
            }
            if (pending.Count == 0 && between.Count == 0) break; // (full rows alone are the caller's)
            between.UnionWith(pending);
            pending.Clear();
            end = r + 1;
        }
        return between.Count > 0 ? end : to;
    }

    // Rows of an even grid stand one distance apart, give or take this share of their size.
    private const double EvenPitchTolerance = 0.1;
    // ... and within this many line sizes of each other (labels in a diagram's boxes line up further apart).
    private const double GridPitchFactor = 4.0;

    /// <summary>The distance from the line over <paramref name="row"/> down to it: from the last line of the one to the
    /// first line of the other.</summary>
    private static double RowGap(List<Line> lines, int row) => LastLineY(lines[row - 1]) - FirstLineY(lines[row]);

    /// <summary>Whether the line <paramref name="row"/>, standing further under the line over it than a paragraph's lines
    /// do, is the next row of an even grid: it stands within a grid's pitch, every cell of it starts where the cell over it starts, and a third line of as
    /// many cells - the one before the two (no earlier than <paramref name="first"/>) or the one after - stands the same
    /// distance away with its cells starting there too. Rows set far apart at one pitch, column under column, are a
    /// table's; two lines far apart that merely split alike are not.</summary>
    private static bool EvenGridRow(List<Line> lines, List<List<(double X, double R)>> cells, int first, int row)
    {
        bool Under(int r) => r - 1 >= first && r < lines.Count && cells[r].Count == cells[r - 1].Count
                             && ListBodyX(lines[r]) is null && !OpensWithRaisedMark(lines[r])
                             && Enumerable.Range(0, cells[r].Count).All(c => Math.Abs(cells[r][c].X - cells[r - 1][c].X) <= AlignTolerance);
        bool SamePitch(int r) => Under(r) && Math.Abs(RowGap(lines, r) - RowGap(lines, row)) <= EvenPitchTolerance * lines[row].Size;
        return RowGap(lines, row) < GridPitchFactor * Math.Max(lines[row].Size, lines[row - 1].Size)
               && Under(row) && (SamePitch(row - 1) || SamePitch(row + 1));
    }

    // A note's number opening its line is raised over the line's baseline by at least this share of the line's size, and
    // set smaller than the line's text by at least this much (points).
    private const double NoteMarkRiseEms = 0.2;
    private const double NoteMarkSizeStep = 0.5;

    /// <summary>Whether a line opens with a raised mark: its first text a number, set smaller than the line and raised
    /// over its baseline - a footnote's number before its text.</summary>
    private static bool OpensWithRaisedMark(Line line)
        => line.Frags.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f.Text)) is { } first && RaisedNoteMark(line, first);

    /// <summary>Whether <paramref name="f"/> is a note's number raised over <paramref name="line"/>: digits, set smaller
    /// than the line and raised over its baseline.</summary>
    private static bool RaisedNoteMark(Line line, (double X, double R, string Text, double Y, double Base, double Size, string? Font) f)
        => f.Text.Trim().Length > 0 && f.Text.Trim().All(char.IsDigit)
           && f.Size <= line.Size - NoteMarkSizeStep && f.Base >= line.Baseline + NoteMarkRiseEms * line.Size;

    // A section's number: "4", "4.1", "4.2.1.".
    private static readonly System.Text.RegularExpressions.Regex SectionNumber = new(@"^\d{1,2}(\.\d{1,2})*\.?$",
        System.Text.RegularExpressions.RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>Whether lines that split into cells alike are numbered headings, no table's rows: each set in bold or in
    /// italics throughout, opening with a section's number ("4  Definitions" over "4.1  Definitions and Abbreviations",
    /// "5.2.1  Authenticated Encryption Function" over "5.2.1.1  Input Data").</summary>
    private static bool NumberedHeadings(List<Line> lines, int from, int to)
        => Enumerable.Range(from, to - from).All(r => lines[r].Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList() is { Count: > 0 } frags
                                                      && (frags.All(f => IsBold(f.Font)) || frags.All(f => IsItalic(f.Font)))
                                                      && SafeRegex.IsMatch(SectionNumber, frags[0].Text.Trim()));

    /// <summary>Whether lines that split into two cells alike are numbered clauses, no table's rows: each opens with a
    /// section's number, its text after it, and one at least is numbered in parts ("4.1.2  The covers are sewn evenly"
    /// under "4.1.1  The parts meet the drawings") - clauses of a standard, a line each, read on as paragraphs.</summary>
    private static bool NumberedClauses(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to)
    {
        var numbers = Enumerable.Range(from, to - from).Select(r => cells[r].Count == 2 ? ClauseNumber(lines[r]) : null).ToList();
        return numbers.All(number => number is not null) && numbers.Any(InParts);
    }

    /// <summary>Whether lines that split into two cells alike open with a clause numbered in parts and go on with a line
    /// that is none: a heading ("4.4.13.1  Criteria") over its paragraph's first line, whose first word stands a little
    /// off the figures after it, or a clause over the title of the article after it - text read on, no table's rows.</summary>
    private static bool ClauseOverOtherLines(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to)
        => cells[from].Count == 2 && InParts(ClauseNumber(lines[from])) && Enumerable.Range(from + 1, to - from - 1).Any(r => !InParts(ClauseNumber(lines[r])));

    /// <summary>Whether lines that split into two cells alike are an equation each, no table's rows: every line's second
    /// piece opens with the equals sign, set a little off the symbol it gives the value of, or follows it ("W2  = 980N"
    /// over "W3  = 98N", "W2 =  980N": the key beside a plot).</summary>
    private static bool EquationsEach(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to)
        => Enumerable.Range(from, to - from).All(r => cells[r].Count == 2 && lines[r].Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList() is var pieces
            && pieces.FindIndex(f => Math.Abs(f.X - cells[r][1].X) <= TouchTolerance) is > 0 and var second
            && (pieces[second].Text.TrimStart().StartsWith('=') || pieces[second - 1].Text.TrimEnd().EndsWith('=')));

    /// <summary>The section's number a line opens with, its text set apart after it and opening with a letter (figures
    /// beside a number with a full stop are a chart's axis or a table's amounts); null for any other line.</summary>
    private static string? ClauseNumber(Line line)
        => line.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).Take(2).Select(f => f.Text.Trim()).ToList() is [var number, var text]
           && SafeRegex.IsMatch(SectionNumber, number) && char.IsLetter(text[0]) ? number : null;

    /// <summary>Whether a section's number is one in parts ("4.1", "4.2.1."), which no count or amount set alone is.</summary>
    private static bool InParts(string? number) => number is not null && number.TrimEnd('.').Contains('.');

    private static bool IsItalic(string? font) =>
        font is not null && (font.IndexOf("Italic", StringComparison.OrdinalIgnoreCase) >= 0
                             || font.IndexOf("Oblique", StringComparison.OrdinalIgnoreCase) >= 0);

    /// <summary>How many lines over <paramref name="from"/> are header rows of the table starting
    /// there: each within a line's pitch of the next, of two or more cells but fewer than the
    /// table's columns, within its width, every gap between its cells on one of its column edges,
    /// and reading as a header - set in bold, or text rather than figures (a row of figures with
    /// empty cells is a data row of the table before).</summary>
    private static int LeadingSpanRows(List<Line> lines, List<List<(double X, double R)>> cells, int from, List<double> colX)
    {
        var n = colX.Count - 1;
        var lead = 0;
        for (var r = from - 1; r >= 0 && lead < MaxHeaderRows; r--)
        {
            var c = cells[r];
            // A statistical table's headings stand a rule and a blank line over its first row:
            // up to this many pitches, where a paragraph's last line stands within two and a half.
            if (lines[r].Y - lines[r + 1].Y >= HeaderRowPitchFactor * Math.Max(lines[r].Size, lines[r + 1].Size)) break;
            if (c.Count < 2 || c.Count >= n || ListBodyX(lines[r]) is not null) break;
            // A title set larger than the table's text is no header row of it.
            if (lines[r].Size > HeaderSizeShare * lines[from].Size) break;
            if (c[0].X < colX[0] - AlignTolerance || c[^1].R > colX[^1] + AlignTolerance) break;
            // A heading set right over its figures may overhang its column's edge a little (tight columns).
            if (Enumerable.Range(0, c.Count - 1).Any(k => !colX.Skip(1).Take(n - 1).Any(x => x > c[k].R - AlignTolerance && x < c[k + 1].X + AlignTolerance))) break;
            var frags = lines[r].Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList();
            // A period - a year, a quarter, a month - heads a column as a word does.
            if (!frags.All(f => IsBold(f.Font))
                && frags.Count(f => SafeRegex.IsMatch(NumericCell, f.Text) && !SafeRegex.IsMatch(PeriodCell, f.Text.Trim())) >= HeaderNumericShare * frags.Count) break;
            lead++;
        }
        return lead;
    }

    // A table's heading rows stand at most this many line sizes over the row below them, set no
    // larger than this share of the table's text.
    private const double HeaderRowPitchFactor = 3.5;
    private const double HeaderSizeShare = 1.15;

    // A column heading naming a period: a year, a quarter, a half, a month, a fiscal year.
    private static readonly Regex PeriodCell = new(
        @"^(?:(?:19|20)\d\d[a-z]?|Q[1-4]|H[12]|FY\s?\d{2,4}|(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[a-z]*\.?(?:\s?(?:19|20)?\d\d)?)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);

    /// <summary>The table with the lines from <paramref name="newFrom"/> up to its first line added as rows over it.</summary>
    private static (Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) RowsOver(
        (Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) t, List<Line> lines, int newFrom, int oldFrom)
    {
        var size = lines[oldFrom].Size;
        var rowY = t.rowY.GetRange(0, t.rowY.Count - 1);
        for (var r = oldFrom; r > newFrom; r--)
            rowY.Add((lines[r].Baseline + lines[r - 1].Baseline) / 2 + 0.3 * size);
        rowY.Add(TopEdge(lines, newFrom, lines[newFrom].Baseline + size));
        var region = new Aspose.Pdf.Rectangle(t.region.LLX, t.region.LLY, t.region.URX, TopEdge(lines, newFrom, lines[newFrom].Y + size));
        return (region, t.rows + (oldFrom - newFrom), t.cols, t.colX, rowY);
    }

    /// <summary>A table's top edge: a line size over its first line, but no further than halfway
    /// to the line above it - a heading set one tight pitch over the table ("Assets" over
    /// "1 Bank credit ...") is no part of its first row.</summary>
    private static double TopEdge(List<Line> lines, int first, double wanted)
    {
        if (first == 0 || lines[first - 1].Y <= lines[first].Y) return wanted;
        return Math.Min(wanted, (lines[first - 1].Y + lines[first].Y) / 2);
    }

    /// <summary>The cells of a table whose first <paramref name="lead"/> rows have cells over
    /// several columns (<see cref="SpanRow"/>).</summary>
    private static (int Row, int Col)[,] SpanCells(
        (Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) t,
        List<List<(double X, double R)>> cells, int firstLine, int lead)
    {
        var map = SingleCells(t.rows, t.cols);
        for (var r = 0; r < lead; r++) SpanRow(map, t, r, cells[firstLine + r]);
        return map;
    }

    /// <summary>Whether a gap between a table's cells is a gutter the rows next to it keep clear: going out from
    /// the table's rows, row by row, at least <see cref="MinColumnRows"/> rows leave a channel through the gap at
    /// least <see cref="MinGutter"/> wide (narrowing as they come) with no text across it, their text beyond it a
    /// line of prose starting where the cells beyond the gap do - two columns of text side by side, not a table.</summary>
    // A gap in running text is at most this many of its size.
    private const double GutterWordGapEms = 1.0;
    // ... and a line of it runs at least this many of its size.
    private const double ProseRunEms = 8.0;
    // ... starting a paragraph's first line at most this many of its size further in.
    private const double GutterIndentEms = 2.0;

    private static bool GutterAround(List<Line> lines, int from, int to, double right, double left, bool lastGap)
    {
        var near = Enumerable.Range(1, lines.Count).SelectMany(d => new[] { from - d, to - 1 + d })
            .Where(r => r >= 0 && r < lines.Count && (r < from || r >= to));
        var (channelL, channelR) = (right, left);
        var rows = 0;
        // (a row over the table that fails says nothing of a paragraph going on under the last cell of the table's last row:
        // the lines right under it, one after another at a paragraph's line pitch, with nothing before the gap - they alone
        // go on showing the gutter;
        // under a cell with more cells beyond it they are that cell's lines)
        var (endedOver, running) = (false, lastGap);
        foreach (var r in near)
        {
            if (r < from && endedOver) continue;
            var row = Row(r);
            if (r >= to) running = running && row is { Clear: true, Alone: true } && r == to + rows
                                   && RowGap(lines, r) < LinePitchEms * Math.Max(lines[r].Size, lines[r - 1].Size);
            if (row is not { } shown) continue;
            if (!shown.Clear || (endedOver && !running))
            {
                if (r >= to || endedOver || !running) return false;
                endedOver = true;
                continue;
            }
            if (++rows >= MinColumnRows) return true;
        }
        return false;

        (bool Clear, bool Alone)? Row(int r)
        {
            var frags = lines[r].Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList();
            if (frags.Count == 0) return null;
            // The row parts at its first gap a gutter wide past the table's cells before the gap: the column before may run
            // further right than those cells do (a heading of a few words beside the other column's prose).
            var ordered = frags.OrderBy(f => f.X).ToList();
            var at = Enumerable.Range(0, ordered.Count).FirstOrDefault(k => ordered[k].X > right
                && (k == 0 || (ordered[k - 1].R < left && ordered[k].X - ordered[k - 1].R >= MinGutter)), -1);
            // A row with nothing beyond the gap (a line of the column before, set on its own baseline) shows nothing.
            if (at < 0 && ordered[^1].R <= left) return null;
            if (at < 0) return (false, false);
            var run = ordered.Skip(at).ToList();
            var rest = ordered.Take(at).ToList();
            // The next column's text starts where the cells beyond the gap do, give or take an indent (a first line set in,
            // cells set in under a list's item), and is running text: no gap in it wider than a word's, as long as a line
            // of prose (a table's header row has its names apart, and a column's name is a word).
            var indent = ColumnStartTolerance + GutterIndentEms * lines[r].Size;
            if (Math.Abs(run[0].X - left) > indent) return (false, false);
            if (run.Zip(run.Skip(1), (a, b) => b.X - a.R).Any(gap => gap > GutterWordGapEms * lines[r].Size)
                || run[^1].R - run[0].X < ProseRunEms * lines[r].Size)
                return (false, false);
            var before = rest.Select(f => f.R).DefaultIfEmpty(double.MinValue).Max();
            (channelL, channelR) = (Math.Max(channelL, before), Math.Min(channelR, run[0].X));
            if (channelR - channelL < MinGutter) return (false, false);
            return (true, rest.Count == 0);
        }
    }

    private static (Aspose.Pdf.Rectangle, int, int, List<double>, List<double>)? TextTable(
        List<Line> lines, List<List<(double X, double R)>> cells, int from, int to,
        List<(double y, double x, double w, double h, int op)> figures)
    {
        var n = cells[from].Count;
        // The page's gutters, as the text around the rows shows them (a table's own gaps are none).
        var gutters = PageGutters(lines.Take(from).Concat(lines.Skip(to)).ToList());
        var colX = new List<double> { Enumerable.Range(from, to - from).Min(r => cells[r][0].X) - 1 };
        for (var c = 0; c < n - 1; c++)
        {
            var right = Enumerable.Range(from, to - from).Max(r => cells[r][c].R);
            var left = Enumerable.Range(from, to - from).Min(r => cells[r][c + 1].X);
            if (right >= left) return null; // columns overlap: not a table
            // The page's gutter between the cells, the next cells starting at its end where the
            // page's next column of text does: two columns of text, not a table (a table wider
            // than a column has a gap over the gutter too, its cells starting where they will).
            if (gutters.Any(g => (g.L + g.R) / 2 > right && (g.L + g.R) / 2 < left && Math.Abs(left - g.R) <= ColumnStartTolerance)) return null;
            // ... as the rows around the table show it where the page's columns share their baselines.
            if (GutterAround(lines, from, to, right, left, c == n - 2)) return null;
            // An image in the gap: text flowing around a floated figure, not two columns.
            var top = lines[from].Y + lines[from].Size;
            var bottom = lines[to - 1].Y;
            if (figures.Any(f => f.x < left && f.x + f.w > right && f.y < top && f.y + f.h > bottom)) return null;
            colX.Add((right + left) / 2);
        }
        if (IsProse(lines, cells, from, to, colX) || CentredTextColumns(lines, cells, from, to)
            || LabelColumn(lines, cells, from, to, n) || LeaderColumn(lines, cells, from, to, n)) return null;
        colX.Add(Enumerable.Range(from, to - from).Max(r => cells[r][n - 1].R) + 1);

        // Row edges, bottom to top: below the last row, between rows, above the first.
        var size = lines[from].Size;
        var rowY = RowEdges(lines, from, to, size);
        var region = new Aspose.Pdf.Rectangle(colX[0], LastLineY(lines[to - 1]) - 1, colX[^1], TopEdge(lines, from, lines[from].Y + size));
        return (region, to - from, n, colX, rowY);
    }

    // A section label stands at most this many rows over the rows it labels; rows of a table stand
    // within this many line sizes of each other (a paragraph's lines do too).
    private const int MaxLeadingLabels = 3;
    private const double ParagraphPitchFactor = 2.5;
    // A section label stands out at most this many of its size left of the first column.
    private const double LabelOutdentEms = 3.0;

    /// <summary>The lines a text table takes once its section labels are in: lines of one cell in its
    /// first column, over its rows (up to a few, each within a line's pitch of the next, none before
    /// <paramref name="floor"/>) and between groups of rows set in its columns (within a heading's pitch).
    /// Labels no rows follow close no group and stay out.</summary>
    private static (int First, int Last) LabelledRows(List<Line> lines, List<List<(double X, double R)>> cells,
        int from, int to, List<double> colX, int floor)
    {
        // A label may stand out left of the first column (the rows it labels are set in under it) and
        // reach as far as the second column's text.
        var secondLeft = Enumerable.Range(from, to - from).Min(r => cells[r][1].X);
        bool Label(int r) => cells[r].Count == 1 && ListBodyX(lines[r]) is null
                             && cells[r][0].X >= colX[0] - LabelOutdentEms * lines[r].Size && cells[r][0].R < secondLeft - AlignTolerance;
        bool Near(int above, int below, double pitches) =>
            lines[above].Y - lines[below].Y < pitches * Math.Max(lines[above].Size, lines[below].Size);
        bool InColumns(int r) => cells[r].Count == colX.Count - 1 && ListBodyX(lines[r]) is null
                                 && Enumerable.Range(0, cells[r].Count).All(c => cells[r][c].X >= colX[c] - (c == 0 ? LabelOutdentEms * lines[r].Size : AlignTolerance)
                                                                                 && cells[r][c].R <= (c == 0 ? secondLeft - AlignTolerance : colX[c + 1] + AlignTolerance));
        // Over the rows: labels (a few, each within a line's pitch of the next), and rows set in the table's
        // columns standing a group's gap over them (a total over its breakdown).
        var first = from;
        var labels = 0;
        while (first - 1 >= floor)
        {
            if (labels < MaxLeadingLabels && Label(first - 1) && Near(first - 1, first, ParagraphPitchFactor)) labels++;
            else if (!(InColumns(first - 1) && Near(first - 1, first, HeaderRowPitchFactor))) break;
            first--;
        }
        var last = to;
        while (true)
        {
            var k = last;
            while (k < lines.Count && Label(k) && Near(k - 1, k, HeaderRowPitchFactor)) k++;
            var m = k;
            while (m < lines.Count && InColumns(m) && Near(m - 1, m, HeaderRowPitchFactor)) m++;
            if (m == k) break;
            last = m;
        }
        return (first, last);
    }

    /// <summary>A text table laid over the lines <paramref name="from"/> to <paramref name="to"/>: a row per
    /// line, its columns kept but the first widened to hold every line's first cell (a label standing out).</summary>
    private static (Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) RowsOf(
        (Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) table,
        List<Line> lines, List<List<(double X, double R)>> cells, int from, int to)
    {
        var colX = new List<double>(table.colX);
        colX[0] = Math.Min(colX[0], Enumerable.Range(from, to - from).Min(r => cells[r][0].X) - 1);
        if (colX.Count > 2)
            colX[1] = Math.Max(colX[1], Enumerable.Range(from, to - from).Max(r => cells[r][0].R) + 1);
        table = (table.region, table.rows, table.cols, colX, table.rowY);
        var size = lines[from].Size;
        var rowY = RowEdges(lines, from, to, size);
        var region = new Aspose.Pdf.Rectangle(table.colX[0], LastLineY(lines[to - 1]) - 1, table.colX[^1], TopEdge(lines, from, lines[from].Y + size));
        return (region, to - from, table.cols, table.colX, rowY);
    }

    // A table-of-contents line's leader: dots or dashes running from the title to the page number.
    private static readonly Regex LeaderOnly = new(@"^[\s.\u00B7\u2022\u2026_-]{3,}$", RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>Whether one of the columns holds nothing but leaders (the dotted lines of a
    /// table of contents between the titles and their page numbers): contents lines, no table.</summary>
    private static bool LeaderColumn(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to, int n)
        => Enumerable.Range(0, n).Any(c => Enumerable.Range(from, to - from).All(r =>
        {
            var (x, right) = cells[r][c];
            var text = string.Concat(lines[r].Frags.Where(f => (f.X + f.R) / 2 >= x - 1 && (f.X + f.R) / 2 <= right + 1).Select(f => f.Text));
            return SafeRegex.IsMatch(LeaderOnly, text);
        }));

    /// <summary>Whether one of the columns holds nothing but list labels (a column of bullets
    /// between two columns of text): a list beside prose, no table.</summary>
    private static bool LabelColumn(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to, int n)
    {
        for (var c = 0; c < n; c++)
        {
            var labels = true;
            for (var r = from; r < to && labels; r++)
            {
                var (x, right) = cells[r][c];
                var text = string.Concat(lines[r].Frags.Where(f => (f.X + f.R) / 2 >= x - 1 && (f.X + f.R) / 2 <= right + 1).Select(f => f.Text));
                labels = SafeRegex.IsMatch(LabelOnly, text);
            }
            if (labels) return true;
        }
        return false;
    }

    /// <summary>The rows at the top of a page going on with the unruled table the page before
    /// ends with: its first lines while each splits into cells that stand in that table's
    /// columns (two or more of them). A table's last row alone on a page is found this way,
    /// where on its own it would read as a line of text.</summary>
    private static (Aspose.Pdf.Rectangle, int, int, List<double>, List<double>)? ContinuedTextTable(
        List<Line> lines, PageWork? previous)
    {
        if (previous is null || lines.Count == 0) return null;
        var content = previous.Lines.Where(l => l.Running == 0 && l.Frags.Count > 0).ToList();
        if (content.Count == 0) return null;
        // The table the page before ends with: the one its last line of content is in.
        var lastLine = content.OrderBy(l => l.Y).First();
        var ending = previous.Tables.Where(t => InRegion(lastLine, t.region)).ToList();
        if (ending.Count != 1) return null;
        var colX = ending[0].colX;
        var cols = ending[0].cols;

        bool InColumns(Line line)
        {
            var cells = Cells(line);
            if (cells.Count < 2) return false;
            var used = new HashSet<int>();
            foreach (var (x, r) in cells)
            {
                var c = colX.FindLastIndex(edge => edge <= x + AlignTolerance);
                if (c < 0 || c >= cols || r > colX[c + 1] + AlignTolerance || !used.Add(c)) return false;
            }
            return true;
        }

        var n = 0;
        while (n < lines.Count && InColumns(lines[n])
               && (n == 0 || lines[n - 1].Y - lines[n].Y < 2.5 * Math.Max(lines[n].Size, lines[n - 1].Size)))
            n++;
        if (n == 0) return null;

        var size = lines[0].Size;
        var rowY = new List<double> { lines[n - 1].Baseline - size };
        for (var r = n - 1; r > 0; r--)
            rowY.Add((lines[r].Baseline + lines[r - 1].Baseline) / 2 + 0.3 * size);
        rowY.Add(lines[0].Baseline + size);
        var region = new Aspose.Pdf.Rectangle(colX[0], lines[n - 1].Y - 1, colX[^1], lines[0].Y + size);
        return (region, n, cols, new List<double>(colX), rowY);
    }

    /// <summary>A grid of text centred on its columns - a paper's authors, their affiliations
    /// and addresses in columns - is no table: a table's cells start at their column's edge, or
    /// hold figures. Every column's cells share a centre, no two rows start at the same x in
    /// every column (a table's rows do, under a centred header), and no cell holds a digit.</summary>
    private static bool CentredTextColumns(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to)
    {
        if (to - from < 2) return false;
        var tol = CentreTolEms * lines[from].Size;
        var n = cells[from].Count;
        for (var c = 0; c < n; c++)
        {
            var centres = Enumerable.Range(from, to - from).Select(r => (cells[r][c].X + cells[r][c].R) / 2).ToList();
            if (centres.Max() - centres.Min() > tol) return false;
        }
        for (var a = from; a < to; a++)
            for (var b = a + 1; b < to; b++)
                if (Enumerable.Range(0, n).All(c => Math.Abs(cells[a][c].X - cells[b][c].X) <= AlignTolerance)) return false;
        return !Enumerable.Range(from, to - from).Any(r => lines[r].Frags.Any(f => f.Text.Any(char.IsDigit)));
    }

    /// <summary>A line's cells: its fragments merged while the gap between them is small. A row joined of the lines its
    /// cells wrap over (<see cref="JoinWrappedLabels"/>) has its row line's cells, each with the wrapped lines' fragments
    /// standing over it: a wrapped line running on into the next column's text ("Woodenware, Basketry" up to "TRAPS,
    /// HIDS/MKD") parts where the row's cells do.</summary>
    private static List<(double X, double R)> Cells(Line line)
    {
        if (double.IsNaN(line.LastBaseline)) return GapCells(line.Frags, line.Size);
        var onRow = line.Frags.Where(f => Math.Abs(f.Base - line.LastBaseline) < TouchTolerance).ToList();
        var cells = GapCells(onRow, line.Size);
        var loose = new List<(double X, double R, string Text, double Y, double Base, double Size, string? Font)>();
        foreach (var f in line.Frags.Except(onRow).Where(f => !string.IsNullOrWhiteSpace(f.Text)))
        {
            var under = Enumerable.Range(0, cells.Count).Where(c => cells[c].X < f.R && cells[c].R > f.X).ToList();
            if (under.Count == 0)
            {
                loose.Add(f);
                continue;
            }
            var joined = (X: Math.Min(f.X, cells[under[0]].X), R: Math.Max(f.R, cells[under[^1]].R));
            cells.RemoveRange(under[0], under.Count);
            cells.Insert(under[0], joined);
        }
        // (a wrapped line's text over no cell of the row - the row's number its label opens with - joins the cell it
        // closes up to, as the line's fragments do)
        foreach (var f in loose)
        {
            var near = Enumerable.Range(0, cells.Count).Where(c => Math.Max(cells[c].X - f.R, f.X - cells[c].R) <= CellGapFactor * line.Size)
                .OrderBy(c => Math.Max(cells[c].X - f.R, f.X - cells[c].R)).Cast<int?>().FirstOrDefault();
            if (near is { } c) cells[c] = (Math.Min(cells[c].X, f.X), Math.Max(cells[c].R, f.R));
            else cells.Add((f.X, f.R));
        }
        return cells.OrderBy(c => c.X).ToList();
    }

    /// <summary>Fragments merged into cells while the gap between them is small - or a word space, between the groups of
    /// a number whose thousands a space parts ("2 434"), between a range's numbers and its dash ("10 - 20") or after a
    /// word's index set smaller ("P<sub>1</sub> = output power"), the text running on after it.</summary>
    private static List<(double X, double R)> GapCells(
        IEnumerable<(double X, double R, string Text, double Y, double Base, double Size, string? Font)> frags, double size)
    {
        var cells = new List<(double X, double R)>();
        string? last = null;
        var lastSize = double.NaN;
        foreach (var f in frags)
        {
            if (string.IsNullOrWhiteSpace(f.Text)) continue;
            var gap = f.X - (cells.Count > 0 ? cells[^1].R : double.NaN);
            if (cells.Count > 0 && (gap <= CellGapFactor * size
                                    || (gap <= ThousandsGapEms * size && lastSize <= RaisedSizeFactor * size && f.Size > RaisedSizeFactor * size && IsIndex(last!.Trim()))
                                    || (gap <= ThousandsGapEms * size && SafeRegex.IsMatch(LeadingDigitGroup, last!.Trim())
                                        && SafeRegex.IsMatch(ThousandsGroup, f.Text.Trim()))
                                    || (gap <= ThousandsGapEms * size && RangeDash(last!.Trim(), f.Text.Trim()))))
                cells[^1] = (cells[^1].X, Math.Max(cells[^1].R, f.R));
            else
                cells.Add((f.X, f.R));
            last = f.Text;
            lastSize = f.Size;
        }
        return cells;
    }

    /// <summary>Whether two neighbouring pieces of text are a range's dash and one of its numbers ("10", "-", "20"):
    /// the one a dash alone, the other a number at the side it meets the dash.</summary>
    private static bool RangeDash(string before, string after)
        => (IsDash(after) && before.Length > 0 && char.IsDigit(before[^1])) || (IsDash(before) && after.Length > 0 && char.IsDigit(after[0]));

    private static bool IsDash(string text) => text is "-" or "\u2013" or "\u2212";

    /// <summary>Whether a piece of text set smaller is a word's index - letters and figures ("1", "max"), no sign.</summary>
    private static bool IsIndex(string text) => text.Length > 0 && text.All(char.IsLetterOrDigit);

    // The groups of a number whose thousands a space parts stand at most this many of its size apart (a word space).
    private const double ThousandsGapEms = 0.4;
    // (the gap before a cell of a two-piece meaning: a label column's gutter, wider than a page's two text columns leave)
    private const double GutterEms = 4.0;
    private static readonly Regex LeadingDigitGroup = new(@"^[-\u2212]?\d{1,3}$", RegexOptions.Compiled, RegexLimits.Timeout);
    private static readonly Regex ThousandsGroup = new(@"^\d{3}([.,]\d+)?$", RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>Attach each link annotation to the paragraph or list whose lines it overlaps: the
    /// paragraph's content (a list item's body) then splits around the link (Link → OBJR + content). A paragraph's
    /// links are read in the order they stand in - line by line, along each line - whatever
    /// order the page lists its annotations in.</summary>
    private static void AttachLinks(PageAnalysisState pa)
    {
        var homes = new Dictionary<int, List<(Aspose.Pdf.Core.PdfObject Ref, Aspose.Pdf.Rectangle Rect)>>();
        foreach (var linkRef in GetLinkRefs(pa.page))
        {
            if (LinkRect(pa.page, linkRef) is not { } userRect) continue;
            var rect = PageContentScan.Shown(userRect, PageContentScan.ShownMatrix(pa.page.Reader, pa.page.Dict));
            // The paragraph whose lines the link sits on; failing that the nearest one, so every
            // link annotation has its Link element (PDF/UA-1 §7.18.5).
            var cy = (rect.LLY + rect.URY) / 2;
            var cx = (rect.LLX + rect.URX) / 2;
            var home = -1;
            var bestDistance = double.MaxValue;
            for (var i = 0; i < pa.result.Count; i++)
            {
                if (pa.result[i].Kind is not (BlockKind.Paragraph or BlockKind.List) || pa.blockLines[i] is not { } candidate) continue;
                var d = candidate.Min(l => LinkDistance(l, cx, cy));
                if (d < bestDistance) { bestDistance = d; home = i; }
            }
            if (home < 0) continue;
            if (!homes.TryGetValue(home, out var held)) homes[home] = held = [];
            held.Add((linkRef, rect));
        }
        foreach (var (home, held) in homes)
        {
            var b = pa.result[home];
            var lines = b.Lines ?? pa.blockLines[home]!;
            // The links standing on the paragraph's lines, in the order they stand in, split its text; one standing
            // on none of them (the nearest paragraph took it in) follows them, as the page lists it, splitting nothing.
            var ordered = held.Select((link, listed) => (link, listed, line: LinkLine(lines, link.Rect)))
                .OrderBy(l => l.line < 0 ? int.MaxValue : l.line).ThenBy(l => l.line < 0 ? l.listed : 0)
                .ThenBy(l => l.link.Rect.LLX).Select(l => l.link).ToList();
            foreach (var (linkRef, rect) in ordered)
            {
                // A link wrapped over two lines is two annotations with one target, nothing between them - the first ending
                // its line, the second starting the next: one Link. Two links to one place with text between are two.
                var target = LinkTarget(pa.page, linkRef);
                int group;
                if (b.Links is { Count: > 0 } prior && target is not null
                    && Equals(target, LinkTarget(pa.page, prior[^1])) && Wrapped(lines, b.LinkRects![^1], rect))
                    group = b.LinkGroups![^1];
                else group = b.LinkGroups?.Count > 0 ? b.LinkGroups[^1] + 1 : 0;
                (b.Links ??= []).Add(linkRef);
                (b.LinkRects ??= []).Add(rect);
                (b.LinkGroups ??= []).Add(group);
            }
            pa.result[home] = b;
        }
    }

    /// <summary>The item of a list block a link stands in: the one whose lines the link's box is on, or the last item
    /// (a link on none of its lines follows the text).</summary>
    private static int ItemOfLink(Block b, int link)
    {
        var items = b.Items ?? [];
        for (var i = 0; i < items.Count; i++)
            if (LinkLine(items[i].Lines, b.LinkRects![link]) >= 0) return i;
        return items.Count - 1;
    }

    /// <summary>The links of a list block standing in its item <paramref name="item"/>, in reading order.</summary>
    private static IEnumerable<int> ItemLinks(Block b, int item)
        => Enumerable.Range(0, (b.LinkRects ?? []).Count).Where(k => ItemOfLink(b, k) == item);

    // A link's box ends its line, or starts one, within this many of the line's size of the line's text's end or start.
    private const double WrappedLinkEms = 1.0;

    /// <summary>Whether a link's box goes on in the next: the first stands at the end of a line of the paragraph, the
    /// second at the start of the line after it - or either stands on none of the paragraph's lines, which tells nothing.</summary>
    private static bool Wrapped(List<Line> lines, Aspose.Pdf.Rectangle first, Aspose.Pdf.Rectangle next)
    {
        var (a, b) = (LinkLine(lines, first), LinkLine(lines, next));
        if (a < 0 || b < 0) return true;
        if (b != a + 1) return false;
        var (end, start) = (lines[a], lines[b]);
        return end.Frags.Count > 0 && start.Frags.Count > 0
               && first.URX >= end.Frags[^1].R - WrappedLinkEms * end.Size && next.LLX <= start.MinX + WrappedLinkEms * start.Size;
    }

    /// <summary>How far a link's centre stands from a line: nothing when the line holds it, else
    /// how far it is past the line's box - beside it, in the other column of a page, as much as
    /// above or below it.</summary>
    private static double LinkDistance(Line l, double cx, double cy)
    {
        var dy = cy >= l.Y - 2 && cy <= l.Y + l.Size + 2 ? 0 : Math.Min(Math.Abs(cy - l.Y), Math.Abs(cy - l.Y - l.Size));
        var right = l.Frags.Count > 0 ? l.Frags[^1].R : l.MinX;
        double dx = 0;
        if (cx < l.MinX - 2) dx = l.MinX - cx;
        else if (cx > right + 2) dx = cx - right;
        return dy + dx;
    }

    /// <summary>A paragraph cut by a page break is one paragraph: the last paragraph of a page
    /// and the first of the next join when the text visibly continues (see
    /// <see cref="ContinuesAcrossPages"/>). The later one's content becomes more content of the
    /// earlier one. A formula is set apart from the text: it joins nothing; nor does a paragraph whose first line
    /// is set in from its second, which opens it.</summary>
    private static void JoinPageBreakParagraphs(List<Block> blocks, TaggingRun run)
    {
        for (var i = blocks.Count - 1; i > 0; i--)
        {
            var b = blocks[i];
            if (b.Kind != BlockKind.Paragraph || b.Note || b.Formula) continue;
            // The notes at the foot of the page before stand between the paragraph's parts.
            var j = i - 1;
            while (j > 0 && blocks[j].Note && run.PageOfBlock[blocks[j].Id] != run.PageOfBlock[b.Id]) j--;
            var a = blocks[j];
            if (a.Kind != BlockKind.Paragraph || a.Note || a.Formula) continue;
            var pageA = run.PageOfBlock[a.Id];
            if (pageA == run.PageOfBlock[b.Id]) continue;
            if (b.Links is { Count: > 0 } || b.InlineFigs is { Count: > 0 }) continue;
            if (a.Lines is not { Count: > 0 } la || b.Lines is not { Count: > 0 } lb) continue;
            if (lb.Count > 1 && lb[0].MinX - lb[1].MinX > IndentEms * lb[0].Size) continue;
            if (!ContinuesAcrossPages(la[^1], lb[0], pageA)) continue;
            a.Joined = [b.Id, .. b.Joined ?? []];
            blocks[j] = a;
            blocks.RemoveAt(i);
        }
    }

    // Column edges of two parts of one table agree within this many points or this share of
    // the table's width, whichever is more.
    private const double ColumnEdgeTolerance = 3.0;
    private const double ColumnEdgeShare = 0.02;
    // At most this many notes of at most this many lines each may stand between two parts of a table.
    private const int MaxNotesBetweenParts = 3;
    private const int MaxNoteLines = 2;

    /// <summary>A table cut by a page break is one table: a table ending one page and one
    /// starting the next with the same columns (their edges where the first table's are) join,
    /// the later one's rows becoming more rows of the earlier one. A first row repeating the
    /// earlier table's header row is noted: it is pagination, not content.</summary>
    private static void JoinPageBreakTables(List<Block> blocks, TaggingRun run)
    {
        for (var i = blocks.Count - 1; i > 0; i--)
        {
            var b = blocks[i];
            if (b.Kind != BlockKind.Table) continue;
            // A few short notes may stand between the parts (a table's footnote and "Continued" at
            // the foot of the page, a "continued" title over the next part): they stay where they are, after the table.
            var j = i - 1;
            while (j >= 0 && i - 1 - j < MaxNotesBetweenParts
                   && (blocks[j].Kind == BlockKind.Heading || blocks[j] is { Kind: BlockKind.Paragraph, Lines.Count: > 0 and <= MaxNoteLines })) j--;
            if (j < 0 || blocks[j].Kind != BlockKind.Table) continue;
            var a = blocks[j];
            var pageA = run.PageOfBlock[a.Id];
            var pageB = run.PageOfBlock[b.Id];
            if (a.Cols != b.Cols) continue;
            var ta = pageA.Tables[a.TableIndex];
            var tb = pageB.Tables[b.TableIndex];
            var tolerance = Math.Max(ColumnEdgeTolerance, ColumnEdgeShare * (ta.colX[^1] - ta.colX[0]));
            bool Agree(double shift) => ta.colX.Count == tb.colX.Count
                && ta.colX.Zip(tb.colX, (x, y) => Math.Abs(x + shift - y)).All(d => d <= tolerance);
            // The next page, its columns where these are - or, for a table set in halves side by side
            // (SplitSideBySide), the half to the right on the same rows, or the next page's first half:
            // the same columns, standing elsewhere.
            var nextPage = pageB.Page.Number == pageA.Page.Number + 1;
            // Over notes, only the same table goes on: its halves, or a part repeating its first row.
            if (j < i - 1 && (!nextPage || !(pageA.SideBySide.Contains(a.TableIndex) || pageB.SideBySide.Contains(b.TableIndex)
                || (RowText(pageA, a.TableIndex, 0) is { Length: > 0 } firstRow && firstRow == RowText(pageB, b.TableIndex, 0))))) continue;
            var besideIt = ReferenceEquals(pageA, pageB) && tb.colX[0] >= ta.colX[^1] - tolerance
                           && ta.rowY.SequenceEqual(tb.rowY);
            var halves = pageA.SideBySide.Contains(a.TableIndex) || pageB.SideBySide.Contains(b.TableIndex);
            bool AlikeWidths() => ta.colX.Count == tb.colX.Count && Enumerable.Range(0, ta.colX.Count - 1).All(c =>
                Math.Abs(ta.colX[c + 1] - ta.colX[c] - (tb.colX[c + 1] - tb.colX[c]))
                <= Math.Max(HalfWidthTolerance, HalfWidthShare * (ta.colX[c + 1] - ta.colX[c])));
            if (!(nextPage && Agree(0)) && !(halves && (besideIt || nextPage) && AlikeWidths())) continue;
            // The header rows the part repeats: its leading rows reading as the first table's.
            var repeated = 0;
            while (repeated < pageA.TableHeaders[a.TableIndex].Rows && repeated < b.Rows - 1
                   && RowText(pageA, a.TableIndex, repeated) is { Length: > 0 } header && header == RowText(pageB, b.TableIndex, repeated))
                repeated++;
            if (repeated > 0) pageB.RepeatedHeaders[b.Id] = repeated;
            a.Joined = [b.Id, .. b.Joined ?? []];
            blocks[j] = a;
            blocks.RemoveAt(i);
        }
    }

    /// <summary>The text of a table's grid row (from the top), words joined by single spaces.</summary>
    private static string RowText(PageWork pw, int tableIndex, int row)
    {
        var t = pw.Tables[tableIndex];
        var top = t.rowY[t.rows - row];
        var bottom = t.rowY[t.rows - 1 - row];
        var words = pw.Lines
            .SelectMany(l => l.Frags)
            .Where(f => f.Base + 0.3 * f.Size is var cy && cy >= bottom && cy < top && (f.X + f.R) / 2 >= t.colX[0] && (f.X + f.R) / 2 <= t.colX[^1])
            .OrderBy(f => f.X)
            .SelectMany(f => f.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return string.Join(" ", words);
    }

    /// <summary>The next page's first line continues the last line of a page when the text
    /// visibly goes on (<see cref="ContinuesAfterBreak"/>), the page's text margin being the edge
    /// its lines run to.</summary>
    private static bool ContinuesAcrossPages(Line last, Line first, PageWork page)
    {
        var margin = page.Lines.Where(l => l.Frags.Count > 0).Select(l => l.Frags[^1].R).DefaultIfEmpty(0).Max();
        return ContinuesAfterBreak(last, first, margin);
    }

    // A space between words is about this many ems wide (whether a line had room for one more word).
    private const double SpaceEms = 0.25;
    // A line starting this many ems right of the line before it is indented: a paragraph's first line.
    private const double IndentEms = 1.0;

    // A caption's opening: its kind, its number and the mark closing them ("Table 2:", "Fig. 3."); set in a size this
    // many points off the text's it is told from a sentence opening with the same words.
    private static readonly Regex NumberedCaption = new(@"^(Fig(ure|\.)?|Table)\s*\d+\s*[:.]", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);
    private const double CaptionSizeStep = 0.5;

    /// <summary>Whether the first line after a page or column break goes on with the last line
    /// before it: never when it is set in another size (a figure's label at the head of a page goes on with no note
    /// at the foot of the page before, however it starts); it does when it starts in lower case; not when it is indented like a
    /// paragraph's first line; else when the last line ran full - to within a few ems of
    /// <paramref name="rightEdge"/> without ending a sentence, or so full that the next line's
    /// first word had no room on it (a break falls after a sentence as often as anywhere else,
    /// and a paragraph's own last line rarely fills its measure).</summary>
    private static bool ContinuesAfterBreak(Line last, Line first, double rightEdge)
    {
        if (Math.Abs(last.Size - first.Size) > OtherTypeShare * Math.Max(last.Size, first.Size)) return false;
        var next = string.Concat(first.Frags.Select(f => f.Text)).TrimStart();
        // (a numbered caption in a size of its own, however near the text's - "Table 2: ..." heading the next page in the
        // tables' type - goes on with no text: the paragraph runs on under the table)
        if (Math.Abs(last.Size - first.Size) >= CaptionSizeStep && SafeRegex.IsMatch(NumberedCaption, next)) return false;
        if (next.Length > 0 && char.IsLower(next[0])) return true;
        var text = string.Concat(last.Frags.Select(f => f.Text)).TrimEnd();
        if (text.Length == 0 || last.Frags.Count == 0 || rightEdge <= 0) return false;
        if (first.MinX - last.MinX > IndentEms * first.Size) return false;
        var end = last.Frags[^1].R;
        if (".!?:;".IndexOf(text[^1]) < 0 && end >= rightEdge - FullLineEms * last.Size) return true;
        return end + SpaceEms * last.Size + FirstWordWidth(first) > rightEdge;
    }

    /// <summary>The width of a line's first word: its share of the characters of the fragment holding it.</summary>
    private static double FirstWordWidth(Line line)
    {
        var frag = line.Frags.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f.Text));
        if (frag.Text is null) return 0;
        var word = frag.Text.TrimStart().Split(' ', 2)[0];
        return (frag.R - frag.X) * word.Length / Math.Max(1, frag.Text.Length);
    }

    /// <summary>What a link annotation leads to (its URI, or its destination), for telling
    /// the pieces of one wrapped link apart from two links; null when it cannot be read.</summary>
    private static object? LinkTarget(Page page, Aspose.Pdf.Core.PdfObject linkRef)
    {
        var reader = page.Reader;
        if (reader.ResolveDict(linkRef) is not { } annot) return null;
        if (reader.ResolveDict(annot.Get("A")) is { } action)
            return reader.Resolve(action.Get("URI")) is Aspose.Pdf.Core.PdfString uri ? uri.ToText()
                : reader.Resolve(action.Get("D"));
        // A destination compares by identity: the same destination object.
        return reader.Resolve(annot.Get("Dest"));
    }

    // Running headers and footers live in this share of the page height at its top / bottom: a line stands in the band
    // at the page's foot with its letters (a footer whose line box reaches a hair over the band's edge is in it).
    private const double RunningBand = 0.1;
    // A line this many times the size its words recur at is a heading, not the running line.
    private const double HeadingOverRunning = 1.5;
    // Lines closer than this many times their size are one block (a title over its subtitle).
    private const double TuckedLeading = 1.8;
    // A page number on its own: "7", "- 7 -", "Page 7", "7 of 12".
    private static readonly Regex PageNumber = new(
        @"^\W*(page\s*)?\d{1,4}(\s*(of|/)\s*\d{1,4})?\W*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);
    // ... or a well-formed roman numeral in one case: "iv", "XII" (not a word like "did").
    private static readonly Regex RomanPageNumber = new(
        @"^\W*(?=[ivxlcdm]+\W*$|[IVXLCDM]+\W*$)(?i:m{0,3}(cm|cd|d?c{0,3})(xc|xl|l?x{0,3})(ix|iv|v?i{0,3}))\W*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexLimits.Timeout);
    private static readonly Regex Digits = new(@"\d+", RegexOptions.Compiled, RegexLimits.Timeout);

    /// <summary>Mark running headers and footers: a line in the top or bottom band of the page
    /// whose text (digits aside) recurs on at least half the pages of a multi-page document - or
    /// on half of its odd pages, or of its even ones, standing on those only - or a lone page
    /// number in either band.</summary>
    private static void MarkRunningLines(List<(Page Page, List<Line> Lines)> pages)
    {
        // What a line says: its pieces in turn - a piece drawn again over itself (a page placed into another brings its
        // head along, and the outer page draws its own over it) said once.
        static string TextOf(Line l) => string.Join(" ", l.Frags.Where((f, k) => k == 0 || f.Text.Trim() != l.Frags[k - 1].Text.Trim() || f.X >= l.Frags[k - 1].R)
            .Select(f => f.Text.Trim())).Trim();
        var bands = new List<(Line Line, bool Top, string Key, int Page)>();
        for (var p = 0; p < pages.Count; p++)
        {
            var (page, lines) = pages[p];
            var rect = page.GetPageRect(true); // lines stand as the page is shown
            var band = rect.Height * RunningBand;
            foreach (var line in lines)
            {
                var top = line.Y > rect.URY - band;
                if (!top && line.Y + TextBoxAscent * line.Size >= rect.LLY + band) continue;
                bands.Add((line, top, SafeRegex.Replace(Digits, TextOf(line), "#"), p));
            }
        }

        var needed = Math.Max(2, (pages.Count + 1) / 2);
        // The odd pages and the even ones may each have a line of their own (the title at the outer edge, the
        // page's number at the other): a line standing on odd pages only, or on even ones only, recurs when
        // half of those pages have it.
        int NeededOf(int parity) => Math.Max(2, ((pages.Count + 1 - parity) / 2 + 1) / 2);
        var recurring = bands.GroupBy(b => (b.Top, b.Key))
            .Where(g => pages.Count >= 2 && (g.Count() >= needed
                || (g.Select(b => b.Page % 2).Distinct().Count() == 1 && g.Count() >= NeededOf(g.First().Page % 2))))
            .Select(g => g.Key).ToHashSet();

        // A chapter's running line - its title beside the page's number - stands on that chapter's pages only, too few of
        // the document's to recur: it is the running line when every page it stands on is numbered by it as the
        // recurring lines number their pages.
        if (PageOffset(bands.Where(b => recurring.Contains((b.Top, b.Key))).Select(b => (b.Page, TextOf(b.Line)))) is { } offset)
        {
            // (a chapter short enough to show its line on one page alone - the odd page between its opening page and the
            // next chapter's - has it where the pages beside that one have their recurring lines: at their height)
            var level = bands.Where(b => recurring.Contains((b.Top, b.Key))).ToLookup(b => b.Page);
            bool BesideRunning((Line Line, bool Top, string Key, int Page) b) => new[] { b.Page - 1, b.Page + 1 }
                .Any(p => level[p].Any(o => o.Top == b.Top && Math.Abs(o.Line.Y - b.Line.Y) <= ShownAgainDrift));
            recurring.UnionWith(bands.GroupBy(b => (b.Top, b.Key))
                .Where(g => g.All(b => StatedPage(TextOf(b.Line)) is { } n && b.Page - n == offset)
                            && (g.Select(b => b.Page).Distinct().Count() >= MinChapterPages || g.All(BesideRunning)))
                .Select(g => g.Key).ToList());
        }
        // The facing page's line: a recurring line's words with the page's number at their other end - "2 Journal" at
        // the head of the even pages, "Journal 3" on an odd one standing between a title page and a back cover, too
        // few to recur - numbering its page as that line numbers its own.
        static string? Mirrored(string key) => key.StartsWith("# ", StringComparison.Ordinal) ? key[2..] + " #" : key.EndsWith(" #", StringComparison.Ordinal) ? "# " + key[..^2] : null;
        recurring.UnionWith(bands.Where(b => !recurring.Contains((b.Top, b.Key)) && Mirrored(b.Key) is { } facing && recurring.Contains((b.Top, facing))
                && StatedPage(TextOf(b.Line)) is { } n && bands.Any(o => o.Top == b.Top && o.Key == facing && StatedPage(TextOf(o.Line)) is { } k && o.Page - k == b.Page - n))
            .Select(b => (b.Top, b.Key)).ToList());
        // The front matter's pages are numbered in roman numerals ("iv Planning and Installing" where the body's pages
        // say "24 Planning and Installing"): such a line is the recurring line it matches with its numeral for the number,
        // or the front matter's own running line where it stands on pages its numerals count one by one.
        var numbered = bands.Select((b, at) => (At: at, B: b, Roman: recurring.Contains((b.Top, b.Key)) ? null : RomanStated(b.Key))).Where(x => x.Roman is not null).ToList();
        var counted = numbered.GroupBy(x => (x.B.Top, x.Roman!.Value.Key))
            .Where(g => recurring.Contains(g.Key) || (g.Select(x => x.B.Page).Distinct().Count() >= MinChapterPages
                                                      && g.Select(x => x.B.Page - x.Roman!.Value.Number).Distinct().Count() == 1)).SelectMany(g => g).ToList();
        // (and a line of one page alone - "Contents v" - whose numeral counts its page as those lines count theirs)
        var counts = counted.Select(x => x.B.Page - x.Roman!.Value.Number).Distinct().ToList();
        foreach (var x in counts.Count == 1 ? numbered.Where(x => x.B.Page - x.Roman!.Value.Number == counts[0]).ToList() : counted)
        {
            recurring.Add((x.B.Top, x.Roman!.Value.Key));
            bands[x.At] = (x.B.Line, x.B.Top, x.Roman!.Value.Key, x.B.Page);
        }
        // A recurring line tucked under a line that does not recur (toward the page's edge, at a
        // line's leading) is part of that block: the second line of a title that differs by page.
        bool Tucked((Line Line, bool Top, string Key, int Page) b) => bands
            .Where(o => o.Page == b.Page && o.Top == b.Top && (b.Top ? o.Line.Y > b.Line.Y : o.Line.Y < b.Line.Y))
            .OrderBy(o => Math.Abs(o.Line.Y - b.Line.Y)).FirstOrDefault() is { Line: not null } edge
            && Math.Abs(edge.Line.Y - b.Line.Y) < TuckedLeading * Math.Max(edge.Line.Size, b.Line.Size)
            && !recurring.Contains((edge.Top, edge.Key)) && !SafeRegex.IsMatch(PageNumber, TextOf(edge.Line));
        // A recurring line is the running one at the size its recurrences show: a line of its words set far larger - a
        // chapter's heading at the page's head, which the running title repeats small on the pages after it - is the
        // page's own text.
        var usualSize = bands.GroupBy(x => (x.Top, x.Key)).Where(g => recurring.Contains(g.Key))
            .ToDictionary(g => g.Key, g => g.Select(x => x.Line.Size).OrderBy(z => z).ElementAt((g.Count() - 1) / 2));
        bool Heading((Line Line, bool Top, string Key, int Page) x) => x.Line.Size > HeadingOverRunning * usualSize[(x.Top, x.Key)];
        foreach (var b in bands)
        {
            var (line, top, key, page) = b;
            var text = TextOf(line);
            if ((recurring.Contains((top, key)) && !Tucked(b) && !Heading(b))
                || ((SafeRegex.IsMatch(PageNumber, text) || (pages.Count >= 2 && SafeRegex.IsMatch(RomanPageNumber, text)))
                    && (top || !RunsOnFrom(pages[page].Lines, line))))
                line.Running = top ? ContentMarker.HeaderArtifact : ContentMarker.FooterArtifact;
        }
    }

    // A line of the text goes on in a number set under it at most this many of its size lower.
    private const double RunOnPitches = 1.6;
    // A line is full, its text wrapping on, when it ends within this many of its size of the page's widest line.
    private const double FullLineSlack = 3.0;

    /// <summary>Whether a bare number at the page's foot is the last word of the text's line over it ("... on page" / "273"):
    /// it stands a line's pitch under a full line of the text, starting where that line starts, in its size. A page's number
    /// under a short line (a form's code over "Page 1 of 2") is the page's number.</summary>
    private static bool RunsOnFrom(List<Line> lines, Line number)
    {
        if (number.Frags.Count == 0 || !number.Frags.All(f => f.Text.Trim().All(char.IsDigit))) return false;
        var widest = lines.Where(o => o.Frags.Count > 0 && Math.Abs(o.Size - number.Size) < 0.5).Max(o => o.Frags.Max(f => f.R));
        return lines.Any(o => o != number && o.Running == 0 && o.Frags.Count > 0 && o.Y > number.Y
                              && o.Y - number.Y <= RunOnPitches * Math.Max(o.Size, number.Size)
                              && Math.Abs(o.MinX - number.MinX) <= AlignTolerance && Math.Abs(o.Size - number.Size) < 0.5
                              && o.Frags.Max(f => f.R) >= widest - FullLineSlack * o.Size);
    }

    // A page's number in roman numerals opening or closing a running line, set apart from its title.
    private static readonly Regex RomanStatedNumber = new(@"^([ivxlcdm]{1,7})\s+\S|\S\s+([ivxlcdm]{1,7})$", RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexLimits.Timeout);
    private static readonly Dictionary<char, int> RomanDigits = new() { ['i'] = 1, ['v'] = 5, ['x'] = 10, ['l'] = 50, ['c'] = 100, ['d'] = 500, ['m'] = 1000 };

    /// <summary>A running line's text with the roman numeral it opens or closes with read as a page's number: the text
    /// with "#" for the numeral, and the numeral's value; null when it opens and closes with none, or with letters that
    /// are no well-formed numeral.</summary>
    private static (string Key, int Number)? RomanStated(string text)
    {
        if (SafeRegex.Match(RomanStatedNumber, text) is not { Success: true } m) return null;
        var numeral = m.Groups[1].Success ? m.Groups[1] : m.Groups[2];
        if (!SafeRegex.IsMatch(RomanPageNumber, numeral.Value)) return null;
        var number = 0;
        for (var i = 0; i < numeral.Length; i++)
        {
            var digit = RomanDigits[numeral.Value[i]];
            number += i + 1 < numeral.Length && RomanDigits[numeral.Value[i + 1]] > digit ? -digit : digit;
        }
        return (text.Substring(0, numeral.Index) + "#" + text.Substring(numeral.Index + numeral.Length), number);
    }

    // A chapter's running line stands on at least this many pages.
    private const int MinChapterPages = 2;
    // The page's number in a running line: the number the line opens or closes with, set apart from its title.
    private static readonly Regex StatedNumber = new(@"^(\d{1,4})\s+\S|\S\s+(\d{1,4})$", RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexLimits.Timeout);

    /// <summary>The number a line opens or closes with beside other text; null when it has none.</summary>
    private static int? StatedPage(string text)
        => SafeRegex.Match(StatedNumber, text) is { Success: true } m ? int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>How far the pages' places in the document stand from the numbers their running lines state, where most of
    /// those lines agree; null when no running line states a number.</summary>
    private static int? PageOffset(IEnumerable<(int Page, string Text)> running)
    {
        var offsets = running.Select(r => StatedPage(r.Text) is { } n ? r.Page - n : (int?)null).Where(o => o is not null).GroupBy(o => o!.Value)
            .OrderByDescending(g => g.Count()).ToList();
        return offsets.Count == 0 ? null : offsets[0].Key;
    }

    // A line shown again on the next page stands at the same place across within this (points), in the same size within this.
    private const double ShownAgainDrift = 0.5;
    private const double ShownAgainSize = 0.1;

    /// <summary>A line the clip at a page's foot cuts through, shown again at the top of the next page and cut through
    /// by the clip there - a table's row straddling two pages, drawn on both, each page showing its part - is said where
    /// it goes on: the copy at the foot is an artifact. The lines read so are the lowest of their page, every piece of
    /// them among the topmost of the next page with the same text at the same place across.</summary>
    private static void MarkLinesShownTwice(List<(Page Page, List<Line> Lines)> pages)
    {
        for (var p = 0; p + 1 < pages.Count; p++)
        {
            var foot = pages[p].Lines.Where(l => l.Running == 0 && l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text))).ToList();
            var head = pages[p + 1].Lines.Where(l => l.Running == 0 && l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text))).ToList();
            if (foot.Count == 0 || head.Count == 0) continue;
            var (low, high) = (foot.Min(l => l.Y), head.Max(l => l.Y));
            var cut = foot.Where(l => l.Y - low < l.Size / 2).ToList();
            var over = head.Where(l => high - l.Y < l.Size / 2).ToList();
            var again = over.SelectMany(l => l.Frags).ToList();
            if (!cut.SelectMany(l => l.Frags).Where(f => !string.IsNullOrWhiteSpace(f.Text)).All(f => again.Any(g => g.Text.Trim() == f.Text.Trim()
                    && Math.Abs(g.X - f.X) <= ShownAgainDrift && Math.Abs(g.Size - f.Size) <= ShownAgainSize))) continue;
            if (TextClip(pages[p].Page) is not { } under || TextClip(pages[p + 1].Page) is not { } above) continue;
            if (!cut.All(l => l.Y < under.LLY && l.Y + l.Size > under.LLY) || !over.All(l => l.Y < above.URY && l.Y + l.Size > above.URY)) continue;
            foreach (var line in cut) line.Running = ContentMarker.Artifact;
        }
    }

    /// <summary>The box a page's text is clipped to: the one straight clip all its text is shown under; null when some
    /// of it is shown under none, or under another.</summary>
    private static Aspose.Pdf.Rectangle? TextClip(Page page) => TextClip(PageContentScan.Scan(page, new List<PageContentScan.Rule>()).Ops);

    private static Aspose.Pdf.Rectangle? TextClip(List<ContentOp> ops)
    {
        var shows = ops.Where(o => o.Kind == ContentOpKind.TextShow).ToList();
        if (shows.Count == 0 || shows[0].Clip is not { } clip) return null;
        return shows.All(o => o.Clip is { } c && Math.Abs(c.LLX - clip.LLX) + Math.Abs(c.LLY - clip.LLY) + Math.Abs(c.URX - clip.URX) + Math.Abs(c.URY - clip.URY) < ShownAgainDrift) ? clip : null;
    }

    /// <summary>Columns of running prose, not a table: in every column the typical cell fills
    /// most of the column's width (a table has columns of short cells), and the text runs on
    /// from line to line — many lines start in lower case, carrying a sentence over, where a
    /// table's cells each start afresh. A run under a bold header row is a table.</summary>
    private static readonly char[] SentenceEnd = ['.', '!', '?', ':', ';', ')', ']', '"', '\u201D'];

    private static bool IsProse(List<Line> lines, List<List<(double X, double R)>> cells, int from, int to, List<double> colX)
    {
        if (lines[from].Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).All(f => IsBold(f.Font))) return false;
        var full = true;
        for (var c = 0; c + 1 < colX.Count; c++)
        {
            var width = colX[c + 1] - colX[c];
            var fills = Enumerable.Range(from, to - from).Select(r => (cells[r][c].R - cells[r][c].X) / width).OrderBy(v => v).ToList();
            if (fills[fills.Count / 2] < ProseFill) return false;
            if (fills[fills.Count / 2] < ProseColumnsFill || width < ProseColumnMinEms * lines[from].Size) full = false;
        }
        var starts = new List<bool>();
        var open = 0;
        var texts = 0;
        for (var r = from; r < to; r++)
            foreach (var cell in cells[r])
            {
                var text = string.Concat(lines[r].Frags.Where(f => f.X >= cell.X - 0.5 && f.R <= cell.R + 0.5).Select(f => f.Text)).Trim();
                if (text.Length == 0) continue;
                texts++;
                if (char.IsLetter(text[0])) starts.Add(char.IsLower(text[0]));
                if (!SentenceEnd.Contains(text[^1])) open++;
            }
        // Wide columns each filled to their edges whose cells mostly end mid-sentence: two page
        // columns, or the abstract set narrower beside the body (their cells being lines cut
        // from their sentences; a table's cells each say their piece).
        if (full && texts > 0 && open >= ProseOpenEnds * texts) return true;
        return starts.Count > 0 && starts.Count(s => s) >= ProseContinuation * starts.Count;
    }
}
