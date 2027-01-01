using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextAbsorber
{
    /// <summary>Whether a kern of a letter-tracked single-glyph array is a word gap: a kern that moves the pen
    /// FORWARD, at least 130 beyond the array's tracking, and - where the tracking is tight (negative) - past a
    /// floor that grows with it. Measured on Helvetica pages of five words set in per-glyph arrays: a gap
    /// reads as a space from 150 with no tracking, 163 under -1.87, 190 under -20, 235 under -50 and 280 under
    /// -80; a flat floor of 250 lost the 243 gaps a TeX page sets its words apart by. A positive kern backs the
    /// pen up and never opens a gap: a Type3 font of unit widths carves every glyph's real advance out of its em
    /// with one, and the shallower back-ups of its wide glyphs are no word breaks.</summary>
    internal static bool TrackedKernIsWordGap(double adj, double trackingMedian) =>
        adj < 0
        && adj - trackingMedian <= -130
        && (trackingMedian >= 0 || adj <= TrackedGapSlope * trackingMedian - TrackedGapFloor);

    /// <summary>Whether a kern that moves the pen forward only gives back what a tight character spacing took after the
    /// glyph before it: that glyph's end is not passed, so the two glyphs touch and no word gap opens (a justified
    /// line squeezed by -0.233 Tc, its syllables set 0.165 apart again by their kerns).</summary>
    internal static bool KernOnlyGivesBackSpacing(double adj, double charSpacing, double fontSize) =>
        charSpacing < 0 && adj < 0 && fontSize > 0 && -adj * fontSize / 1000.0 + charSpacing <= 0;

    private const double TrackedGapSlope = 1.5;
    private const double TrackedGapFloor = 160;

    /// <summary>The assembled run joins the extracted text: a line-leading pad is remembered, an RTL run re-homes it, a duplicate stack replaces its occluded victim.</summary>
    private void AppendShowTextArrayRun(ExtractState xs, ShowTextArrayState tj)
    {
        tj.tjIsLeadingPos = _text.Length == 0 || _text[^1] == '\n';
        tj.tjAllSpace = tj.tjText.Length > 0 && tj.tjText.Trim().Length == 0;
        if (tj.tjAllSpace && tj.tjIsLeadingPos)
        {
            // A line-leading whitespace run is a grid citizen: emit it
            // (placeholder space glyphs form pure-pad lines in the
            // output). Remember its Y so a following RTL run
            // on the same line can still re-home the pad to its logical
            // end (the appended space also guards the re-home branch's
            // "text doesn't end with a space" check below).
            xs.pendingReorderSpaceY = xs.tmY;
            AppendShowText(tj.tjText);
        }
        else
        {
            if (!double.IsNaN(xs.pendingReorderSpaceY))
            {
                if (System.Math.Abs(xs.tmY - xs.pendingReorderSpaceY) > 1.0)
                    xs.pendingReorderSpaceY = double.NaN;              // different line: drop the orphan
                else if (tj.tjText.Length > 0 && Aspose.Pdf.Text.BidiReorderer.IsRtlChar(tj.tjText[0])
                         && _text.Length > 0 && _text[^1] != ' ')
                {
                    _text.Append(' ');                             // re-home before the first RTL run
                    xs.pendingReorderSpaceY = double.NaN;
                }
            }
            if (tj.tjText.Length > 0)
            {
                var tjPageScale = Math.Abs(xs.tmRotated ? xs.tmA : xs.tmAr);
                double[]? tjCharXs = null;
                if (tj.tjRelValid && tj.tjRel.Count == tj.tjText.Length)
                {
                    tjCharXs = new double[tj.tjRel.Count];
                    for (var ri = 0; ri < tj.tjRel.Count; ri++)
                        tjCharXs[ri] = tj.tjRel[ri] * tjPageScale;
                }
                var reversed = !tj.clipping && IsPureRtlRun(tj.tjText);
                _pageRunSpans.Add(new RunSpan(_text.Length, tj.tjText.Length,
                    xs.tmRotated ? RotatedRunX(xs)
                              : xs.tmE + (xs.tx - xs.tlmX) * xs.tmAr,
                    tj.tjWidth * tjPageScale,
                    reversed,
                    tjCharXs,
                    Drawn: DrawnBeside(tj.tjText, tj.drawnText!, reversed)));
            }
            if (!xs.tmRotated && xs.searchRect is null && !xs.rawInlineScripts
                && tj.tjText.Trim().Length > 0)
                xs.dedupPrevOffset = _text.Length;
            AppendShowText(tj.tjText);
        }
    }

    /// <summary>The run's glyph cells on the page grid, in the rotated and the upright axes.</summary>
    private void MarkShowTextArrayCells(ExtractState xs, ShowTextArrayState tj)
    {
        if (xs.tmRotated && !_pageRotDominant && _pageCellWidth > 0 && !tj.clipping
            && tj.tjRelValid && tj.tjRel.Count == tj.tjText.Length
#pragma warning disable S2692 // a match at index 0 is deliberately excluded here
            && tj.tjText.IndexOf(' ') > 0)
#pragma warning restore S2692
        {
            var rsb = new StringBuilder(tj.tjText.Length + 8);
            var ci2 = 0;
            while (ci2 < tj.tjText.Length)
            {
                if (tj.tjText[ci2] != ' ') { rsb.Append(tj.tjText[ci2]); ci2++; continue; }
                var n2 = 0;
                while (ci2 + n2 < tj.tjText.Length && tj.tjText[ci2 + n2] == ' ') n2++;
                var after2 = ci2 + n2;
                if (after2 >= tj.tjText.Length) { rsb.Append(' ', n2); break; }
                var target2 = (int)Math.Floor(Math.Abs(tj.tjRel[after2] * xs.tmA) / _pageCellWidth);
                rsb.Append(' ', Math.Min(200, Math.Max(n2 + 1, target2 - rsb.Length)));
                ci2 = after2;
            }
            if (rsb.Length != tj.tjText.Length)
            {
                tj.tjText = rsb.ToString();
                tj.tjRelValid = false; // char↔pen map no longer 1:1
            }
        }
        // UPRIGHT pure pages: an in-string space whose rendered advance
        // is a genuine column jump (> 1 em — e.g. a Tw-inflated table
        // gap, "( AIRCASTLE )" under Tw 1.1296) pads the following
        // glyph to its grid column, exactly as the intra-TJ kern rule
        // does; ordinary word spaces (0.2–0.6 em) stay single.
        if (!xs.tmRotated && _pageCellWidth > 0 && !tj.clipping
            && tj.tjRelValid && tj.tjRel.Count == tj.tjText.Length
            && tj.tjText.IndexOf(' ') >= 0)
        {
            var usb = new StringBuilder(tj.tjText.Length + 8);
            var ui = 0;
            var changed = false;
            while (ui < tj.tjText.Length)
            {
                if (tj.tjText[ui] != ' ') { usb.Append(tj.tjText[ui]); ui++; continue; }
                var n3 = 0;
                while (ui + n3 < tj.tjText.Length && tj.tjText[ui + n3] == ' ') n3++;
                var after3 = ui + n3;
                if (after3 >= tj.tjText.Length) { usb.Append(' ', n3); break; }
                var gapAdv = tj.tjRel[after3] - tj.tjRel[ui];
                if (gapAdv > xs.fontSize * xs.horizScale && !KernFollowsWordSpace(tj, tj.tjRel[ui], tj.tjRel[after3]))
                {
                    var penAfter = xs.tmE + (xs.tx + tj.tjRel[after3] - xs.tlmX) * xs.tmAr;
                    var pad3 = ColumnSpaces(gapAdv, 0, penAfter,
                        tj.leadingSpaces + usb.Length, n3);
                    usb.Append(' ', Math.Min(200, pad3));
                    if (pad3 != n3) changed = true;
                }
                else usb.Append(' ', n3);
                ui = after3;
            }
            if (changed)
            {
                tj.tjText = usb.ToString();
                tj.tjRelValid = false; // char↔pen map no longer 1:1
            }
        }
    }

    /// <summary>Whether the gap between two pen positions was opened by a kern after a word's drawn space.</summary>
    private static bool KernFollowsWordSpace(ShowTextArrayState tj, double from, double to) =>
        tj.wordSpaceKerns is { } kerns && kerns.Exists(k => k >= from && k <= to);

    /// <summary>Whether the spaces ending the array's text so far end a word drawn since its last
    /// word-breaking kern: a space standing alone between two column gaps (a blank cell) ends none.</summary>
    private static bool DrewWordBefore(System.Text.StringBuilder buf, int wordStart)
    {
        var i = buf.Length - 1;
        while (i >= 0 && buf[i] == ' ') i--;
        return i >= wordStart;
    }

    /// <summary>One item of the array: a string is decoded, measured and buffered; a number kerns the pen.</summary>
    private bool ShowTextArrayItem(ExtractState xs, ShowTextArrayState tj, PdfObject item)
    {
        if (item is PdfString tjS)
        {
            ShowTextArrayString(xs, tj, tjS);
        }
        else
        {
            KernShowTextArrayNumber(xs, tj, item);
        }
        return true;
    }

    /// <summary>Whether a kern stands next to a CJK character - the last one the array drew before it or the first
    /// the next string draws. Such text sets no spaces between its words, and no word gap opens at a
    /// kern beside one however wide: a letter-spaced heading of ideographs reads as one word.</summary>
    private static bool KernBordersCjk(ExtractState xs, ShowTextArrayState tj)
    {
        if (tj.tjBuf.Length > 0 && TextFragmentAbsorber.IsCjk(tj.tjBuf[^1])) return true;
        if (tj.tjNextItem is not PdfString next) return false;
        var decoded = DecodeString(next.Value, xs.currentToUnicode, xs.currentFontDict, xs.reader);
        return decoded.Length > 0 && TextFragmentAbsorber.IsCjk(decoded[0]);
    }

    /// <summary>Whether the array's glyphs are set right to left by their character spacing: a spacing that takes the
    /// pen back more than half an em after each glyph, the kerns between them positioning glyphs that touch (a
    /// Hebrew name drawn "[(!\") -358 (#) -485 ($)] TJ" under -1.15 Tc). Its kerns open no word gap; its words are
    /// set apart by spaces drawn as text.</summary>
    private static bool DrawnBackwardByCharSpacing(ExtractState xs) =>
        xs.fontSize > 0 && xs.charSpacing < -BackwardCharSpacingEm * Math.Abs(xs.fontSize);

    /// <summary>A character spacing that takes the pen back more than this many ems sets glyphs right to left.</summary>
    private const double BackwardCharSpacingEm = 0.5;

    /// <summary>A number between the strings kerns the pen and, when the gap is wide enough, becomes a space.</summary>
    private void KernShowTextArrayNumber(ExtractState xs, ShowTextArrayState tj, PdfObject item)
    {
        var adj = GetNumber(item);
        tj.tjDbg?.Append('(').Append(adj.ToString("F0")).Append(')');
        var advance = -adj * xs.fontSize / 1000.0;
        tj.tjWidth += advance;
        var kernGapStart = tj.tjWidth - advance;
        // Any kern beyond the classic −190 word-break threshold
        // separates (incl. Pure-grid column jumps in letter-tracked
        // single-glyph arrays, e.g. an 11-piece row with a −9711
        // column hop); the −130 rule EXTENDS the reach for
        // armed shapes only.
        var tjKernBreaks = tj.tjPositioningArray
            ? adj - tj.tjDeepMedian <= -130
            : adj < -190 || (tj.tjSynthArmed && adj <= -130)
              || (!double.IsNaN(tj.tjLtrackMedian) && TrackedKernIsWordGap(adj, tj.tjLtrackMedian));
        var givesBackSpacing = KernOnlyGivesBackSpacing(adj, xs.charSpacing, xs.fontSize);
        if (tjKernBreaks && (givesBackSpacing || KernLandsOnDrawnInk(xs, tj) || KernBordersCjk(xs, tj) || DrawnBackwardByCharSpacing(xs))) tjKernBreaks = false;
        var kernAfterSpace = tj.tjBuf.Length > 0 && tj.tjBuf[^1] == ' ';
        // Grid-pad only genuine column jumps (≥ ~1 em). A word-space
        // kern (0.2–0.6 em) stays a single space — proportional prose
        // output columns drift from ink columns, and padding to the
        // grid there sprays spaces mid-sentence.
        var gridKernPad = _pageCellWidth > 0 && !tj.clipping && advance > xs.fontSize;
        // A drawn space before the kern suppresses the single word
        // space, but a GRID column jump still pads to its target
        // column — the drawn space merely counts as one emitted
        // char toward it ("( )-1129.6(NAME)" lands NAME at the
        // same column as "(*)-1129.6(NAME)"). Not after the space
        // that ends a word of the same array: "(Put)( )-15000(=)"
        // reads "Put =", the kern however wide adding nothing.
        var kernAfterWordSpace = kernAfterSpace && DrewWordBefore(tj.tjBuf, tj.lastBreakAt);
        if (kernAfterWordSpace) (tj.wordSpaceKerns ??= new List<double>()).Add(kernGapStart);
        if (tjKernBreaks && (!kernAfterSpace || gridKernPad && !kernAfterWordSpace))
        {
            // Under the Pure grid a large intra-TJ kern is a column
            // gap like any other: pad to the grid column of the pen
            // position after the kern, not a single word space.
            var pad = kernAfterSpace ? 0 : 1;
            if (gridKernPad)
            {
                // Same absolute floor grid as ColumnSpaces — the kern pen
                // sits at the target glyph's left edge; floor quantisation
                // assigns boundary glyphs to the lower column by itself.
                var penPageX = xs.tmRotated
                                   ? xs.tmOriginX + (xs.tx + tj.tjWidth - xs.tmOriginX) * xs.tmA + xs.localCmTx
                                   : xs.tmE + (xs.tx + tj.tjWidth - xs.tlmX) * xs.tmAr;
                pad = ColumnSpaces(advance, 0, penPageX, tj.leadingSpaces + tj.tjBuf.Length,
                    kernAfterSpace ? 0 : 1);
                if (GridDebug)
                    Console.Error.WriteLine($"[tjkern] pen={penPageX:F2} col={(penPageX - _pageMinX) / _pageCellWidth:F3} pad={pad} buf='{tj.tjBuf}'");
            }
            for (var k = 0; k < pad; k++)
            {
                tj.tjBuf.Append(' ');
                if (tj.tjRelValid) tj.tjRel.Add(kernGapStart);
            }
        }
        if (tjKernBreaks) tj.lastBreakAt = tj.tjBuf.Length;
        if (tj.clipping)
        {
            // The synthesized word space sits at the current pen; emit it
            // only when that point is inside the rectangle (advance-axis
            // position: page X upright, page Y sideways).
            if ((tj.tjPositioningArray
                ? adj - tj.tjDeepMedian <= -130
                : adj < -190 || (tj.tjSynthArmed && adj <= -130)
                  || (!double.IsNaN(tj.tjLtrackMedian) && TrackedKernIsWordGap(adj, tj.tjLtrackMedian)))
                && !givesBackSpacing && !KernBordersCjk(xs, tj))
            {
                // Under LimitToPageBounds with no caller rectangle, searchRect
                // is null while clipping is driven by the page-bounds clipRect; fall
                // back to it so the in-window test doesn't dereference null.
                var win = xs.searchRect ?? xs.clipRect!;
                var inWindow = tj.clipRot
                    ? xs.tmF + (tj.clipPen - xs.tlmX) * xs.tmBr is var pY
                        && pY >= win.LLY && pY <= win.URY
                    : xs.tmOriginX + (tj.clipPen - xs.tmOriginX) * xs.tmA + xs.localCmTx is var pX
                        && pX >= win.LLX && pX <= win.URX;
                if (inWindow && (tj.clipBuf!.Length == 0 || tj.clipBuf[^1] != ' '))
                    tj.clipBuf.Append(' ');
            }
            tj.clipPen += advance;
        }
    }

    /// <summary>One string of the array: decoded, measured, clipped to the search rectangle and buffered.</summary>
    private void ShowTextArrayString(ExtractState xs, ShowTextArrayState tj, PdfString tjS)
    {
        tj.hadString = true;
        var tjDecoded = NormalizeDecoded(DecodeString(tjS.Value, xs.currentToUnicode, xs.currentFontDict, xs.reader), foldNbsp: xs.searchRect is null);
        tj.tjDbg?.Append('\'').Append(tjDecoded).Append('\'');
        if (!tj.clipping)
            KeepDrawnOrder(tj, tj.tjBuf, tjDecoded, InDrawnOrder(tjDecoded, tjS.Value, xs.currentToUnicode, xs.currentFontDict, xs.reader, foldNbsp: xs.searchRect is null));
        tj.tjBuf.Append(tjDecoded);
        var tjItemW = ((xs.currentMetrics?.MeasureString(tjS.Value, xs.fontSize)
                   ?? (xs.fontSize * 0.5 * tjS.Value.Length)) + SpacingAdvance(xs, tjS.Value)) * xs.horizScale;
        if (tj.tjRelValid)
        {
            var itemRel = BuildCharXs(tjS.Value, xs.currentMetrics, xs.fontSize,
                xs.horizScale, tjDecoded.Length, xs.charSpacing, xs.wordSpacing);
            if (itemRel is not null)
                foreach (var r in itemRel) tj.tjRel.Add(tj.tjWidth + r);
            else if (tjDecoded.Length > 0)
            {
                // Uniform fallback for this sub-string only.
                var step = tjItemW / tjDecoded.Length;
                for (var ri = 0; ri < tjDecoded.Length; ri++)
                    tj.tjRel.Add(tj.tjWidth + step * ri);
            }
        }
        // Invisible (Tr 3) strings of an array are runs of the hOCR overlay too, each at its pen
        // position in the array - as the Tj path captures its single string.
        if (_collectOcrRuns && xs.textRenderMode == 3 && tjDecoded.Length > 0)
            _ocrRuns.Add((tjDecoded, xs.tmOriginX + (xs.tx + tj.tjWidth - xs.tmOriginX) * xs.tmA + xs.localCmTx,
                xs.tmY, xs.fontSize, tjItemW));
        tj.tjWidth += tjItemW;
        tj.tjInkWidth = Math.Max(tj.tjInkWidth, tj.tjWidth);
        if (tj.clipRot)
            tj.clipPen = AppendClippedRunRot(xs, tj.clipBuf!, tjS.Value, tj.clipPen);
        else if (tj.clipping)
        {
            var (kept, pen) = ClipArrayString(xs, tj, tjS.Value, xs.currentToUnicode);
            if (DrawnOrderMapOf(xs.currentToUnicode) is { } drawnMap)
                KeepDrawnOrder(tj, tj.clipBuf!, kept, ClipArrayString(xs, tj, tjS.Value, drawnMap).Text);
            tj.clipBuf!.Append(kept);
            tj.clipPen = pen;
        }
    }

    /// <summary>The glyphs of one string of the array that fall inside the clip rectangle, read by
    /// <paramref name="toUnicode"/>, and the pen after the string.</summary>
    private (string Text, double Pen) ClipArrayString(ExtractState xs, ShowTextArrayState tj, byte[] bytes, Dictionary<int, string>? toUnicode)
    {
        var kept = new StringBuilder();
        var (pen, _) = AppendClippedRun(kept, bytes, toUnicode, xs.currentFontDict,
            xs.reader, xs.currentMetrics, xs.fontSize, xs.horizScale,
            xs.clipRect!, xs.tmOriginX, xs.tmA, xs.localCmTx, xs.cmLa, tj.clipPen, xs.charSpacing, xs.wordSpacing, xs.blankClip,
            dropLeadingSpaces: xs.searchRect is not null && !xs.blankClip
                && tj.clipBuf!.Length == 0 && (_text.Length == 0 || _text[^1] == '\n'));
        return (kept.ToString(), pen);
    }

    /// <summary>Notes a string's drawing order before the string joins the array's text: the drawing-order text
    /// is begun at the first string whose order differs, and level with the array's text from there on.</summary>
    private static void KeepDrawnOrder(ShowTextArrayState tj, StringBuilder text, string piece, string drawn)
    {
        if (tj.drawnBuf is null && drawn == piece) return;
        tj.drawnBuf ??= new StringBuilder();
        // (what joined the text since: the spaces its kerns open)
        if (tj.drawnBuf.Length < text.Length)
            tj.drawnBuf.Append(text.ToString(tj.drawnBuf.Length, text.Length - tj.drawnBuf.Length));
        tj.drawnBuf.Append(drawn);
    }

    /// <summary>The synthesised gap spaces the array's own kerning implies, once its runs are collected.</summary>
    private void SolveShowTextArraySynthGaps(ExtractState xs, ShowTextArrayState tj)
    {
        tj.tjText = (tj.clipping ? tj.clipBuf! : tj.tjBuf).ToString();
        // (a space a last kern opened stands after the last string noted)
        tj.drawnText = tj.drawnBuf is null ? tj.tjText : tj.drawnBuf + tj.tjText.Substring(tj.drawnBuf.Length);
        if (!tj.clipping) tj.tjText = ReadRun(tj.tjText, tj.drawnText);
        if (GridDebug)
        {
            Console.Error.WriteLine($"[tjrun] tx={xs.tx:F2} w={tj.tjWidth:F2} fs={xs.fontSize:F2} tmA={xs.tmA:F3} armed={tj.tjSynthArmed} pieces={tj.tjPieceCount} lead={tj.leadingSpaces} txt='{(tj.tjText.Length > 32 ? tj.tjText.Substring(0, 32) : tj.tjText)}'");
            var dbgS = tj.tjDbg!.ToString();
            Console.Error.WriteLine($"[tjarr] {(dbgS.Length > 300 ? dbgS.Substring(0, 300) : dbgS)}");
        }
        // Duplicate-stack dedup (see the Tj path): the occluder inherits
        // the victim's slot, so its own gap spaces are dropped too.
        if (!xs.tmRotated && xs.searchRect is null && !xs.rawInlineScripts
            && tj.tjText.Trim().Length > 0
            && ReplaceOccludedPrevRun(xs, tj.tjText, xs.tmE + (xs.tx - xs.tlmX) * xs.tmAr,
                tj.tjWidth * Math.Abs(xs.tmAr), xs.tmY))
            tj.leadingSpaces = 0;
        if (tj.clipping ? tj.tjText.Length > 0 : tj.hadString)
        {
            if (tj.leadingSpaces > 0) _sawIntraLineGapSpaces = true;
            for (int si = 0; si < tj.leadingSpaces; si++) _text.Append(' ');
        }
        // Avoid double spaces between previous run and this TJ block —
        // UNLESS the space was just synthesized for THIS boundary's
        // inter-run hole in the layout-aware (Pure) mode: a glyph-sized
        // hole and a drawn space glyph count separately
        // there (a run whose ':' was redacted reads back
        // "Date  13" — synth(gap) + the real space; Raw/MemorySaving
        // keep the single-space collapse). Also NOT on RTL lines (see
        // the Tj-path note): the document's own
        // space glyphs are kept beside the synthesized one.
        if ((tj.leadingSpaces == 0
                || ExtractionOptions?.FormattingMode
                    is TextExtractionOptions.TextFormattingMode.Raw
                    or TextExtractionOptions.TextFormattingMode.MemorySaving)
            && _text.Length > 0 && _text[^1] == ' ' && tj.tjText.Length > 0 && tj.tjText[0] == ' '
            && !RecentTextIsRtl())
        {
            tj.tjText = tj.tjText.Substring(1);
            tj.drawnText = tj.drawnText.Substring(1);
            if (tj.tjRelValid && tj.tjRel.Count > 0) tj.tjRel.RemoveAt(0);
        }
    }

    /// <summary>Arm the gap-space synthesis: the array's adjustment median decides whether its numbers are letter tracking or word gaps.</summary>
    private static void ArmShowTextArraySynth(ExtractState xs, ShowTextArrayState tj, PdfArray tjArr)
    {
        tj.tjRelValid = !tj.clipping;
        tj.tjIsType0 = xs.currentFontDict?.GetName("Subtype") == "Type0";
        tj.tjPieceCount = 0;
        tj.tjMultiGlyph = false;
        tj.tjAdjs = new List<double>();
        foreach (var pre in tjArr)
            if (pre is PdfString preS0)
            {
                tj.tjPieceCount++;
                if (preS0.Value.Length >= (tj.tjIsType0 ? 4 : 2)) tj.tjMultiGlyph = true;
            }
            else
                tj.tjAdjs.Add(GetNumber(pre));
        tj.tjSynthArmed = tj.tjMultiGlyph;
        if (!tj.tjSynthArmed)
            foreach (var pre in tjArr)
            {
                if (pre is not PdfString preS) continue;
                var preDec = NormalizeDecoded(DecodeString(preS.Value, xs.currentToUnicode, xs.currentFontDict, xs.reader));
                if (preDec.Length >= 2) { tj.tjSynthArmed = true; tj.tjMultiGlyph = true; break; }
                var preArm = false;
                if (preDec.Any(preC => !char.IsUpper(preC) && !char.IsPunctuation(preC)))
                { preArm = true; }
                if (preArm) { tj.tjSynthArmed = true; break; }
            }
        tj.tjSynthArmed = tj.tjSynthArmed && tj.tjPieceCount >= 2
            && (tj.tjPieceCount <= 10 || tj.tjMultiGlyph);
        tj.tjMedian = double.NaN;
        if (tj.tjPieceCount >= 5 && tj.tjAdjs.Count >= 4)
        {
            tj.tjAdjs.Sort();
            tj.tjMedian = tj.tjAdjs[tj.tjAdjs.Count / 2];
        }
        tj.tjLtrackMedian = !tj.tjSynthArmed && !tj.tjMultiGlyph ? tj.tjMedian : double.NaN;
        tj.tjPositioningArray = false;
        tj.tjDeepMedian = double.NaN;
        if (!tj.tjMultiGlyph && tj.tjAdjs.Count >= 3)
        {
            var deepList = new List<double>();
            foreach (var a2 in tj.tjAdjs.Where(a2 => a2 <= -130))
                deepList.Add(a2);
            if (deepList.Count * 2 >= tj.tjAdjs.Count && deepList.Count > 0)
            {
                tj.tjPositioningArray = true;
                deepList.Sort();
                // The placement baseline is the word-depth cluster's own
                // median; only a kern well below IT separates words.
                tj.tjDeepMedian = deepList[deepList.Count / 2];
            }
        }
    }

    /// <summary>The gap between this array and the run before it: a wide enough pen jump opens a space.</summary>
    private void OpenShowTextArrayGap(ExtractState xs, ShowTextArrayState tj)
    {
        if (!double.IsNaN(xs.lastRunEndX)
            && _text.Length > 0 && _text[^1] != '\n'
            && (_text[^1] != ' '
                || _prevShowHadTab
                || (_pageCellWidth > 0 && tj.tjGapPre > _pageCellWidth)))
        {
            double tjGap;
            if (tj.tjUseDev) tjGap = tj.tjRunDevX - xs.lastRunEndDevX;
            else if (tj.tjUsePage) tjGap = tj.tjStartPageX - xs.lastRunEndPageX;
            else tjGap = xs.tx - xs.lastRunEndX;
            // Effective font size for the gap threshold. Upright pages
            // keep the page-space Tm scale (the calibrated rule); rotated
            // runs use the projected line size — their raw fontSize can be
            // Tm-scaled (fs 327 with tmA 0.027 is 8.85 pt on the page) and
            // an unprojected threshold swallows every real word gap.
            double tjGapFs;
            if (tj.tjUsePage) tjGapFs = xs.fontSize * Math.Abs(xs.tmAr);
            else if (_currentLineEffFs > 0 && !double.IsNaN(_currentLineEffFs)) tjGapFs = _currentLineEffFs;
            else if (xs.tmRotated) tjGapFs = Math.Abs(xs.fontSize * xs.tmN);
            else tjGapFs = xs.fontSize;
            // A BACKWARD pen jump bigger than a grid cell means the
            // stream draws this row's columns out of X order: start a
            // new logical line and let the row merge re-order by column.
            // NOT for RTL text - Hebrew/Arabic legitimately pens
            // right-to-left and its runs assemble via the RTL row path.
            var recentRtl = false;
            for (var ri2 = _text.Length - 1; ri2 >= 0 && ri2 >= _text.Length - 8; ri2--)
                if (BidiReorderer.IsRtlChar(_text[ri2])) { recentRtl = true; break; }
            // An overlapping backjump — the pen lands within one cell of
            // the PREVIOUS run's own start, i.e. the stream re-draws over
            // the same spot (shadow/duplicate stack) — stays inline so the
            // later-ink dedup can collapse it; only a jump to an earlier
            // column (left of the previous run's start) breaks the line.
            var tjOverlapJump = !xs.tmRotated && !double.IsNaN(xs.lastRunStartPageX)
                && tj.tjStartPageX >= xs.lastRunStartPageX - _pageCellWidth;
            if (_pageCellWidth > 0 && tjGap < -_pageCellWidth && !recentRtl
                && !tjOverlapJump
                && _text.Length > 0 && _text[^1] != '\n')
            {
                RecordLineY();
                AppendStreamBreak();
                xs.lastRunEndX = double.NaN; xs.lastRunEndDevX = double.NaN; xs.lastRunEndPageX = double.NaN;
            }
            else
            {
            if (GridDebug)
                Console.Error.WriteLine($"[tjgap] tx={xs.tx:F1} lastEnd={xs.lastRunEndX:F1} gap={tjGap:F1} rot={xs.tmRotated} runPageX={tj.tjRunPageX:F1} gapFs={tjGapFs:F2} effFs={_currentLineEffFs:F2} useDev={tj.tjUseDev}");
            // Leading drawn spaces of the array's first piece fill
            // their own columns and count toward the grid target
            // (see the Tj-path note).
            // See the Tj-path note: a run pads to its own start
            // column; leading drawn spaces land at their columns.
            tj.leadingSpaces = _pageCellWidth > 0
                ? ColumnSpaces(tjGap, tjGapFs * 0.15, tj.tjRunPageX)
                : ComputeSpaceCount(tjGap, tjGapFs * 0.15, tjGapFs);
            // Sub-cell gaps keep their grid pad (see the Tj-path note:
            // the gap space grid-places like any word start).
            }
        }
    }

    /// <summary>The line's own cell span on the page grid, before the array's runs are read.</summary>
    private void MarkShowTextArrayLineCells(ExtractState xs, ShowTextArrayState tj, PdfArray tjArr)
    {
        if (_pageCellWidth > 0)
        {
            // See the Tj-path note: device X for upright text; minority
            // rotated runs grid at their device X too.
            if (xs.tmRotated)
                tj.tjRunPageX = _pageRotDominant
                    ? xs.tmOriginX + (xs.tx - xs.tmOriginX) * xs.tmA + xs.localCmTx
                    : xs.tmE;
            else tj.tjRunPageX = xs.tmE + (xs.tx - xs.tlmX) * xs.tmAr;
            // Whitespace-only detection from raw bytes (simple fonts:
            // every code 0x20; composite codes stay "visible").
            var tjAllSpaces = false;
            if (xs.currentMetrics is not null && !xs.currentMetrics.IsCid)
            {
                tjAllSpaces = true;
                foreach (var pre0 in tjArr)
                {
                    if (pre0 is not PdfString ps0) continue;
                    if (ps0.Value.Any(b0 => b0 != 0x20)) { tjAllSpaces = false; }
                    if (!tjAllSpaces) break;
                }
            }
            TrackLineStart(tj.tjRunPageX);
        }
    }
}
