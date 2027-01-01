using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A table of contents' entry ends in leader dots running on to the page it names (a number, or a roman one for front
    // matter); at least this many entries on a page, their page numbers ending within this many points of one another,
    // make a table of contents.
    private static readonly Regex TocTail = new(@"(?:\.\s?){4,}\s*(?:\d{1,4}|[ivxlcdm]{1,7})\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);
    private const int MinTocEntries = 3;
    private const double TocEdgeTolerance = 3.0;
    // The right edges of two columns of entries stand at least this many ems apart.
    private const double TocColumnsApartEms = 4.0;

    /// <summary>Whether a line's text ends as an entry of a table of contents does: leader dots, then a page number.</summary>
    private static bool EndsAsTocEntry(Line line) => line.Frags.Count > 0 && SafeRegex.IsMatch(TocTail, string.Concat(line.Frags.Select(f => f.Text)));

    /// <summary>Marks the lines of a page's table of contents: lines ending in leader dots and a page number, enough of
    /// them ending at one edge. Each is an entry of its own - read whole, its number, title and page together, never
    /// parted into columns or taken as a table's rows. Entries ending at two edges or more are a table of contents set in
    /// columns whose lines do not stand level (level row for row, every row ends at the one edge and reads across as it
    /// is set): a row of it may hold an entry of each column, so its rows part at the gutter between the columns
    /// like any text's (<see cref="Line.TocAcross"/>), each piece an entry where it ends as one.</summary>
    private static void MarkTocLines(List<Line> content)
    {
        var tails = content.Where(EndsAsTocEntry).ToList();
        var edges = new List<double>();
        foreach (var edge in tails.GroupBy(l => System.Math.Round(l.Frags[^1].R / TocEdgeTolerance)))
        {
            var entries = tails.Where(l => System.Math.Abs(l.Frags[^1].R - edge.First().Frags[^1].R) <= TocEdgeTolerance).ToList();
            if (entries.Count < MinTocEntries) continue;
            foreach (var l in entries) l.Toc = true;
            edges.Add(edge.First().Frags[^1].R);
        }
        // (two edges are two columns' when they stand apart by more than the entries' ragged ends do)
        if (edges.Count > 1 && edges.Max() - edges.Min() > TocColumnsApartEms * tails[0].Size)
            foreach (var l in tails.Where(l => l.Toc)) l.TocAcross = true;
    }

    // A page number standing alone at the end of an entry whose leader dots are few, spaced out or none.
    private static readonly Regex TocPageAlone = new(@"^[.\s]*(?:\d{1,4}|[ivxlcdm]{1,7})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);

    /// <summary>On a page of a table of contents, marks the entries its leader dots did not show: a line of text closed by
    /// a page number standing alone, ending where enough of the page's entries and such lines end. A title that fills
    /// its line leaves room for a dot or two, or none - it is an entry all the same, never a line of a paragraph running
    /// on into the entry under it.</summary>
    private static void MarkTocLinesByTheirPages(List<Line> lines)
    {
        var entries = lines.Where(l => l.Toc).ToList();
        if (entries.Count < MinTocEntries) return;
        // (the page is the line's last word, drawn alone or with the title's last words: "to mend the old fence 218")
        static bool PageAtEnd(Line l) => l.Running == 0 && !l.Toc
            && string.Join(" ", l.Frags.Select(f => f.Text.Trim())).Trim() is var text && text.LastIndexOf(' ') is > 0 and var cut
            && SafeRegex.IsMatch(TocPageAlone, text.Substring(cut + 1)) && text.Substring(0, cut).Any(char.IsLetter);
        var paged = lines.Where(PageAtEnd).ToList();
        var ends = entries.Concat(paged).Select(l => l.Frags[^1].R).ToList();
        foreach (var l in paged.Where(l => ends.Count(r => System.Math.Abs(r - l.Frags[^1].R) <= TocEdgeTolerance) >= MinTocEntries))
            l.Toc = true;
    }

    // Lines of a page's columns that happen to stand near level make a table of this many rows at most, and for each of
    // its rows this many other lines of the page hold text on both sides of the gutter in each of its gaps, nearly every
    // line of the page keeping that gutter clear (a heading over the columns and a footer under them run across it).
    private const int MaxLevelRows = 3;
    private const int ColumnLinesPerRow = 10;
    private const double ClearLinesShare = 0.9;
    // The cells of a table's row stand on one baseline: columns whose lines stand this share of their size or more off one
    // another are out of step.
    private const double OutOfStepShare = 0.25;

    /// <summary>Whether a table found by its text alone is lines of the page's own columns, not rows: a few lines, in
    /// each gap between them a gutter of the page that its other lines keep clear with text on both sides, and across one
    /// gap at least the lines out of step - no line of the one column on the baseline of a line of the next, as the cells
    /// of a row are (the columns of an index, each set down the page on its own). More lines than a few are such lines
    /// only where the lines are out of step across every gap.</summary>
    private static bool RowsOfThePagesColumns((Aspose.Pdf.Rectangle region, int rows, int cols, List<double> colX, List<double> rowY) table, List<Line> content)
    {
        if (table.cols < 2) return false;
        var texted = content.Where(l => l.Running == 0 && l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text))).ToList();
        // (the table's own lines: an entry of the contents standing between them is none of its rows)
        var own = texted.Where(l => !l.Toc && l.Y <= table.region.URY && l.Y >= table.region.LLY).SelectMany(l => l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text))).ToList();
        var others = texted.Where(l => l.Y > table.region.URY || l.Y < table.region.LLY).Select(l => l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList()).ToList();
        if (own.Count == 0) return false;
        var step = OutOfStepShare * own.Min(f => f.Size);
        List<double> Baselines(int col) => own.Where(f => (f.X + f.R) / 2 >= table.colX[col] && (f.X + f.R) / 2 < table.colX[col + 1]).Select(f => f.Base).ToList();
        // (the columns of a table of contents are known for columns by their entries: lines of theirs are none of a
        // table's rows however level they stand)
        var apart = Enumerable.Range(0, table.cols - 1).Select(c => Baselines(c) is { Count: > 0 } left && Baselines(c + 1) is { Count: > 0 } right
                                                                    && !left.Any(a => right.Any(b => System.Math.Abs(a - b) < step))).ToList();
        // (more lines than a few are no rows only where every column is out of step with the next)
        if (table.rows > MaxLevelRows ? apart.Contains(false) : !content.Any(l => l.TocAcross) && !apart.Contains(true)) return false;
        foreach (var edge in table.colX.Skip(1).Take(table.cols - 1))
        {
            // (the gap the table's own cells leave round the edge; a gutter of the page is a place in it)
            var from = own.Where(f => f.R <= edge).Select(f => f.R).DefaultIfEmpty(edge).Max();
            var to = own.Where(f => f.X >= edge).Select(f => f.X).DefaultIfEmpty(edge).Min();
            var gutter = false;
            for (var x = from + 1; x < to && !gutter; x++)
                gutter = others.Count(l => l.Any(f => f.X < x && f.R > x)) <= (1 - ClearLinesShare) * others.Count
                         && others.Count(l => l.Any(f => f.R <= x) && l.Any(f => f.X >= x) && !l.Any(f => f.X < x && f.R > x)) >= ColumnLinesPerRow * table.rows;
            if (!gutter) return false;
        }
        return true;
    }
}
