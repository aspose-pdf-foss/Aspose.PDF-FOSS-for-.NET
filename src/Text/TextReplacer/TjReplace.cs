using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextReplacer
{
    private PdfArray? TryReplaceTJArray(PdfArray arr, string search, string replacement,
        Dictionary<int, string>? toUnicode, PdfDictionary? fontDict, PdfReader reader,
        double fontSize, bool penCarriesOn = false)
    {
        PdfArray? newArr = default;
        var tj = new TjReplaceState();
        tj.arr = arr;
        tj.search = search;
        tj.replacement = replacement;
        tj.toUnicode = toUnicode;
        tj.fontDict = fontDict;
        tj.reader = reader;
        tj.fontSize = fontSize;
        tj.penCarriesOn = penCarriesOn;
        var ok = TryReplaceTJArrayCore(tj);
        newArr = tj.newArr;
        return (ok) ? newArr : null;
    }

    /// <summary>The body of the TJ-array replacement, on its own state.</summary>
    private bool TryReplaceTJArrayCore(TjReplaceState tj)
    {
        ConcatTjArrayText(tj);

        tj.combinedText = tj.fullText.ToString();
        tj.normalizedCombined = NormalizeForSearch(tj.combinedText);
        tj.normalizedSearch = NormalizeForSearch(tj.search);
        if (!MatchesSearch(tj.normalizedCombined, tj.normalizedSearch))
        {
            tj.newArr = tj.arr;
            return false;
        }

        tj.matchStart = _isRegex && _regexPattern is not null
            ? _regexPattern.Match(tj.normalizedCombined).Index
            : tj.normalizedCombined.IndexOf(tj.normalizedSearch, StringComparison.Ordinal);
        tj.matchLen = _isRegex && _regexPattern is not null
            ? _regexPattern.Match(tj.normalizedCombined).Length
            : tj.normalizedSearch.Length;

        if (tj.matchStart < 0 || tj.matchStart + tj.matchLen > tj.combinedText.Length)
        {
            tj.newArr = FlatReplace(tj);
            return true;
        }

        tj.multipleMatches = _isRegex && _regexPattern is not null
            ? _regexPattern.Matches(tj.normalizedCombined).Count > 1
            : CountOccurrences(tj.normalizedCombined, tj.normalizedSearch) > 1;
        if (!ReplaceFirstOnly && tj.multipleMatches)
        {
            tj.newArr = FlatReplace(tj);
            return true;
        }

        tj.charMap = new List<int>(tj.combinedText.Length);
        BuildTjCharMap(tj);

        tj.suffixStart = tj.matchStart + tj.matchLen;
        tj.suffixText = tj.combinedText.Substring(tj.suffixStart);

        // If suffix is empty, flat-replace is equivalent (nothing to push back) - except for a cut between
        // absorbed gaps, whose head must keep the kerns that hold those gaps open, and for a head that
        // holds kerns of its own: a table row drawn as one array keeps its cells apart by them.
        if (tj.suffixText.Length == 0 && _cutLead < 0 && !HeadHoldsKerns(tj.arr, tj.charMap[tj.matchStart]))
        {
            tj.newArr = FlatReplace(tj);
            return true;
        }

        tj.startArrIdx = tj.charMap[tj.matchStart];
        tj.endArrIdx = tj.charMap[tj.matchStart + tj.matchLen - 1];
        // Byte offsets: the match's first byte, and the last byte of its last code.
        tj.codespace = ShowCodespace.OfShown(tj.fontDict, tj.reader);
        tj.startOffset = ByteOffsetOfChars(tj, tj.startArrIdx, CountCharsUpTo(tj, tj.matchStart, tj.startArrIdx));
        tj.endOffset = ByteOffsetOfChars(tj, tj.endArrIdx, CountCharsUpTo(tj, tj.matchStart + tj.matchLen - 1, tj.endArrIdx) + 1) - 1;

        tj.useHex2 = tj.parts.Count > 0 && tj.parts[0].isHex;

        // A reflowing replacement lets the tail of the run close up behind the new
        // text (the line's followers move with it); the compensating kern that holds
        // the tail at its old place is for the anchored modes - and for a run whose
        // pen carries straight into the next show operator, which the reference keeps
        // where it was.
        tj.kernCompensation = ReflowLineOnReplace && !tj.penCarriesOn ? 0 : ComputeTJReplaceKern(tj.arr, tj.startArrIdx, tj.startOffset,
            tj.endArrIdx, tj.endOffset, tj.replacement,
            tj.toUnicode, tj.fontDict, tj.reader, tj.fontSize);

        EmitTjPrefixAndReplacement(tj);

        EmitTjSuffixElements(tj);

        // If no suffix elements were emitted (match ended exactly at the last
        // string with no tail bytes), append an empty PdfString so the array
        // structure remains valid. Otherwise, if we emitted only kerns and no
        // PdfString (rare — match consumed the final string and only kerns
        // followed), append an empty string.
        if (tj.firstSuffixString)
            tj.newArr.Add(new PdfString(System.Array.Empty<byte>(), tj.useHex2));
        return true;
    }

    /// <summary>True when the array states an adjustment before its element <paramref name="end"/>.</summary>
    private static bool HeadHoldsKerns(PdfArray arr, int end)
    {
        for (var i = 0; i < end && i < arr.Count; i++)
            if (arr[i] is PdfInteger or PdfReal) return true;
        return false;
    }

    /// <summary>
    /// Compute a TJ kerning adjustment (in 1/1000 em units, PDF sign convention:
    /// positive = shift left, i.e. shrink advance) that compensates for the
    /// width change between the matched region in the original TJ and the
    /// replacement string.  Returns 0 when the widths match (or when metrics
    /// aren't available — caller then emits no kerning, preserving the current
    /// behaviour for the no-font-metrics fallback path).
    /// </summary>
    private static int ComputeTJReplaceKern(PdfArray arr,
        int startArrIdx, int startOffset, int endArrIdx, int endOffset,
        string replacement,
        Dictionary<int, string>? toUnicode, PdfDictionary? fontDict, PdfReader reader,
        double fontSize)
    {
        if (fontDict is null || fontSize <= 0) return 0;
        FontMetrics? metrics;
        try { metrics = FontMetrics.FromFontDict(fontDict, reader); }
        catch { return 0; }
        if (metrics is null) return 0;

        // --- Original matched-region width ---
        // Walk [startArrIdx,endArrIdx] summing (a) per-string glyph widths of
        // chars inside the match span and (b) kerning items between strings in
        // the span.  Widths come from MeasureString on byte sub-slices so
        // Type1/TrueType width tables are honoured.
        double origAdvance = 0;
        for (var i = startArrIdx; i <= endArrIdx; i++)
        {
            var el = arr[i];
            if (el is PdfString ps)
            {
                var bytes = ps.Value;
                int byteStart = 0, byteEnd = bytes.Length;
                if (i == startArrIdx && startOffset > 0)
                    byteStart = Math.Min(startOffset, bytes.Length);
                if (i == endArrIdx && endOffset + 1 < bytes.Length)
                    byteEnd = endOffset + 1;
                if (byteEnd > byteStart)
                {
                    var slice = new byte[byteEnd - byteStart];
                    Buffer.BlockCopy(bytes, byteStart, slice, 0, slice.Length);
                    try { origAdvance += metrics.MeasureString(slice, fontSize); }
                    catch { return 0; }
                }
            }
            else if (i > startArrIdx && i < endArrIdx)
            {
                // Kerning inside the match span (both edges are strings).
                // Spec: TJ number operand is subtracted from current advance,
                // scaled by fontSize/1000.
                double adj = el switch
                {
                    PdfInteger pi => pi.Value,
                    PdfReal pr => pr.Value,
                    _ => 0
                };
                origAdvance += -adj * fontSize / 1000.0;
            }
        }

        // --- Replacement width ---
        double newAdvance;
        try
        {
            var repBytes = EncodeString(replacement, toUnicode, fontDict, reader);
            newAdvance = metrics.MeasureString(repBytes, fontSize);
        }
        catch { return 0; }

        // Delta in PDF points → back to 1/1000 em.  Positive delta means the
        // replacement is narrower than the original; we need a NEGATIVE TJ
        // kerning so the following text is pushed forward to the original X.
        var deltaPt = origAdvance - newAdvance;
        if (Math.Abs(deltaPt) < 0.05) return 0; // below visible threshold
        var kern = (int)Math.Round(-deltaPt * 1000.0 / fontSize);
        // Clamp to the PDF spec's reasonable range to avoid pathological values
        // from bad metrics: ±10000 is already a massive advance delta (~10em).
        if (kern > 10000) kern = 10000;
        if (kern < -10000) kern = -10000;
        return kern;
    }

    /// <summary>
    /// Synthetic-space eligibility for a TJ array — MUST stay in sync with
    /// TextFragmentAbsorber/TextAbsorber: one space per
    /// adjustment ≤ −130/1000 em iff the array is "armed" — any ≥2-glyph piece,
    /// or any glyph that is NOT an uppercase letter or punctuation (font type is
    /// irrelevant) — and not the letter-tracking shape (>10 pieces all
    /// single-glyph). The only per-gap suppression is a space glyph immediately
    /// left of the gap.
    /// </summary>
    private static bool TjSynthEligible(PdfArray arr, Dictionary<int, string>? toUnicode,
        PdfDictionary? fontDict, PdfReader reader)
    {
        // Letter-tracking shape: >10 pieces, all single-glyph by their bytes → collapse.
        var shape = TjArrayShape(arr, toUnicode, fontDict, reader);
        return shape.Armed && shape.Pieces >= 2 && (shape.Pieces <= 10 || shape.ByteMulti);
    }

    /// <summary>The piece scan the break rules start from, run as the absorbers run it: the string pieces, whether
    /// one holds several glyphs by its bytes, whether one does by its bytes or its decoded text (the decode scan
    /// stops at the first piece that arms the array), and whether the array is armed.</summary>
    private static (int Pieces, bool ByteMulti, bool Multi, bool Armed) TjArrayShape(PdfArray arr,
        Dictionary<int, string>? toUnicode, PdfDictionary? fontDict, PdfReader reader)
    {
        var isType0 = fontDict?.GetName("Subtype") == "Type0";
        var pieces = 0;
        var byteMulti = false;
        foreach (var el in arr)
            if (el is PdfString ps0)
            {
                pieces++;
                if (ps0.Value.Length >= (isType0 ? 4 : 2)) byteMulti = true;
            }
        if (byteMulti) return (pieces, true, true, true);
        foreach (var el in arr)
        {
            if (el is not PdfString ps) continue;
            var dec = DecodeString(ps.Value, toUnicode, fontDict, reader);
            if (dec.Length >= 2) return (pieces, false, true, true);
            if (dec.Any(c => !char.IsUpper(c) && !char.IsPunctuation(c)))
                return (pieces, false, false, true);
        }
        return (pieces, false, false, false);
    }

    private static double KernOf(PdfObject el) => el switch { PdfInteger i => i.Value, PdfReal r => r.Value, _ => 0 };

    /// <summary>The array's text as the absorbers read it - armed −130 gaps, tracked gaps against the array's
    /// median kern, backward pen jumps that land clear of a drawn glyph - with, per character, its place in the text as
    /// the replace paths' own rule reads it: -1 for a space only the absorbers have, and a space only that rule reads
    /// (between ideographs set apart) is passed over. Null when the font has no metrics.</summary>
    private static (string Text, int[] Narrow)? ReadTjAsAbsorbed(PdfArray arr, Dictionary<int, string>? toUnicode,
        PdfDictionary? fontDict, PdfReader reader, double fontSize, double tc, double tw)
    {
        if (fontDict is null || fontSize <= 0) return null;
        FontMetrics? metrics;
        try { metrics = FontMetrics.FromFontDict(fontDict, reader); }
        catch { return null; }
        if (metrics is null) return null;
        var shape = TjArrayShape(arr, toUnicode, fontDict, reader);
        var narrow = new TjBreakRule(shape.Armed && shape.Pieces >= 2 && (shape.Pieces <= 10 || shape.ByteMulti));
        var synth = shape.Armed && shape.Pieces >= 2 && (shape.Pieces <= 10 || shape.Multi);
        var kerns = arr.Where(e => e is not PdfString).Select(KernOf).ToList();
        var median = double.NaN;
        if (!synth && !shape.Multi && shape.Pieces >= 3 && kerns.Count >= 2)
        {
            kerns.Sort();
            median = kerns[kerns.Count / 2];
        }
        var sb = new StringBuilder();
        var narrowAt = new List<int>();
        var narrowLength = 0;
        var starts = new List<double>();
        var pen = 0.0;
        var narrowLast = '\0';
        var lastDrawn = '\0'; // with a no-break space as the absorbers keep it: a gap after one opens
        for (var at = 0; at < arr.Count; at++)
        {
            var el = arr[at];
            if (el is PdfString ps)
            {
                var dec = DecodeString(ps.Value, toUnicode, fontDict, reader);
                var bl = ps.Value.Length > 0 && dec.Length > 0 && ps.Value.Length == dec.Length * 2 ? 2 : 1;
                for (var ci = 0; ci < ps.Value.Length; ci += bl)
                {
                    starts.Add(pen);
                    var idx = bl == 2 ? ci / 2 : ci;
                    pen += (float)metrics.MeasureStringExact(ps.Value[ci..Math.Min(ci + bl, ps.Value.Length)], fontSize)
                        + tc + (idx < dec.Length && dec[idx] == ' ' ? tw : 0);
                }
                sb.Append(dec);
                foreach (var _ in dec) narrowAt.Add(narrowLength++);
                if (dec.Length > 0) (narrowLast, lastDrawn) = (dec[^1], TextAbsorber.DecodeStringPublic(ps.Value, toUnicode, fontDict, reader, foldNbsp: false)[^1]);
                continue;
            }
            var adj = KernOf(el);
            pen += -adj * fontSize / 1000.0;
            var backJump = adj >= 1000 && !starts.Exists(cs => pen - cs > 0 && pen - cs <= fontSize);
            var forward = ((synth && adj <= -130) || (!double.IsNaN(median) && TextAbsorber.TrackedKernIsWordGap(adj, median)))
                && !TextAbsorber.KernOnlyGivesBackSpacing(adj, tc, fontSize)
                && !(sb.Length > 0 && TextFragmentAbsorber.IsCjk(sb[^1]))
                && !(at + 1 < arr.Count && arr[at + 1] is PdfString next
                    && DecodeString(next.Value, toUnicode, fontDict, reader) is { Length: > 0 } drawn && TextFragmentAbsorber.IsCjk(drawn[0]));
            var wide = forward || backJump;
            var narrowBreaks = narrow.Breaks(adj) && narrowLast is not '\0' and not ' ';
            if (wide && sb.Length > 0 && lastDrawn != ' ')
            {
                lastDrawn = ' ';
                sb.Append(' ');
                narrowAt.Add(narrowBreaks ? narrowLength : -1);
                starts.Add(pen);
            }
            if (!narrowBreaks) continue;
            narrowLast = ' ';
            narrowLength++;
        }
        return (sb.ToString(), narrowAt.ToArray());
    }

    /// <summary>A replacement of a match the absorbers read across gaps the replace rule does not, cut down to the
    /// characters it changes (a pure insertion keeps one neighbour) and grown back by unchanged neighbours until
    /// the cut text is unique in the replace rule's reading - never over such a gap: the writers keep everything
    /// outside the cut verbatim, so every gap outside the change keeps its kern. A gap the change itself spans is
    /// no character of the array: the cut names the glyphs on both sides of it, and its kern goes with them.
    /// Null when the gap has no glyph on one of its sides, or the cut cannot be told from another place.</summary>
    private static (string From, string To)? EditCutBetweenGaps((string Text, int[] Narrow) wide, string narrowText,
        int matchAt, string search, string replacement)
    {
        int p = 0, s = 0;
        var max = Math.Min(search.Length, replacement.Length);
        while (p < max && search[p] == replacement[p]) p++;
        while (s < max - p && search[^(s + 1)] == replacement[^(s + 1)]) s++;
        int a = matchAt + p, b = matchAt + search.Length - s;
        var to = replacement.Substring(p, replacement.Length - p - s);
        if (a < b && wide.Narrow[a] < 0)
        {
            if (a == 0) return null;
            to = wide.Text[--a] + to;
        }
        if (a < b && wide.Narrow[b - 1] < 0)
        {
            if (b == wide.Text.Length) return null;
            to += wide.Text[b++];
        }
        var first = true;
        while (true)
        {
            if (!first || a == b)
            {
                if (a > 0 && wide.Narrow[a - 1] >= 0) to = wide.Text[--a] + to;
                else if (b < wide.Text.Length && wide.Narrow[b] >= 0) to += wide.Text[b++];
                else return null;
            }
            first = false;
            var from = narrowText.Substring(wide.Narrow[a], wide.Narrow[b - 1] + 1 - wide.Narrow[a]);
            var at = narrowText.IndexOf(from, StringComparison.Ordinal);
            if (at >= 0 && at == narrowText.LastIndexOf(from, StringComparison.Ordinal)) return (from, to);
        }
    }

    /// <summary>Per-array TJ word-break rule for the REPLACE paths. DELIBERATELY
    /// NARROWER than the absorbers' (which add median-relative letter-tracking
    /// breaks and backward-jump breaks): only the corpus-validated armed −130
    /// rule. The absorbers' extra synthetic spaces sit at spliced element
    /// boundaries, and the replace/kern-compensation path re-anchors trailing
    /// text wrongly around them (deleting one bracketed token slid the next
    /// token onto the deleted token's X). A search string containing such a
    /// space is found only by the retry that reads the array as the absorbers
    /// do (RewriteAcrossAbsorbedGaps), which rewrites just the changed characters.</summary>
    internal readonly struct TjBreakRule
    {
        public readonly bool Eligible;
        public TjBreakRule(bool eligible) { Eligible = eligible; }
        public bool Breaks(double v) => Eligible && v <= -130;
    }

    private static TjBreakRule TjBreakRuleOf(PdfArray arr, Dictionary<int, string>? toUnicode,
        PdfDictionary? fontDict, PdfReader reader)
        => new TjBreakRule(TjSynthEligible(arr, toUnicode, fontDict, reader));

    private static string ConcatenateTJText(PdfArray arr, Dictionary<int, string>? toUnicode,
        PdfDictionary? fontDict, PdfReader reader)
    {
        // Armed-array synthetic-space rule (see TjBreakRule for why the
        // absorbers' wider rules are not mirrored here).
        var rule = TjBreakRuleOf(arr, toUnicode, fontDict, reader);
        var sb = new StringBuilder();
        for (var i = 0; i < arr.Count; i++)
        {
            if (arr[i] is PdfString s)
            {
                sb.Append(DecodeString(s.Value, toUnicode, fontDict, reader));
            }
            else
            {
                double v = 0;
                if (arr[i] is PdfInteger ai) v = ai.Value;
                else if (arr[i] is PdfReal ar) v = ar.Value;
                if (rule.Breaks(v) && sb.Length > 0 && sb[^1] != ' ')
                    sb.Append(' ');
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Font-switch a TJ whose matched run needs a fallback font, PRESERVING the position
    /// of text that follows the match in the same TJ array. The matched run is re-emitted
    /// in the fallback (CID) font; the trailing run is re-anchored with an ABSOLUTE Tm at
    /// its ORIGINAL local X so a following fragment keeps its
    /// absolute position regardless of the replacement width. Handles the match-at-start
    /// case (no prefix text before the match in the same TJ); returns false otherwise so
    /// the caller flattens the whole TJ (unchanged behaviour).</summary>
    /// <summary>Same-font TJ split for ReplaceAdjustment.None: rewrite the matched span
    /// with the replacement re-encoded in the op's OWN font and re-anchor the trailing
    /// elements at their original absolute Tm X, so trailing text keeps its exact
    /// position regardless of the replacement's width. A compensating kern would keep
    /// the RENDERED position but mislead kern-blind consumers (the extraction rect clip
    /// and sub-run positions walk glyph widths only), so the split is preferred.
    /// Handles matches that start and end at string-element boundaries (the shape
    /// one-char-per-element producers emit); returns false otherwise so the caller
    /// falls back to the kern-compensated array rewrite.</summary>
    /// <summary>Whether a TJ split's re-anchored suffix must be followed by a
    /// line-matrix restore: look ahead for the next operator that consumes text
    /// position. Relative positioning (Td/TD/T*/'/") computes from the Tlm that was
    /// live at the rewritten op, so the restore is REQUIRED — without it the next
    /// Td-positioned line inherits the suffix X and shifts by the re-anchor delta.
    /// A bare show op (Tj/TJ) instead continues from the suffix's pen, so a restore
    /// would misplace it; an absolute Tm, BT/ET, or end-of-stream makes the
    /// clobbered Tlm irrelevant.</summary>
    private static bool NeedsTlmRestore(byte[] streamBytes, int fromPos) =>
        NextPositionConsumer(streamBytes, fromPos) is "Td" or "TD" or "T*" or "'" or "\"";

    /// <summary>Whether the show operator after <paramref name="fromPos"/> draws from the
    /// pen this one leaves, with no seat of its own in between: its place then depends on
    /// this run's advance.</summary>
    private static bool PenCarriesOn(byte[] streamBytes, int fromPos) =>
        NextPositionConsumer(streamBytes, fromPos) is "Tj" or "TJ";

    /// <summary>The next operator after <paramref name="fromPos"/> that consumes or sets the
    /// text position, or null at the end of the stream.</summary>
    private static string? NextPositionConsumer(byte[] streamBytes, int fromPos)
    {
        var lexer = new PdfLexer(streamBytes) { Position = fromPos };
        try
        {
            while (true)
            {
                var token = lexer.NextToken();
                if (token.Kind == TokenKind.Eof) return null;
                if (token.Kind != TokenKind.Keyword) continue;
                switch (token.StringValue)
                {
                    case "Td": case "TD": case "T*": case "'": case "\"":
                    case "Tj": case "TJ": case "Tm": case "BT": case "ET":
                        return token.StringValue;
                }
            }
        }
        catch { return null; }
    }
}
