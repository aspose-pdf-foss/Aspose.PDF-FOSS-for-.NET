using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextFragmentAbsorber
{
    /// <summary>Shows a TJ array: decodes each string piece with its per-character advances, applies the kerning adjustments (synthesising a space at a wide back-jump or a tracking outlier), and emits one raw text run at the seat before advancing the pen.</summary>
    private static void ShowTextArray(ExtractRunsState xr, PdfArray arr)
    {
        var tj = new ShowTextArrayState();
        tj.xr = xr;
        tj.arr = arr;
        tj.sb = new StringBuilder();
        tj.tjWidth = 0;
        tj.tjWidthUnscaled = 0; // same as tjWidth but without hScaling
        tj.segTx = tj.xr.tx;
        tj.segTy = tj.xr.ty;
        tj.consumedW = 0;
        // decoded length of last PdfString element
        tj.charCumWidthsList = new List<double>();
        tj.charEndPositionsList = new List<double>();

        tj.tjIsType0 = tj.xr.fontDict?.GetName("Subtype") == "Type0";
        tj.tjPieceCount = 0;
        tj.tjMultiGlyphPiece = false;
        tj.tjAdjList = new List<double>();
        foreach (var pre in tj.arr)
            if (pre is PdfString preS0)
            {
                tj.tjPieceCount++;
                if (preS0.Value.Length >= (tj.tjIsType0 ? 4 : 2)) tj.tjMultiGlyphPiece = true;
            }
            else
                tj.tjAdjList.Add(GetNum(pre));
        tj.tjArmed = tj.tjMultiGlyphPiece;
        if (!tj.tjArmed)
            foreach (var pre in tj.arr)
            {
                if (pre is not PdfString preS) continue;
                var preDec = DecodeBytes(preS.Value, tj.xr.toUnicode, tj.xr.fontDict, tj.xr.reader);
                if (preDec.Length >= 2) { tj.tjArmed = true; tj.tjMultiGlyphPiece = true; break; }
                var preArm = false;
                if (preDec.Any(preC => !char.IsUpper(preC) && !char.IsPunctuation(preC)))
                { preArm = true; }
                if (preArm) { tj.tjArmed = true; break; }
            }
        tj.tjSynthSpaces = tj.tjArmed && tj.tjPieceCount >= 2
            && (tj.tjPieceCount <= 10 || tj.tjMultiGlyphPiece);
        tj.tjLtrackMedian = double.NaN;
        if (!tj.tjSynthSpaces && !tj.tjMultiGlyphPiece && tj.tjPieceCount >= 3 && tj.tjAdjList.Count >= 2)
        {
            tj.tjAdjList.Sort();
            tj.tjLtrackMedian = tj.tjAdjList[tj.tjAdjList.Count / 2];
        }

        for (int tjIdx = 0; tjIdx < tj.arr.Count; tjIdx++)
        {
            ShowTextArrayItem(tj, tjIdx);
        }
        // Add n+1 entry (total width) for trailing Tc detection and clipping.
        if (tj.charCumWidthsList.Count == tj.sb.Length)
            tj.charCumWidthsList.Add(tj.tjWidthUnscaled);
        tj.charCumWidths = tj.charCumWidthsList.Count == tj.sb.Length + 1
            ? tj.charCumWidthsList.ToArray() : null;
        NormalizeDegenerateCumWidths(tj.charCumWidths);
        tj.charEndPositions = tj.charEndPositionsList.Count == tj.sb.Length
            ? tj.charEndPositionsList.ToArray() : null;
        // Use unscaled width for rectangle computation (CTM handles visual scaling)
        tj.xr.result.Add(new RawTextRun(tj.sb.ToString(), tj.segTx, tj.segTy, tj.xr.fontSize, tj.xr.currentFontName, tj.tjWidthUnscaled, tj.xr.ctm, tj.xr.metrics,
            TmA: tj.xr.tmA, TmB: tj.xr.tmB, TmC: tj.xr.tmC, TmD: tj.xr.tmD, CharCumWidths: tj.charCumWidths,
            CharEndPositions: tj.charEndPositions, RenderingMode: tj.xr.renderMode, LineWidth: tj.xr.currentLineWidth,
            IsBold: tj.xr.currentIsBold, IsItalic: tj.xr.currentIsItalic, FontInfoObj: tj.xr.currentFontInfo,
            HScaling: tj.xr.hScaling, TextRise: tj.xr.textRise, FillColor: tj.xr.currentFillColor, StrokingColor: tj.xr.currentStrokeColor,
            ClipRect: tj.xr.currentClip, CharSpacing: tj.xr.charSpacing, WordSpacing: tj.xr.wordSpacing, TmBaseY: tj.xr.tmBaseTy,
            InkCharStart: tj.inkStart, InkCharEnd: tj.inkEnd,
            // (a space a last kern opened stands after the last string noted)
            Drawn: tj.drawn is null ? null : tj.drawn + tj.sb.ToString(tj.drawn.Length, tj.sb.Length - tj.drawn.Length)));
        tj.xr.lastEmittedY = tj.xr.ty;
        (_, tj.xr.lastEmittedPageY) = ApplyCtm(tj.xr.tx, tj.xr.ty, tj.xr.ctm);
        tj.xr.lastEmittedFs = tj.xr.fontSize;
        // Advance position through text matrix (for rotated text tmB≠0 advances Y)
        tj.xr.tx += tj.xr.tmA * (tj.consumedW + tj.tjWidth);
        tj.xr.ty += tj.xr.tmB * (tj.consumedW + tj.tjWidth);
    }

    /// <summary>Whether a kern stands next to a CJK character - the last one the array drew before it or the first
    /// the next string draws. Such text sets no spaces between its words, and no word gap opens at a
    /// kern beside one however wide: a letter-spaced heading of ideographs reads as one word, as it does beside a
    /// Latin letter.</summary>
    private static bool KernBordersCjk(ShowTextArrayState tj, int tjIdx)
    {
        if (tj.sb.Length > 0 && IsCjk(tj.sb[^1])) return true;
        if (tjIdx + 1 >= tj.arr.Count || tj.arr[tjIdx + 1] is not PdfString next) return false;
        var decoded = DecodeBytes(next.Value, tj.xr.toUnicode, tj.xr.fontDict, tj.xr.reader);
        return decoded.Length > 0 && IsCjk(decoded[0]);
    }

    /// <summary>How many characters each code of a string is read as - a ligature spelt out reads as two or three -
    /// where the codes read one by one say what the string does; null where they do not.</summary>
    private static int[]? CodeLengths(byte[] bytes, int byteLen, string decoded, ExtractRunsState xr)
    {
        var lengths = new int[(bytes.Length + byteLen - 1) / byteLen];
        var total = 0;
        for (var code = 0; code < lengths.Length; code++)
        {
            var from = code * byteLen;
            lengths[code] = DecodeBytes(bytes[from..Math.Min(bytes.Length, from + byteLen)], xr.toUnicode, xr.fontDict, xr.reader).Length;
            total += lengths[code];
        }
        return total == decoded.Length ? lengths : null;
    }

    /// <summary>How many glyphs of a shown string the character spacing follows: its codes, where a string of one-byte
    /// codes reads as more or fewer characters than it has codes (a ligature read as its letters has the spacing after
    /// it once, not once a letter - counted a letter, a line spaced out by it ends past its column); its characters
    /// otherwise.</summary>
    private static int SpacedGlyphs(byte[] bytes, string text, ExtractRunsState xr)
        => bytes.Length != text.Length && bytes.Length != 2 * text.Length && CodeLengths(bytes, 1, text, xr) is not null ? bytes.Length : text.Length;

    /// <summary>The spans of the string's last codes, one a code, shared out among the characters each code is read as.</summary>
    private static void ShareAmongCharacters(ShowTextArrayState tj, int[] lengths)
    {
        var first = tj.charCumWidthsList.Count - lengths.Length;
        var starts = tj.charCumWidthsList.GetRange(first, lengths.Length);
        var ends = tj.charEndPositionsList.GetRange(first, lengths.Length);
        tj.charCumWidthsList.RemoveRange(first, lengths.Length);
        tj.charEndPositionsList.RemoveRange(first, lengths.Length);
        for (var code = 0; code < lengths.Length; code++)
        {
            var share = lengths[code] > 0 ? (ends[code] - starts[code]) / lengths[code] : 0;
            for (var part = 0; part < lengths[code]; part++)
            {
                tj.charCumWidthsList.Add(starts[code] + part * share);
                tj.charEndPositionsList.Add(starts[code] + (part + 1) * share);
            }
        }
    }

    /// <summary>Notes a piece's drawing order before the piece joins the array's text: the drawing-order text is
    /// begun at the first piece whose order differs, and level with the array's text from there on.</summary>
    private static void KeepDrawnOrder(ShowTextArrayState tj, string piece, string? drawn)
    {
        if (tj.drawn is null && drawn is null) return;
        tj.drawn ??= new StringBuilder();
        // (what joined the text since: the spaces its kerns open)
        if (tj.drawn.Length < tj.sb.Length)
            tj.drawn.Append(tj.sb.ToString(tj.drawn.Length, tj.sb.Length - tj.drawn.Length));
        tj.drawn.Append(drawn ?? piece);
    }

    /// <summary>One TJ array element: a string piece decoded and measured character by character onto the cumulative widths, or a kerning adjustment that may synthesise a word space.</summary>
    private static void ShowTextArrayItem(ShowTextArrayState tj, int tjIdx)
    {
        var item = tj.arr[tjIdx];
        if (item is PdfString ps)
        {
            var decoded = DecodeBytes(ps.Value, tj.xr.toUnicode, tj.xr.fontDict, tj.xr.reader);
            // Build per-character cumulative widths from byte-level metrics
            // so that TJ kerning before/between segments is correctly tracked.
            double segAdvance = 0;
            // (the character spacing follows each glyph: one a code, however many characters the code is read as)
            var spaced = decoded.Length;
            if (tj.xr.metrics is not null)
            {
                // Detect CID font: 2 bytes per character.
                int byteLen = (ps.Value.Length > 0 && decoded.Length > 0
                    && ps.Value.Length == decoded.Length * 2) ? 2 : 1;
                for (var ci = 0; ci < ps.Value.Length; )
                {
                    tj.charCumWidthsList.Add(tj.tjWidthUnscaled + segAdvance);
                    var bl = Math.Min(byteLen, ps.Value.Length - ci);
                    // float-rounded (glyph advances live in
                    // float32; logged widths carry the float noise —
                    // "26.79240010261536" — and tests compare log LENGTHS).
                    var charW = (double)(float)tj.xr.metrics.MeasureStringExact(ps.Value[ci..(ci + bl)], tj.xr.fontSize);
                    var charIdx = byteLen == 2 ? ci / 2 : ci;
                    var isSpace = charIdx < decoded.Length && decoded[charIdx] == ' ';
                    var advance = charW + tj.xr.charSpacing + (isSpace ? tj.xr.wordSpacing : 0);
                    segAdvance += advance;
                    tj.charEndPositionsList.Add(tj.tjWidthUnscaled + segAdvance);
                    ci += bl;
                }
                // A code read as several characters - a mathematical letter of a supplementary plane, written as a
                // surrogate pair; a ligature spelt out - shares its advance among them: each character keeps a span of
                // its own, and the widths stay level with the text (unlevel, the run's characters are measured by none).
                var codes = (ps.Value.Length + byteLen - 1) / byteLen;
                if (decoded.Length != codes && CodeLengths(ps.Value, byteLen, decoded, tj.xr) is { } lengths)
                {
                    ShareAmongCharacters(tj, lengths);
                    spaced = codes;
                }
            }
            else
            {
                // No metrics: distribute total width proportionally
                for (var ci = 0; ci < decoded.Length; ci++)
                {
                    tj.charCumWidthsList.Add(tj.tjWidthUnscaled + segAdvance);
                    tj.charEndPositionsList.Add(tj.tjWidthUnscaled + segAdvance);
                }
            }
            if (decoded.Trim().Length > 0)
            {
                if (tj.inkStart < 0) tj.inkStart = tj.sb.Length;
                tj.inkEnd = tj.sb.Length + decoded.Length;
            }
            KeepDrawnOrder(tj, decoded, DrawnBytes(ps.Value, decoded, tj.xr));
            tj.sb.Append(decoded);
            var segW = (double)(float)(tj.xr.metrics?.MeasureStringExact(ps.Value, tj.xr.fontSize) ?? 0);
            var segSpaces = decoded.Count(c => c == ' ');
            var unscaledAdvance = segW + tj.xr.charSpacing * spaced + tj.xr.wordSpacing * segSpaces;
            tj.tjWidth += unscaledAdvance * tj.xr.hScaling;
            tj.tjWidthUnscaled += unscaledAdvance;
        }
        else
        {
            // Kerning adjustment: value in thousandths of text space unit
            // Negative values move right, positive move left
            var adj = GetNum(item);
            var kernPt = -adj * tj.xr.fontSize / 1000.0;
            tj.tjWidth += kernPt * tj.xr.hScaling;
            tj.tjWidthUnscaled += kernPt;

            // Insert ONE synthetic space per adjustment ≤ −130 when the
            // run is eligible (see the prescan note above). The only
            // suppression is a space GLYPH immediately left of the gap
            // (a kern between a real space and the next word never
            // doubles); a real space FOLLOWING the gap does not
            // suppress — "T·−175·(sp)" extracts as "T␣␣".
            // A LARGE POSITIVE adjustment (≥1 em) is a backward pen jump —
            // a producer drawing same-row columns right-to-left inside one
            // TJ ('14.400'(+8691)'14.650') — UNLESS the pen lands just
            // right of an already-drawn CHAR's start (within ~1 em): a
            // draw-order zigzag continuing a visually contiguous token
            // ('1'(+13341)'1' landing one glyph right of the prior '1' in
            // a giant-advance font) stays glued. Char STARTS, not advance
            // ends — these producers carry column pitch in the advances.
            var backJumpBreaks = adj >= 1000;
            if (backJumpBreaks)
                foreach (var cs in tj.charCumWidthsList)
                {
                    var d = tj.tjWidthUnscaled - cs;
                    if (d > 0 && d <= 1.0 * tj.xr.fontSize) { backJumpBreaks = false; break; }
                }
            var forwardBreaks = (tj.tjSynthSpaces && adj <= -130)
                || (!double.IsNaN(tj.tjLtrackMedian) && TextAbsorber.TrackedKernIsWordGap(adj, tj.tjLtrackMedian));
            if (TextAbsorber.KernOnlyGivesBackSpacing(adj, tj.xr.charSpacing, tj.xr.fontSize)) forwardBreaks = false;
            if (((forwardBreaks && !KernBordersCjk(tj, tjIdx)) || backJumpBreaks)
                && tj.sb.Length > 0 && tj.sb[^1] != ' ')
            {
                tj.sb.Append(' ');
                tj.charCumWidthsList.Add(tj.tjWidthUnscaled); // space inserted at current position
                tj.charEndPositionsList.Add(tj.tjWidthUnscaled);
            }
        }
    }
}
