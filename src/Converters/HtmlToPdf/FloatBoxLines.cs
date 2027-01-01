using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>One inline item of a run: a word, a space, an inline margin spacer, a forced break,
    /// or a box (an inline-block or a control).</summary>
    private sealed class FbItem
    {
        public string Text = "";
        public FbStyle St = null!;
#pragma warning disable S3218 // data-only nested type: its members are always reached through an instance
        public double Adv, Above, Below;
        public double X;                                        // pen offset in its line, set at flush
        public bool IsSpace, IsBreak, IsSpacer, VAlignTop;
        public bool BreakAfter;                                 // a piece of a word ending in a hyphen: the line may break after it
        public FbBox? Box;
        public FbInlineFrame? Frame;                            // a spacer at a framed element's start or end (FloatBoxInlineFrame.cs)
        public bool FrameStart, FrameEnd;
#pragma warning restore S3218
        public bool IsContent => !IsSpace && !IsBreak && !IsSpacer;
        public static FbItem Break() => new() { IsBreak = true, St = new FbStyle() };
        public static FbItem Spacer(double adv, FbStyle st) => new() { IsSpacer = true, Adv = adv, St = st };
    }

    private sealed class FbLine
    {
#pragma warning disable S3218 // data-only nested type: its members are always reached through an instance
        public double X, Y, W, Above, Below;                    // X = segment left, W = segment width
        public List<FbItem> Items = new();
        public double Height => Above + Below;
        public double Advance;                                  // the items' total advance
#pragma warning restore S3218
    }

    /// <summary>The line box of a size in a face in px: the declared line height, else the hhea
    /// line rounded to whole px.</summary>
    private static double FbLineBoxPx(FbState fb, FbStyle st)
    {
        if (st.LineHeightPx > 0) return st.LineHeightPx;
        if (st.LineHeightFactor > 0) return st.LineHeightFactor * st.Px;
        var m = FbStyleMetrics(fb, st);
        return Math.Round(st.Px * m.line, MidpointRounding.AwayFromZero);
    }

    /// <summary>The hhea metrics of a style's face: one of the sheet's own, else the built-in measuring face.</summary>
    private static (double asc, double desc, double line) FbStyleMetrics(FbState fb, FbStyle st)
        => st.Own is { } own ? FbOwnMetrics(own) : FbFaceMetrics(fb, st.MeasureFace);

    /// <summary>The baseline's distance below the line box top, in pt: half the leading over the
    /// ascent + descent, plus the ascent.</summary>
    private static double FbAbovePt(FbState fb, FbStyle st)
    {
        var m = FbStyleMetrics(fb, st);
        var l = FbLineBoxPx(fb, st);
        return ((l - (m.asc + m.desc) * st.Px) / 2 + m.asc * st.Px) * FbPxPt;
    }

    private static double FbBelowPt(FbState fb, FbStyle st) => FbLineBoxPx(fb, st) * FbPxPt - FbAbovePt(fb, st);

    private static double FbMeasure(FbStyle st, string text)
    {
        if (text.Length == 0) return 0;
        if (st.Own is { } own) return FbMeasureOwn(own, text, st.Pt);
        return MeasureFaceText(st.MeasureFace, text, st.Pt);
    }

    /// <summary>Add a text node to the run as words and spaces (entities decoded, whitespace
    /// collapsed; a no-break space stays inside its word).</summary>
    private static void FbAddText(FbState fb, List<FbItem> run, string raw, FbStyle st)
    {
        var text = SafeRegex.Replace(DecodeEntities(raw), "[ \\t\\r\\n]+", " ");
        if (text.Length == 0) return;
        if (st.Uppercase) text = text.ToUpperInvariant();
        var above = FbAbovePt(fb, st);
        var below = FbBelowPt(fb, st);
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == ' ')
            {
                run.Add(new FbItem { Text = " ", St = st, IsSpace = true, Adv = FbMeasure(st, " "), Above = above, Below = below });
                i++;
                continue;
            }
            var j = i;
            while (j < text.Length && text[j] != ' ') j++;
            var word = text[i..j];
            if (st.Own is { } own && FbFaceLacksGlyphs(own, word)) FbAddFallbackSegments(fb, run, word, st, own, above, below);
            else FbAddWord(run, word, st, above, below);
            i = j;
        }
    }

    /// <summary>A word goes to the run whole, or - when it holds a hyphen between two letters or digits
    /// (`mutual-fund`, a long address, a dialled number) - as the pieces a line may break between, each
    /// ending in its hyphen, as a browser breaks it. The pieces' advances are differences of the word's own running width, so a word no line
    /// breaks is as wide, and is set, as it was whole.</summary>
    private static void FbAddWord(List<FbItem> run, string word, FbStyle st, double above, double below)
    {
        var from = 0;
        var before = 0.0;
        for (var k = 1; k + 1 < word.Length; k++)
        {
            if (word[k] != '-' || !char.IsLetterOrDigit(word[k - 1]) || !char.IsLetterOrDigit(word[k + 1])) continue;
            var upTo = FbMeasure(st, word[..(k + 1)]);
            run.Add(new FbItem { Text = word[from..(k + 1)], St = st, Adv = upTo - before, Above = above, Below = below, BreakAfter = true });
            from = k + 1;
            before = upTo;
        }
        run.Add(new FbItem { Text = word[from..], St = st, Adv = FbMeasure(st, word) - before, Above = above, Below = below });
    }

    private static bool FbRunHasContent(List<FbItem> run)
    {
        foreach (var it in run) if (it.IsContent) return true;
        return false;
    }

    /// <summary>Does the run make lines: content, or - under the column claim - a line break, each of which ends a
    /// line box of the strut's height (`table<br><br>table` stands two lines apart, as browsers set it).</summary>
    private static bool FbRunMakesLines(FbState fb, List<FbItem> run) => FbRunHasContent(run) || (fb.columns && run.Exists(it => it.IsBreak));

    /// <summary>Flush the run as lines at the cursor: each line takes the free segment beside the
    /// floats crossing its top, wraps greedily on the words (never inside a no-break run), stands on
    /// the block's strut with its items' own extents, aligns per the block's text-align, and a line
    /// that would straddle the page band moves to the next sheet.</summary>
    private static void FbFlushRun(FbState fb, FbBox box, List<FbItem> run, double cx, double cw, ref double cursor, FbBfc bfc)
    {
        if (run.Count == 0) return;
        var items = new List<FbItem>(run);
        run.Clear();
        if (!FbRunMakesLines(fb, items)) return;
        var strutAbove = FbAbovePt(fb, box.St);
        var strutBelow = FbBelowPt(fb, box.St);
        var pos = 0;
        while (pos < items.Count)
        {
            while (pos < items.Count && items[pos].IsSpace) pos++;
            if (pos >= items.Count) break;
            if (items[pos].IsBreak) { pos++; cursor += strutAbove + strutBelow; continue; }
            var (s0, s1) = bfc.Segment(cursor, cx, cw);
            var lineW = s1 - s0;
            var end = FbLineEnd(items, pos, lineW, box.St.Nowrap, fb.columns);
            if (end == pos) end = pos + 1;
            if (FbItemsAdvance(items, pos, end) > lineW + FbEpsilon && s1 - s0 < cw - FbEpsilon)
            {
                // the line does not fit beside the floats (a no-wrap line included): it drops
                // below the next float bottom; only a line the container itself cannot hold overflows
                var next = bfc.NextBottom(cursor);
#pragma warning disable S1244 // double.MaxValue is the none-found seed, only ever copied - exact on purpose
                if (next != double.MaxValue) { cursor = next; continue; }
#pragma warning restore S1244
            }
            // (quirks: a line holding only replaced boxes has no strut - the block is exactly the box)
            var strutless = fb.quirks && !FbLineHasText(items, pos, end);
            var line = FbBuildLine(items, pos, end, s0, lineW, strutless ? 0 : strutAbove, strutless ? 0 : strutBelow, box.St.Align, fb.columns);
            var pageBottom = FbPageBottom(fb, FbPageOf(fb, cursor).page);
            if (cursor < pageBottom - FbEpsilon && cursor + line.Height > pageBottom + FbEpsilon && line.Height <= fb.laterPageStep)
            {
                cursor = pageBottom;
                continue;
            }
            line.Y = cursor;
            FbSeatBoxes(line);
            box.Lines.Add(line);
            cursor += line.Height;
            pos = end;
            // (the column claims: the spaces a line ends on hang - a break after them ends this line, not one of its own)
            while (fb.columns && pos < items.Count && items[pos].IsSpace) pos++;
            while (pos < items.Count && items[pos].IsBreak) { pos++; if (pos >= items.Count || items[pos].IsBreak) cursor += strutAbove + strutBelow; }
        }
    }

    /// <summary>Does the line's span of items carry any text (a word, not a box)?</summary>
    private static bool FbLineHasText(List<FbItem> items, int pos, int end)
    {
        for (var i = pos; i < end && i < items.Count; i++)
            if (items[i].IsContent && items[i].Box is null) return true;
        return false;
    }

    private static double FbItemsAdvance(List<FbItem> items, int pos, int end)
    {
        var x = 0.0;
        var last = end - 1;
        while (last > pos && items[last].IsSpace) last--;
        for (var i = pos; i <= last; i++) x += items[i].Adv;
        return x;
    }

    /// <summary>The index after the last item of a line starting at pos in a width: words and the
    /// spaces between them, stopping before the first word that would overflow (a break ends the line).</summary>
    private static int FbLineEnd(List<FbItem> items, int pos, double lineW, bool nowrap, bool dashStaysWithWord = false)
    {
        var x = 0.0;
        var end = pos;
        for (var i = pos; i < items.Count; i++)
        {
            var it = items[i];
            if (it.IsBreak) break;
            if (it.IsSpace) { x += it.Adv; continue; }
            // (the column claim: a spaced dash never opens a line - the word before it goes down with it)
            var needed = it.Adv + (dashStaysWithWord ? FbTrailingDashAdvance(items, i) : 0) + FbUnspacedTailAdvance(items, i);
            // (text set against text with no space between - `9.9<span>%</span>` - offers no break: the piece
            // goes down whole, or overflows whole)
            var unspaced = i > pos && FbIsText(items[i - 1]) && FbIsText(it) && !items[i - 1].BreakAfter;
            if (!nowrap && end > pos && !unspaced && x + needed > lineW + FbEpsilon && it.Text != FbSpacedDash) break;
            x += it.Adv;
            end = i + 1;
        }
        return end;
    }

    private const string FbSpacedDash = "-";

    private static bool FbIsText(FbItem it) => it.IsContent && it.Box is null;

    /// <summary>The advance of the text that follows a word with no space between them (the next inline's first
    /// word), which the word carries to its line.</summary>
    private static double FbUnspacedTailAdvance(List<FbItem> items, int word)
    {
        var adv = 0.0;
        if (!FbIsText(items[word])) return adv;
        // (up to the next place the line may break: a piece that ends in a word's hyphen carries no tail)
        for (var i = word + 1; i < items.Count && FbIsText(items[i]) && !items[i - 1].BreakAfter; i++) adv += items[i].Adv;
        return adv;
    }

    /// <summary>The advance of a spaced dash that follows a word (the space and the dash), zero without one.</summary>
    private static double FbTrailingDashAdvance(List<FbItem> items, int word)
    {
        if (word + 2 >= items.Count || !items[word + 1].IsSpace || items[word + 2].Text != FbSpacedDash || items[word + 2].Box is not null) return 0;
        return items[word + 1].Adv + items[word + 2].Adv;
    }

    /// <summary>Build a line from the items: the pens, the strut and the items' extents (a
    /// top-aligned box only deepens the line), the alignment shift.</summary>
    private static FbLine FbBuildLine(List<FbItem> items, int pos, int end, double x0, double lineW, double strutAbove, double strutBelow, string align, bool startWhenOverfull = false)
    {
        var line = new FbLine { X = x0, W = lineW, Above = strutAbove, Below = strutBelow };
        var last = end - 1;
        while (last > pos && items[last].IsSpace) last--;
        var x = 0.0;
        var topHeight = 0.0;
        for (var i = pos; i <= last; i++)
        {
            var it = items[i];
            it.X = x;
            x += it.Adv;
            line.Items.Add(it);
            if (it.VAlignTop) { topHeight = Math.Max(topHeight, it.Above + it.Below); continue; }
            line.Above = Math.Max(line.Above, it.Above);
            line.Below = Math.Max(line.Below, it.Below);
        }
        if (topHeight > line.Height) line.Below = topHeight - line.Above;
        line.Advance = x;
        var slack = lineW - x;
        // (the column claim: a line too long for its box starts at its start edge and overflows the end, as CSS aligns it)
        if (startWhenOverfull && slack < 0) slack = 0;
        var shift = align switch { "center" => slack / 2, "right" => slack, _ => 0 };
        if (shift != 0) foreach (var it in line.Items) it.X += shift;
        return line;
    }

    /// <summary>Seat the run's boxes (inline-blocks, controls) on the built line: a top-aligned box's
    /// margin top on the line top, any other's baseline on the line's, moved from the origin they
    /// were laid out at.</summary>
    private static void FbSeatBoxes(FbLine line)
    {
        foreach (var it in line.Items)
        {
            if (it.Box is not { } b) continue;
            var dx = line.X + it.X + b.P.Margin.L - b.X;
            var dy = (it.VAlignTop ? line.Y : line.Y + line.Above - it.Above) + b.P.Margin.T - b.Y;
            FbShift(b, dx, dy);
        }
    }

    private static void FbShift(FbBox box, double dx, double dy)
    {
        box.X += dx; box.Y += dy;
        foreach (var l in box.Lines) { l.X += dx; l.Y += dy; }
        foreach (var k in box.Kids) FbShift(k, dx, dy);
        if (box.Grid is { } g) g.Shift(dx, dy);
    }
}
