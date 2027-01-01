using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LS = Aspose.Pdf.LogicalStructure;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // The faces mathematics is set in: TeX's symbol, math-italic and extension fonts and their
    // Latin Modern, TX, MnSymbol and AMS relatives, and the Symbol face.
    private static readonly Regex MathFace = new(
        @"CMSY|CMMI|CMEX|CMBSY|MSAM|MSBM|rsfs|eufm|wasy|stmary|LMMath|txsy|txmi|txex|MnSymbol|MathJax|Symbol|Math",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);
    // A display formula's line sets at least this share of its characters in a math face, or
    // carries at least this many raised or lowered fragments (limits, indices); it runs to at
    // most this share of its column, and a formula stands over at most this many lines.
    private const double FormulaMathShare = 0.3;
    private const int FormulaRaisedFragments = 2;
    private const double FormulaRaisedSize = 0.8;
    private const double FormulaMaxWidthShare = 0.85;
    private const int FormulaMaxLines = 4;

    /// <summary>Display formulas: a short paragraph, set apart from the margin, whose lines are
    /// mathematics - characters in a math face, indices and limits raised and lowered - is a
    /// Formula element stating its box, which a reader can render as a picture. So is a line stating what a symbol
    /// equals with a sign drawn among its letters (see <see cref="DrawnSignLine"/>).</summary>
    private static void MarkFormulas(PageAnalysisState pa, PageWork pw)
    {
        for (var i = 0; i < pa.result.Count; i++)
        {
            var b = pa.result[i];
            if (b.Kind != BlockKind.Paragraph || b.Note || b.Lines is not { Count: > 0 and <= FormulaMaxLines } lines) continue;
            if (b.Links is { Count: > 0 } || b.InlineFigs is { Count: > 0 }) continue;
            // (a line by itself with a sign drawn among its letters; lines beside it or under it in its paragraph are text)
            if (!lines.All(l => IsMathLine(pa, l)) && !(lines.Count == 1 && DrawnSignLine(pa, pw, lines[0]))) continue;
            b.Formula = true;
            pa.result[i] = b;
        }
    }

    // A sign drawn among a formula's letters is at most this many of the line's size tall, and stands within this many
    // of it of the line's text.
    private const double DrawnSignTallest = 2.0;
    private const double DrawnSignReach = 0.5;
    // Its stroke leans: at least this many points across, and half the line's size up - no rule, upright or level.
    private const double DrawnSignLean = 1.0;
    private const double DrawnSignLeast = 0.5;

    /// <summary>Whether a line is a formula by a sign the page draws among its letters: a short line stating what a
    /// symbol equals, a stroke leaning up the line - of a root's sign, the slash of a fraction set on one line - painted
    /// within it ("Tf = √(Py/Px)", the letters text, the root and the slash strokes). Read as text it loses the signs.</summary>
    private static bool DrawnSignLine(PageAnalysisState pa, PageWork pw, Line line)
    {
        var inked = line.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList();
        if (inked.Count == 0 || !inked.Any(f => f.Text.Contains('='))) return false;
        var (left, right) = ColumnBounds(pa, line);
        if (right - left > 0 && Width(line) >= FormulaMaxWidthShare * (right - left)) return false;
        var (from, to, reach) = (inked.Min(f => f.X), inked.Max(f => f.R), DrawnSignReach * line.Size);
        return pw.Ops.Any(o => o.Kind == ContentOpKind.PathPaint && !o.Unseen && o.Fill is null && o.Urx - o.Llx >= DrawnSignLean
                               && o.Ury - o.Lly >= DrawnSignLeast * line.Size && o.Ury - o.Lly <= DrawnSignTallest * line.Size
                               && o.Llx >= from - reach && o.Urx <= to + reach && o.Lly >= line.Y - reach && o.Ury <= line.Y + line.Size + reach);
    }

    private static bool IsMathLine(PageAnalysisState pa, Line line)
    {
        if (line.Frags.Count == 0) return false;
        var (left, right) = ColumnBounds(pa, line);
        if (right - left > 0 && Width(line) >= FormulaMaxWidthShare * (right - left)) return false;
        var chars = line.Frags.Sum(f => f.Text.Count(c => !char.IsWhiteSpace(c)));
        if (chars == 0) return false;
        var math = line.Frags.Where(f => f.Font is not null && SafeRegex.IsMatch(MathFace, f.Font)).Sum(f => f.Text.Count(c => !char.IsWhiteSpace(c)));
        if (math >= FormulaMathShare * chars) return true;
        // (a paragraph's number opening the line, a note's number after a word, is no index: the line is prose)
        var inked = line.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).OrderBy(f => f.X).ToList();
        var raised = inked.Where(f => f.Size > 0 && f.Size <= FormulaRaisedSize * line.Size)
            .Count(f => !(RaisedNoteMark(line, f) && (inked.IndexOf(f) == 0 || SafeRegex.IsMatch(WordEnd, inked[inked.IndexOf(f) - 1].Text))));
        return raised >= FormulaRaisedFragments;
    }

    // A fragment ending in a word of a few letters, not a formula's variable.
    private static readonly Regex WordEnd = new(@"\p{L}{3,}\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexLimits.Timeout);

    // A sum's sign before its operand: times, plus, minus, divided by (the space between them may be no character).
    private static readonly Regex SumSign = new(@"^\s*[x\u00D7+\-\u2212\u2013\u00F7]\s*[\d.,$(]", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);
    // A sum's lines are at most this share of the text round them wide, and stand at most this many of their size apart; the
    // rule under its operand stands at most this share of the size under that line's baseline.
    private const double SumLineShare = 0.5;
    private const double SumPitchEms = 1.8;
    private const double SumRuleEms = 0.6;

    /// <summary>A sum set out in lines - a quantity, under it a sign and an operand with a rule under them, and
    /// the result under the rule - is one Formula stating its box, whatever paragraphs its lines had made: short
    /// lines set in from their column's edge, one under another.</summary>
    private static void MarkSums(PageAnalysisState pa, PageWork pw)
    {
        foreach (var rule in pw.Rules.Where(r => r.Horizontal && r.Drawn && !InFormulas(pw, r)))
        {
            // The operand's line: the text standing on the rule, across it, opening with a sign (the sign may
            // stand apart from the operand, a piece of its own).
            var on = BlocksOf(pa, l => l.Frags.Count > 0 && rule.At <= l.Baseline + 0.5 && l.Baseline - rule.At <= SumRuleEms * l.Size
                                       && l.MinX < rule.To && l.Frags[^1].R > rule.From).OrderBy(s => s.Line.MinX).ToList();
            if (on.Count == 0 || !SafeRegex.IsMatch(SumSign, string.Join(" ", on.Select(s => string.Concat(s.Line.Frags.Select(f => f.Text)))))) continue;
            var operand = on[^1];
            var sum = new List<(int Block, Line Line)>(on);
            // The lines over it and under it, as near as a sum's lines stand, each short and set in.
            foreach (var up in new[] { true, false })
            {
                var edge = operand.Line;
                while (BlockOf(pa, l => l.Frags.Count > 0 && !sum.Any(s => ReferenceEquals(s.Line, l)) && Math.Abs(l.Size - edge.Size) <= 0.5
                                        && (up ? l.Y > edge.Y : l.Y < edge.Y) && Math.Abs(l.Y - edge.Y) <= SumPitchEms * edge.Size
                                        && l.MinX < edge.Frags[^1].R + edge.Size * 8 && l.Frags[^1].R > edge.MinX - edge.Size * 8 && SumLine(pa, l)) is { } next)
                {
                    sum.Add(next);
                    edge = next.Line;
                    if (!up) break; // the result, one line under the rule
                }
            }
            // (a sign standing apart is a piece of the operand's line: the operand shows how the line is set)
            if (sum.Count < on.Count + 2 || !sum.Skip(on.Count - 1).All(s => SumLine(pa, s.Line))) continue;
            MakeFormula(pa, sum.Select(s => s.Line).ToList());
        }
    }

    // A fraction's numerator stands at most this many of its size over its bar, its denominator at most this many under
    // it; a fraction's lines, and the terms beside it, run to at most this share of the text round them.
    private const double FractionOverEms = 1.0;
    private const double FractionUnderEms = 1.6;
    private const double FractionLineShare = 0.85;
    // A term beside a fraction ends at most this many of its size before the fraction's bar.
    private const double FractionReachEms = 6.0;

    /// <summary>A fraction set out in lines - a short rule, text stacked over it and under it within its span - is one
    /// Formula with the terms standing level with it beside it (a multiplier, its sign), whatever paragraph its lines
    /// had joined.</summary>
    private static void MarkFractions(PageAnalysisState pa, PageWork pw)
    {
        foreach (var rule in pw.Rules.Where(r => r.Horizontal && r.Drawn && !InFormulas(pw, r)))
        {
            var length = rule.To - rule.From;
            // (a footnote's number raised at the margin stacks nothing: its line's text runs past the rule under the note above)
            bool Within(Line l) => l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text) && f.X >= rule.From - l.Size && f.R <= rule.To + l.Size
                                                   && !(f.Size <= l.Size - NoteMarkSizeStep && f.Base >= l.Baseline + NoteMarkRiseEms * l.Size));
            bool Short(Line l) => pa.lines.Any(o => o.Running == 0 && o.Frags.Count > 0 && Width(o) > 0 && Width(l) <= FractionLineShare * Width(o));
            var over = BlockOf(pa, l => Within(l) && l.Baseline > rule.At && l.Baseline - rule.At <= FractionOverEms * l.Size);
            var under = BlockOf(pa, l => Within(l) && l.Baseline < rule.At && rule.At - l.Baseline <= FractionUnderEms * l.Size);
            var widest = pa.lines.Where(l => l.Running == 0 && l.Frags.Count > 0).Select(Width).DefaultIfEmpty(0).Max();
            // (its lines may stand in paragraphs of their own - short lines in a justified column end theirs; the blocks
            // they stand in hold nothing else, or no formula is made)
            if (over is not { } top || under is not { } bottom || length > FractionLineShare * widest) continue;
            // The stacked lines over and under the bar, each within its span, a line's pitch apart.
            var stack = new List<Line> { top.Line, bottom.Line };
            foreach (var up in new[] { true, false })
            {
                var edge = up ? top.Line : bottom.Line;
                while (BlockOf(pa, l => Within(l) && !stack.Contains(l) && Math.Abs(l.Size - edge.Size) <= 0.5
                                        && (up ? l.Y > edge.Y : l.Y < edge.Y) && Math.Abs(l.Y - edge.Y) <= SumPitchEms * edge.Size) is { } next)
                {
                    stack.Add(next.Line);
                    edge = next.Line;
                }
            }
            // The terms level with the fraction: the lines standing between its top and its foot, over the bar or ending a
            // little before it (a multiplier and its sign; the text of a column beside stands further off).
            var (low, high) = (stack.Min(l => l.Y), stack.Max(l => l.Y + l.Size));
            var lines = BlocksOf(pa, l => l.Y >= low - 1 && l.Y + l.Size <= high + 1
                                          && (Within(l) || l.Frags[^1].R <= rule.From + l.Size && rule.From - l.Frags[^1].R <= FractionReachEms * l.Size))
                .Select(s => s.Line).Union(stack).ToList();
            if (!lines.All(Short)) continue;
            MakeFormula(pa, lines);
        }
    }

    // Text beside a fraction stands level with its bar when its middle is within this share of its size of the bar, and
    // is the fraction's line's when it stands this many of its size or nearer to what the formula holds already.
    private const double BarLevelShare = 0.3;
    private const double FormulaReachEms = 2.0;
    // The wider of a fraction's parts fills this share of its bar at the least.
    private const double FractionBarFill = 0.7;
    // A glyph's middle stands this share of its size over its baseline, its foot this share under it, its head this over.
    private const double GlyphMiddleShare = 0.25, GlyphFootShare = 0.25, GlyphHeadShare = 0.75;

    /// <summary>The formulas of a page set round fractions, each by its box: a short rule with text stacked over it and
    /// under it within its span - a fraction - and text standing level with the rule beside it, the line the fraction is
    /// a term of, with the fractions and the marks standing on in that line. Its pieces stand at many heights and starts,
    /// and read as columns of a table or as lines of their own; they are one formula's, and no table's - it takes two
    /// fractions to make such a grid. A fraction with
    /// nothing level beside it is none of these (a rule between a table's head and its first row has none), nor is one
    /// whose line runs as wide as the text round it, or one in a line that runs on past it.</summary>
    private static List<Aspose.Pdf.Rectangle> FractionFormulas(List<PageContentScan.Rule> rules, List<Line> lines, List<Line> page, double pageWidth)
    {
        var found = new List<Aspose.Pdf.Rectangle>();
        var marks = lines.SelectMany(l => l.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).Select(f => (Line: l, Frag: f))).ToList();
        if (marks.Count == 0) return found;
        static double Middle((double X, double R, string Text, double Y, double Base, double Size, string? Font) f) => f.Base + GlyphMiddleShare * f.Size;
        // A fraction's parts: what stands over the bar and under it, each wholly within its span.
        var bars = new List<(PageContentScan.Rule Rule, List<(Line Line, (double X, double R, string Text, double Y, double Base, double Size, string? Font) Frag)> Parts)>();
        // ... and the rules with text stacked so that fills less of them: no fraction to start a formula from, one of a
        // formula's standing on in its line (a letter of its parts drawn as a shape leaves its text short of the bar).
        var loose = new List<(PageContentScan.Rule Rule, List<(Line Line, (double X, double R, string Text, double Y, double Base, double Size, string? Font) Frag)> Parts)>();
        foreach (var rule in rules.Where(r => r.Horizontal && r.Drawn))
        {
            bool Spanned((double X, double R, string Text, double Y, double Base, double Size, string? Font) f)
                => (f.X + f.R) / 2 > rule.From && (f.X + f.R) / 2 < rule.To;
            var over = marks.Where(m => Spanned(m.Frag) && m.Frag.Base >= rule.At && m.Frag.Base - rule.At <= FractionOverEms * m.Frag.Size).ToList();
            var under = marks.Where(m => Spanned(m.Frag) && m.Frag.Base < rule.At && rule.At - m.Frag.Base <= FractionUnderEms * m.Frag.Size
                                         && m.Frag.Base + GlyphHeadShare * m.Frag.Size <= rule.At + BarLevelShare * m.Frag.Size).ToList();
            if (over.Count == 0 || under.Count == 0) continue;
            // (a rule through the text of its span strikes it out - revised prose, its lines one under the other - and is
            // no fraction's bar: a bar stands clear of what is over it)
            if (marks.Any(m => Spanned(m.Frag) && rule.At > m.Frag.Base && rule.At < m.Frag.Base + GlyphHeadShare * m.Frag.Size)) continue;
            if (over.Concat(under).Any(m => m.Frag.X < rule.From - m.Frag.Size / 2 || m.Frag.R > rule.To + m.Frag.Size / 2)) continue;
            // (a fraction's bar is as wide as the wider of its parts and a little over: a rule under a heading set over a
            // group of a table's columns runs the columns' width, well past the words on it and under it)
            static double Wide(List<(Line Line, (double X, double R, string Text, double Y, double Base, double Size, string? Font) Frag)> side) => side.Max(m => m.Frag.R) - side.Min(m => m.Frag.X);
            (Math.Max(Wide(over), Wide(under)) < FractionBarFill * (rule.To - rule.From) ? loose : bars).Add((rule, over.Concat(under).ToList()));
        }
        var taken = new HashSet<PageContentScan.Rule>();
        foreach (var seed in bars)
        {
            if (taken.Contains(seed.Rule)) continue;
            var own = new List<PageContentScan.Rule>();
            var held = new List<(Line Line, (double X, double R, string Text, double Y, double Base, double Size, string? Font) Frag)>();
            double left = seed.Rule.From, right = seed.Rule.To, low = double.MaxValue, high = double.MinValue;
            void Take((PageContentScan.Rule Rule, List<(Line Line, (double X, double R, string Text, double Y, double Base, double Size, string? Font) Frag)> Parts) bar)
            {
                own.Add(bar.Rule);
                (left, right) = (Math.Min(left, bar.Rule.From), Math.Max(right, bar.Rule.To));
                foreach (var part in bar.Parts.Where(p => !held.Contains(p)))
                {
                    held.Add(part);
                    (low, high) = (Math.Min(low, part.Frag.Base - GlyphFootShare * part.Frag.Size), Math.Max(high, part.Frag.Base + GlyphHeadShare * part.Frag.Size));
                }
            }
            Take(seed);
            for (var grown = true; grown;)
            {
                grown = false;
                foreach (var bar in bars.Concat(loose).Where(b => !own.Contains(b.Rule) && b.Rule.At >= low && b.Rule.At <= high
                                                    && b.Rule.From - right <= FormulaReachEms * b.Parts[0].Frag.Size && left - b.Rule.To <= FormulaReachEms * b.Parts[0].Frag.Size).ToList())
                {
                    Take(bar);
                    grown = true;
                }
                foreach (var mark in marks.Where(m => !held.Contains(m) && Middle(m.Frag) >= low && Middle(m.Frag) <= high
                                                      && m.Frag.X - right <= FormulaReachEms * m.Frag.Size && left - m.Frag.R <= FormulaReachEms * m.Frag.Size).ToList())
                {
                    held.Add(mark);
                    (left, right) = (Math.Min(left, mark.Frag.X), Math.Max(right, mark.Frag.R));
                    grown = true;
                }
            }
            taken.UnionWith(own);
            // (one fraction and the term beside it are read by their own rule, see MarkFractions: its parts make no grid)
            if (own.Count < 2) continue;
            // The line the fractions are terms of: text level with a bar, none of the fractions' parts.
            var parts = bars.Concat(loose).Where(b => own.Contains(b.Rule)).SelectMany(b => b.Parts).ToList();
            if (!held.Any(m => !parts.Contains(m) && own.Any(r => Math.Abs(Middle(m.Frag) - r.At) <= BarLevelShare * m.Frag.Size))) continue;
            var rows = held.Select(m => m.Line).Distinct().ToList();
            // (the text round it: as far across as the page's other lines stand, and no less than half the page - a page
            // whose prose is drawn, no text, has its formulas' lines alone, each as wide as the next)
            var round = page.Where(l => l.Running == 0 && l.Frags.Count > 0 && !rows.Contains(l)).ToList();
            var across = round.Count > 0 ? round.Max(l => l.Frags[^1].R) - round.Min(l => l.MinX) : 0;
            if (right - left > FractionLineShare * Math.Max(across, pageWidth / 2)) continue;
            if (rows.Any(l => l.Running != 0 || l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text) && !held.Any(m => ReferenceEquals(m.Line, l) && m.Frag.Equals(f))))) continue;
            found.Add(new Aspose.Pdf.Rectangle(left, low, right, high));
        }
        return found;
    }

    /// <summary>Whether a line is a formula's set round fractions (see <see cref="FractionFormulas"/>): its text stands
    /// within the formula's box.</summary>
    private static bool InFormulas(PageWork pw, Line line) => InFormulas(pw.Formulas, line);

    private static bool InFormulas(List<Aspose.Pdf.Rectangle> formulas, Line line)
        => formulas.Count > 0 && line.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text)) && formulas.Any(box => InFormula(line, box));

    private static bool InFormula(Line line, Aspose.Pdf.Rectangle box)
        => line.Frags.Where(f => !string.IsNullOrWhiteSpace(f.Text)).All(f => f.X >= box.LLX - PieceAlign && f.R <= box.URX + PieceAlign
               && f.Base + GlyphMiddleShare * f.Size >= box.LLY - PieceAlign && f.Base + GlyphMiddleShare * f.Size <= box.URY + PieceAlign);

    /// <summary>Each formula set round fractions (see <see cref="FractionFormulas"/>) is one Formula of the lines
    /// standing in its box, whatever paragraphs they had made.</summary>
    private static void MarkFractionFormulas(PageAnalysisState pa, PageWork pw)
    {
        foreach (var box in pw.Formulas)
        {
            var lines = BlocksOf(pa, l => l.Frags.Any(f => !string.IsNullOrWhiteSpace(f.Text)) && InFormula(l, box)).Select(s => s.Line).ToList();
            if (lines.Count > 0) MakeFormula(pa, lines);
        }
    }

    /// <summary>Whether a rule stands in a formula set round fractions, made whole already.</summary>
    private static bool InFormulas(PageWork pw, PageContentScan.Rule rule)
        => pw.Formulas.Any(box => rule.At >= box.LLY && rule.At <= box.URY && rule.From >= box.LLX - PieceAlign && rule.To <= box.URX + PieceAlign);

    // A delimiter drawn in pieces: its top pieces, and the bottom piece of each, in turn (a brace, a parenthesis, a bracket,
    // each opening and closing); it spans at most this many of its size.
    private const string DelimiterTops = "⎧⎫⎛⎞⎡⎤";
    private const string DelimiterBottoms = "⎩⎭⎝⎠⎣⎦";
    private const double DelimiterSpanEms = 4.0;
    // The pieces of one delimiter stand this near across (points).
    private const double PieceAlign = 1.0;

    /// <summary>Whether two pieces of a delimiter stand one over the other: their left edges, or their right ones, level
    /// (a piece's string may open or close with a space).</summary>
    private static bool SameColumn((double X, double R, string Text, double Y, double Base, double Size, string? Font) a,
        (double X, double R, string Text, double Y, double Base, double Size, string? Font) b)
        => Math.Abs(a.X - b.X) <= PieceAlign || Math.Abs(a.R - b.R) <= PieceAlign;

    /// <summary>A delimiter drawn in pieces - a brace's top over its middle over its bottom, one under another - holds
    /// the lines it spans together: one Formula of them, with the lines between beside it (the case a brace opens, and
    /// what it is defined as, set level with its middle), whatever paragraphs they had made.</summary>
    private static void MarkPiecedDelimiters(PageAnalysisState pa)
    {
        static bool Piece(string text, string pieces) => text.Trim() is { Length: 1 } t && pieces.Contains(t[0]);
        foreach (var (_, topLine) in BlocksOf(pa, l => l.Frags.Any(f => Piece(f.Text, DelimiterTops))).ToList())
        {
            foreach (var top in topLine.Frags.Where(f => Piece(f.Text, DelimiterTops)).ToList())
            {
                var bottomPiece = DelimiterBottoms[DelimiterTops.IndexOf(top.Text.Trim()[0])];
                var span = DelimiterSpanEms * topLine.Size;
                if (BlockOf(pa, l => l.Baseline < topLine.Baseline && topLine.Baseline - l.Baseline <= span
                                     && l.Frags.Any(f => f.Text.Trim() == bottomPiece.ToString() && SameColumn(f, top))) is not { } bottom)
                    continue;
                // The lines from the top piece's to the bottom piece's, beside the delimiter or right of it.
                var lines = BlocksOf(pa, l => l.Baseline <= topLine.Baseline + PieceAlign && l.Baseline >= bottom.Line.Baseline - PieceAlign
                                              && l.Frags.Count > 0 && l.Frags[^1].R > top.X - FractionReachEms * topLine.Size)
                    .Select(s => s.Line).Distinct().ToList();
                if (lines.Count >= 2) MakeFormula(pa, lines);
            }
        }
    }

    /// <summary>Makes one Formula of lines set out as a sum or a fraction, cutting them from the paragraphs they joined;
    /// nothing when they share a block with other lines they cannot be cut from.</summary>
    private static void MakeFormula(PageAnalysisState pa, List<Line> sum)
    {
        CutRound(pa, sum);
        var blocks = Enumerable.Range(0, pa.result.Count)
            .Where(i => pa.result[i].Lines is { } held && held.Any(l => sum.Any(s => ReferenceEquals(s, l)))).ToList();
        // Its lines are all of the blocks they stand in: a paragraph's other lines are no part of a sum.
        if (blocks.Count == 0 || blocks.Any(i => pa.result[i].Kind != BlockKind.Paragraph || pa.result[i].Links is { Count: > 0 }
                            || pa.result[i].Lines!.Any(l => !sum.Any(s => ReferenceEquals(s, l))))) return;
        var lines = sum.OrderByDescending(l => Math.Round(l.Baseline)).ThenBy(l => l.MinX).ToList();
        var first = pa.result[blocks[0]];
        foreach (var l in lines) l.BlockId = first.Id;
        first.Lines = lines;
        first.Formula = true;
        first.Y = lines[^1].Y;
        first.SortTop = lines[0].Y + lines[0].Size;
        first.Layout = SumLayout(pa, lines) with { SpaceBefore = first.Layout?.SpaceBefore ?? 0 };
        pa.result[blocks[0]] = first;
        pa.blockLines[blocks[0]] = lines;
        foreach (var i in blocks.Skip(1).Reverse())
        {
            pa.result.RemoveAt(i);
            pa.blockLines.RemoveAt(i);
        }
    }

    /// <summary>A paragraph running on into a sum's lines (the text before a column's break going on in lower
    /// case), or a sum's lines running on into a paragraph, is cut where the sum starts or ends.</summary>
    private static void CutRound(PageAnalysisState pa, List<Line> sum)
    {
        for (var i = pa.result.Count - 1; i >= 0; i--)
        {
            var b = pa.result[i];
            if (b.Kind != BlockKind.Paragraph || b.Links is { Count: > 0 } || b.Lines is not { } lines) continue;
            var held = lines.Count(l => sum.Any(s => ReferenceEquals(s, l)));
            if (held == 0 || held == lines.Count) continue;
            var tail = lines.Skip(lines.Count - held).All(l => sum.Any(s => ReferenceEquals(s, l)));
            if (!tail && !lines.Take(held).All(l => sum.Any(s => ReferenceEquals(s, l)))) continue;
            var cut = tail ? lines.Count - held : held;
            var (first, second) = (lines.GetRange(0, cut), lines.GetRange(cut, lines.Count - cut));
            b.Lines = first;
            b.Y = first[^1].Y;
            pa.result[i] = b;
            pa.blockLines[i] = first;
            var id = pa.run.NextBlockId++;
            foreach (var l in second) l.BlockId = id;
            pa.result.Insert(i + 1, new Block { Id = id, Kind = BlockKind.Paragraph, Y = second[^1].Y, SortTop = second[0].Y + second[0].Size,
                Lines = second, Layout = LayoutOf(pa, second) });
            pa.blockLines.Insert(i + 1, second);
        }
    }

    // A sum standing within this share of its size of the middle of the text round it is centred.
    private const double SumCentreEms = 0.5;

    /// <summary>How a sum stands across the text round it, as a whole: centred when its box stands midway across the
    /// widest line round it, else as far in from that line's start as its box starts.</summary>
    private static ParagraphLayout SumLayout(PageAnalysisState pa, List<Line> lines)
    {
        double left = lines.Min(l => l.MinX), right = lines.Max(l => l.Frags[^1].R), size = lines.Max(l => l.Size);
        var round = pa.lines.Where(l => l.Running == 0 && l.Frags.Count > 0 && !lines.Contains(l) && l.MinX <= left - size && l.Frags[^1].R >= right)
            .OrderByDescending(Width).FirstOrDefault();
        if (round is null) return new ParagraphLayout(null, 0, 0);
        var centred = Math.Abs((left + right) / 2 - (round.MinX + round.Frags[^1].R) / 2) <= Math.Max(SumCentreEms * size, EdgeToleranceFloor);
        return centred ? new ParagraphLayout(LS.AttributeName.TextAlign_Center, 0, 0) : new ParagraphLayout(null, Math.Round(left - round.MinX, 1), 0);
    }

    /// <summary>The first line the blocks hold that <paramref name="fits"/>, with its block's place; null for none.</summary>
    private static (int Block, Line Line)? BlockOf(PageAnalysisState pa, Func<Line, bool> fits)
        => BlocksOf(pa, fits).Cast<(int Block, Line Line)?>().FirstOrDefault();

    /// <summary>The lines the paragraphs hold that <paramref name="fit"/>, each with its block's place.</summary>
    private static IEnumerable<(int Block, Line Line)> BlocksOf(PageAnalysisState pa, Func<Line, bool> fit)
    {
        for (var i = 0; i < pa.result.Count; i++)
            if (pa.result[i].Kind == BlockKind.Paragraph && pa.result[i].Lines is { } lines)
                foreach (var l in lines.Where(l => fit(l)))
                    yield return (i, l);
    }

    /// <summary>Whether a line is as short as a sum's and set in: the page's text runs wider round it - a line
    /// starting further left and ending no sooner, the sum's line at most this share of it wide.</summary>
    private static bool SumLine(PageAnalysisState pa, Line line)
        => line.Frags.Count > 0 && pa.lines.Any(l => l.Running == 0 && l.Frags.Count > 0 && l.MinX <= line.MinX - line.Size
                                                     && l.Frags[^1].R >= line.Frags[^1].R && Width(line) <= SumLineShare * Width(l));

    /// <summary>The box a block's lines cover: left of its leftmost fragment to right of its
    /// rightmost, bottom of its lowest line to top of its highest.</summary>
    private static double[] LinesBox(List<Line> lines)
        => [Math.Round(lines.Min(l => l.MinX), 2), Math.Round(lines.Min(l => l.Y), 2),
            Math.Round(lines.Max(l => l.Frags.Count > 0 ? l.Frags[^1].R : l.MinX), 2), Math.Round(lines.Max(l => l.Y + l.Size), 2)];
}
