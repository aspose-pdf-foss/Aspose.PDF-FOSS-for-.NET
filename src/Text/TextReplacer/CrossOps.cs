using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;
namespace Aspose.Pdf.Text;

public sealed partial class TextReplacer
{
    /// <summary>Collect every single-rectangle fill — a lone `re` painted by
    /// f/F/f*/B/B*/b/b* with no other path segment — with its page-space rect
    /// (axis-aligned CTM) and the byte span covering `re`'s first operand through
    /// the painting operator. Underline bars drawn by word processors take exactly
    /// this shape; multi-segment paths are skipped so a real outline never
    /// qualifies for deletion.</summary>
    private static List<FillRectOp> CollectFillRects(byte[] streamBytes)
    {
        var rects = new List<FillRectOp>();
        var lexer = new PdfLexer(streamBytes);
        var operands = new List<(double val, int startPos)>();
        double ctmA = 1, ctmB = 0, ctmC = 0, ctmD = 1, ctmTx = 0, ctmTy = 0;
        var ctmStack = new Stack<(double, double, double, double, double, double)>();
        // Pending path: the current subpath ops since the last paint/clear.
        (bool has, double x, double y, double w, double h, int spanStart) pending = default;
        bool pathDirty = false;

        while (true)
        {
            var sp = (int)lexer.Position;
            var tok = lexer.NextToken();
            if (tok.Kind == TokenKind.Eof) break;
            var ep = (int)lexer.Position;
            switch (tok.Kind)
            {
                case TokenKind.Integer:
                    operands.Add((tok.IntValue, sp));
                    break;
                case TokenKind.Real:
                    operands.Add((tok.RealValue, sp));
                    break;
                case TokenKind.Keyword:
                {
                    var op = tok.StringValue!;
                    switch (op)
                    {
                        case "q":
                            ctmStack.Push((ctmA, ctmB, ctmC, ctmD, ctmTx, ctmTy));
                            break;
                        case "Q":
                            if (ctmStack.Count > 0)
                                (ctmA, ctmB, ctmC, ctmD, ctmTx, ctmTy) = ctmStack.Pop();
                            break;
                        case "cm" when operands.Count >= 6:
                        {
                            double a = operands[0].val, b = operands[1].val, c = operands[2].val;
                            double d = operands[3].val, tx = operands[4].val, ty = operands[5].val;
                            double nA = a * ctmA + b * ctmC, nB = a * ctmB + b * ctmD;
                            double nC = c * ctmA + d * ctmC, nD = c * ctmB + d * ctmD;
                            double nTx = tx * ctmA + ty * ctmC + ctmTx, nTy = tx * ctmB + ty * ctmD + ctmTy;
                            ctmA = nA; ctmB = nB; ctmC = nC; ctmD = nD; ctmTx = nTx; ctmTy = nTy;
                            break;
                        }
                        case "re" when operands.Count >= 4:
                            if (pending.has) pathDirty = true; // second rect in one path
                            pending = (true, operands[^4].val, operands[^3].val,
                                operands[^2].val, operands[^1].val, operands[^4].startPos);
                            break;
                        case "m" or "l" or "c" or "v" or "y" or "h":
                            pathDirty = true;
                            break;
                        case "f" or "F" or "f*" or "B" or "B*" or "b" or "b*":
                            if (pending.has && !pathDirty
                                && Math.Abs(ctmB) < 1e-9 && Math.Abs(ctmC) < 1e-9)
                                rects.Add(MakeFillRect(pending, ctmA, ctmD, ctmTx, ctmTy, ep));
                            pending = default; pathDirty = false;
                            break;
                        case "n" or "S" or "s":
                            pending = default; pathDirty = false;
                            break;
                        // W/W* leave the path pending for the following paint/n op.
                    }
                    operands.Clear();
                    break;
                }
                default:
                    operands.Clear();
                    break;
            }
        }
        return rects;
    }

    /// <summary>The pending `re` painted under an axis-aligned CTM, as a device-space fill
    /// rectangle spanning the path's first operand to the paint operator.</summary>
    private static FillRectOp MakeFillRect((bool has, double x, double y, double w, double h, int spanStart) pending,
        double ctmA, double ctmD, double ctmTx, double ctmTy, int ep)
    {
        double x0 = ctmA * pending.x + ctmTx, y0 = ctmD * pending.y + ctmTy;
        double x1 = ctmA * (pending.x + pending.w) + ctmTx;
        double y1 = ctmD * (pending.y + pending.h) + ctmTy;
        return new FillRectOp
        {
            X = Math.Min(x0, x1), Y = Math.Min(y0, y1),
            W = Math.Abs(x1 - x0), H = Math.Abs(y1 - y0),
            SpanStart = pending.spanStart, SpanEnd = ep,
        };
    }

    /// <summary>Per-text-operator record for <see cref="TryCrossOperatorReplace"/>.</summary>
    private sealed class CrossTextOp
    {
        public string Text = "";
        public byte[] Bytes = Array.Empty<byte>();
        public bool IsHex;
        public int OpStart, OpEnd;
        public double TmA = 1, TmB, TmC, TmD = 1, TmTx, TmTy;
        /// <summary>The line matrix's X when the op was shown: the seat a following
        /// Td moves from, which is the op's own origin only when nothing was shown
        /// between the last Td/Tm and this op.</summary>
        public double TlmTx;
        public double CtmA = 1, CtmB, CtmC, CtmD = 1, CtmTx, CtmTy;
        public PdfDictionary? FontDict;
        public string? FontName;
        public Dictionary<int, string>? ToUnicode;
        public double FontSize = 12, Tc, Tw, KernSum;
        /// <summary>The page-space rectangle the op is clipped to (infinite when unclipped or
        /// clipped by a path that is not one rectangle): the box a right-to-left paragraph
        /// re-flows within, and the mark of which lines share a table cell.</summary>
        public (double left, double bottom, double right, double top) Clip = NoClip;
        /// <summary>Each TJ kern paired with the byte offset it applies at, so a prefix
        /// of the run can be measured at the width it actually occupies.</summary>
        public List<(int byteIndex, double amount)>? KernAt;
        public int CharStart = -1;
        public bool TmPositioned;
        public int TmXTokStart, TmXTokEnd;
        public double TmXVal;
        /// <summary>The span of the positioning Tm's <c>ty</c> operand (with <see cref="TmPositioned"/>).</summary>
        public (int start, int end) TmYTok;
        /// <summary>The <c>tx</c> operand of the <c>Td</c>/<c>TD</c> that placed this op,
        /// when one did. A Td-chained line states each glyph RELATIVE to the last, so
        /// adding to this single number carries every later glyph with it - which is how
        /// a follower shift reaches a line that states no absolute Tm of its own.</summary>
        public bool TdPositioned;
        public int TdXTokStart, TdXTokEnd;
        public double TdXVal;
        /// <summary>Byte offset of the enclosing BT keyword (-1 when none seen);
        /// graphics injected for this op (regenerated underlines) go BEFORE it,
        /// since path operators are illegal inside a text object.</summary>
        public int BtStart = -1;
        /// <summary>Set when <see cref="Bytes"/> has been REWRITTEN and no longer spells
        /// what the source operator holds - the cross-break trim is the one edit that does
        /// this to a run other than the head. A run the flow merely MOVES is re-emitted by
        /// copying its original operator bytes verbatim, which would silently discard the
        /// trim, so such a run has to be re-encoded from <see cref="Bytes"/> instead.</summary>
        public bool BytesRewritten;
    }

    /// <summary>A single-rectangle fill (`re` immediately painted by f/f*/F/B/B*/b/b*)
    /// found by <see cref="CollectFillRects"/>: the page-space rect (axis-aligned CTM
    /// assumed) plus the byte span from the `re`'s first operand through the painting
    /// operator, so the whole construct can be deleted from the stream.</summary>
    private sealed class FillRectOp
    {
        public double X, Y, W, H;
        public int SpanStart, SpanEnd;
    }

    /// <summary>
    /// Check that the page-space Y of the current text matrix
    /// (Tm.ty × CTM[3] + CTM[5]) is within tolerance of <see cref="TargetY"/>.
    /// Returns true unconditionally when TargetY is unset (page-wide replace,
    /// the default behaviour). Only handles axis-aligned scale+translate CTMs;
    /// rotation/skew degrades to "no replacement" which is safer than
    /// page-wide for the per-fragment use case.
    /// </summary>
    private bool IsAtTargetY(double tmTx, double tmTy, double ctmB, double ctmD, double ctmTy)
    {
        if (TargetY is not double targetY) return true;
        // Full Y row of the CTM: the ctmB×tmTx cross-term matters on rotated pages
        // (page /Rotate seeds a 90°/270° CTM where Y comes from the text-space X).
        var pageY = ctmB * tmTx + ctmD * tmTy + ctmTy;
        return Math.Abs(pageY - targetY) <= TargetYTolerance;
    }

    /// <summary>
    /// True when <see cref="RequiredRenderMode"/> is unset (mode-agnostic, the
    /// default), or the current text render mode equals it. Lets invisible-fragment
    /// deletion target only the Tr-3 copy of overlapping visible/invisible text.
    /// </summary>
    private bool RenderModeMatches(int renderMode)
        => RequiredRenderMode is not int required || renderMode == required;

    /// <summary>
    /// Check that the page-space X of the current text-matrix origin
    /// (Tm.tx × CTM[0] + Tm.ty × CTM[2] + CTM[4]) is within tolerance of
    /// <see cref="TargetX"/>. Returns true unconditionally when TargetX is unset
    /// (the default — X is not scoped). Companion to <see cref="IsAtTargetY"/>.
    /// </summary>
    private bool IsAtTargetX(double tmTx, double tmTy, double ctmA, double ctmC, double ctmTx)
    {
        if (TargetX is not double targetX) return true;
        var pageX = ctmA * tmTx + ctmC * tmTy + ctmTx;
        return Math.Abs(pageX - targetX) <= TargetXTolerance;
    }

    /// <summary>
    /// The search and replacement that edit, in this shown text, only the occurrence starting at
    /// <see cref="OccurrenceX"/>: that occurrence widened by its neighbours in the same shown string until no
    /// other place in the text reads the same, with the same neighbours around the replacement. Null when no
    /// occurrence starts at that X. The pair as given when no X is set, the search does not occur, the run
    /// cannot be measured, or the occurrence cannot be told apart inside its own string.
    /// </summary>
    private (string search, string replacement)? ScopeToOccurrence(ReflowReplaceState rr, PdfArray arr, string text,
        string search, string replacement, PdfReader reader)
    {
        if (OccurrenceX is not double target || _isRegex || MatchAnyOperator || MatchWholeOperator || search.Length == 0)
            return (search, replacement);
        var first = text.IndexOf(search, StringComparison.Ordinal);
        if (first < 0) return (search, replacement);
        if (ShownChars(arr, rr.currentToUnicode, rr.currentFontDict, rr.currentFontSize, rr.tcSpacing, rr.twSpacing, reader)
            is not { } chars || chars.Length != text.Length)
            return (search, replacement);
        int at = -1;
        var best = TargetXTolerance;
        for (var i = first; i >= 0; i = text.IndexOf(search, i + 1, StringComparison.Ordinal))
        {
            var d = DistanceAlongLine(rr, PenOf(rr, reader) + chars[i].x * rr.horizontalScale, target);
            if (d <= best) { best = d; at = i; }
        }
        if (at < 0) return null;
        int s = at, e = at + search.Length;
        bool Unique() => text.IndexOf(text[s..e], StringComparison.Ordinal) == s
            && text.LastIndexOf(text[s..e], StringComparison.Ordinal) == s;
        void Widen(int lo, int hi)
        {
            while (!Unique() && (s > lo || e < hi))
            {
                if (e < hi) e++;
                if (!Unique() && s > lo) s--;
            }
        }
        // The window stays inside the shown string that holds the occurrence, so that no kern is lost; only an
        // occurrence that spans kerns itself, or a string that reads the same elsewhere, is told apart beyond one.
        var element = chars[at].element;
        if (element >= 0 && chars[e - 1].element == element)
        {
            int lo = at, hi = e;
            while (lo > 0 && chars[lo - 1].element == element) lo--;
            while (hi < text.Length && chars[hi].element == element) hi++;
            Widen(lo, hi);
            if (!Unique()) (s, e) = (at, at + search.Length);
        }
        Widen(0, text.Length);
        // A code that reads as several letters is not cut.
        while (s > 0 && chars[s].inCode) s--;
        while (e < text.Length && chars[e].inCode) e++;
        if (!Unique()) return (search, replacement);
        return (text[s..e], text[s..at] + replacement + text[(at + search.Length)..e]);
    }

    /// <summary>Each character of a shown string or kerned array, aligned with its concatenated text: the
    /// text-space X it starts at and the index of the array element it comes from (-1 for a breaking kern's
    /// synthetic space), and whether it goes on with the code of the character before it, as the letters of a ligature
    /// do. Null when the font cannot be measured or a string does not read code by code.</summary>
    private static (double x, int element, bool inCode)[]? ShownChars(PdfArray arr, Dictionary<int, string>? toUnicode, PdfDictionary? fontDict,
        double fontSize, double tc, double tw, PdfReader reader)
    {
        if (fontDict is null || fontSize == 0) return null;
        FontMetrics? metrics;
        try { metrics = FontMetrics.FromFontDict(fontDict, reader); } catch { return null; }
        if (metrics is null) return null;
        var js = new TjSplitComputeState { metrics = metrics, isCid = metrics.IsCid, codes = ShowCodespace.OfShown(fontDict, reader), fontSize = fontSize, tc = tc, tw = tw };
        var rule = TjBreakRuleOf(arr, toUnicode, fontDict, reader);
        var codes = js.codes;
        var chars = new List<(double x, int element, bool inCode)>();
        var last = '\0';
        double x = 0;
        for (var i = 0; i < arr.Count; i++)
        {
            if (arr[i] is PdfString str)
            {
                var dec = DecodeString(str.Value, toUnicode, fontDict, reader);
                if (dec.Length == 0) continue;
                var width = str.Value.Length == dec.Length ? 1 : str.Value.Length == dec.Length * 2 ? 2 : 0;
                var before = chars.Count;
                for (var at = 0; at < str.Value.Length;)
                {
                    var length = Math.Max(1, width > 0 ? width : codes?.CodeLength(str.Value, at) ?? 1);
                    var code = str.Value[at..Math.Min(at + length, str.Value.Length)];
                    var read = width > 0 ? 1 : DecodeString(code, toUnicode, fontDict, reader).Length;
                    for (var k = 0; k < read; k++) chars.Add((x, i, k > 0));
                    x += AdvOf(js, code);
                    at += length;
                }
                if (chars.Count - before != dec.Length) return null;
                last = dec[^1];
            }
            else
            {
                var v = ToDouble(arr[i]);
                if (rule.Breaks(v) && chars.Count > 0 && last != ' ') { chars.Add((x, -1, false)); last = ' '; }
                x += -v * fontSize / 1000.0;
            }
        }
        return chars.ToArray();
    }

    private static double ToDouble(PdfObject obj) => obj switch
    {
        PdfInteger pi => pi.Value,
        PdfReal pr => pr.Value,
        _ => 0
    };

    /// <summary>Replace matches in <paramref name="text"/> for the current search.
    /// Honours <see cref="ReplaceFirstOnly"/>.</summary>
    private string ApplyReplace(string text, string normalizedSearch, string replacement)
    {
        if (MatchAnyOperator)
        {
            _replacementCount++;
            return replacement;
        }
        if (_isRegex && _regexPattern is not null)
        {
            if (ReplaceFirstOnly)
            {
                var match = _regexPattern.Match(text);
                if (!match.Success) return text;
                _replacementCount++;
                return Compat.Concat(text.AsSpan(0, match.Index), replacement.AsSpan(),
                    text.AsSpan(match.Index + match.Length));
            }
            _replacementCount += _regexPattern.Matches(text).Count;
            return _regexPattern.Replace(text, replacement);
        }
        if (ReplaceFirstOnly)
        {
            int idx = text.IndexOf(normalizedSearch, StringComparison.Ordinal);
            if (idx < 0) return text;
            _replacementCount++;
            return Compat.Concat(text.AsSpan(0, idx), replacement.AsSpan(),
                text.AsSpan(idx + normalizedSearch.Length));
        }
        _replacementCount += CountOccurrences(text, normalizedSearch);
        return text.Replace(normalizedSearch, replacement, StringComparison.Ordinal);
    }

    /// <summary>
    /// Embed a Type0/CID fallback font — from the source font's own family when
    /// installed, else a script-appropriate face — that contains the glyphs for
    /// <paramref name="text"/>, and return its resource name plus the 2-byte
    /// glyph-id string. Used when the source font can't encode a non-Latin1
    /// replacement (Cyrillic/CJK not in its subset) so the run renders AND stays
    /// searchable via the embedder's /ToUnicode CMap. Re-embeds the source font's
    /// own family when installed (e.g. TimesNewRoman / FangSong / SimHei), else a
    /// script-appropriate face. Returns null when no suitable TTF is available
    /// (caller keeps the Standard-14 Latin path).
    /// </summary>
    private static (string resName, byte[] hexIds)? TryEmbedCidFallback(
        PdfDictionary pageDict, PdfReader reader, string text, PdfDictionary? sourceFontDict,
        string? forcedFamily = null, string? preferredFamily = null) =>
        EmbedFirstCovering(pageDict, reader, text, SubstituteFamilies(reader, text, sourceFontDict, forcedFamily, preferredFamily));

    /// <summary>Whether the face <see cref="TryEmbedCidFallback"/> takes for the text has a glyph for each character of it.</summary>
    private static bool SubstituteDraws(PdfReader reader, string text, PdfDictionary? sourceFontDict, string? forcedFamily, string? preferredFamily) =>
        FirstCovering(text, SubstituteFamilies(reader, text, sourceFontDict, forcedFamily, preferredFamily)) is { covers: true };

    /// <summary>The families to look for a substitute face in, the best first.</summary>
    private static List<string?> SubstituteFamilies(PdfReader reader, string text, PdfDictionary? sourceFontDict,
        string? forcedFamily, string? preferredFamily)
    {
        var srcFamily = SourceFontFamily(sourceFontDict, reader);
        // A forced family (the explicit-ReplaceFonts assignment redress) replaces the
        // whole family-preserving walk: the substitution scan already chose the face.
        var candidates = forcedFamily is { Length: > 0 }
            ? new List<string?> { forcedFamily }
            : new List<string?> { preferredFamily, srcFamily };
        if (forcedFamily is { Length: > 0 })
        {
            candidates.Add("TimesNewRoman");
            candidates.Add("Arial");
            return candidates;
        }
        // A legacy-codepage family name carries a charset suffix the installed face
        // does not ("FangSong_GB2312" names the same family as "FangSong") - the
        // reference preserves the FAMILY: its replacement reads back as FangSong.
        var suffixCut = srcFamily?.IndexOf('_') ?? -1;
        if (suffixCut > 0) candidates.Add(srcFamily!.Substring(0, suffixCut));
        // A PostScript name carries the foundry's tag ("Arial-BoldMT", "TimesNewRomanPSMT")
        // that no installed face is named by; without it the same family and style resolve,
        // so a bold sans run is replaced in bold sans rather than in the Times default.
        if (WithoutFoundryTag(srcFamily) is { } untagged && untagged != srcFamily)
            candidates.Add(untagged);
        // SimSun is the default Han substitute (even with
        // FangSong available in the SYSTEM, CJK replacements read back as SimSun); a
        // FangSong result comes from the source family above or from a
        // CALLER-REGISTERED source, which outranks the system default (measured:
        // with the test-data Fonts folder registered, a SimHei-sourced replacement
        // whose family is not installed reads back as the folder's FangSong).
        if (ContainsCjk(text))
        {
            if (FontRepository.FindRegisteredCoveringFamily(text) is { } regFamily)
                candidates.Add(regFamily);
            candidates.Add("SimSun");
            candidates.Add("FangSong");
            candidates.Add("MS Gothic");
        }
        // The standard substitute is Times New Roman (probed: a Cyrillic and a Latin-1
        // replacement into an unresolvable CID face both come back in Times); Arial is the
        // last resort for glyphs Times lacks.
        candidates.Add("TimesNewRoman");
        candidates.Add("Arial");
        return candidates;
    }

    // The foundry tags a PostScript font name ends with: Monotype's "MT" and the "PS" of
    // the PostScript-flavoured faces, on the family and on the styled name alike.
    private static readonly string[] FoundryTags = { "PSMT", "MT", "PS" };

    /// <summary>The family name without its foundry tag, on both sides of the style
    /// separator: "Arial-BoldMT" gives "Arial-Bold", "TimesNewRomanPS-BoldMT" gives
    /// "TimesNewRoman-Bold". Null for an empty name.</summary>
    private static string? WithoutFoundryTag(string? family)
    {
        if (string.IsNullOrEmpty(family)) return null;
        var parts = family!.Split('-');
        for (var i = 0; i < parts.Length; i++)
        {
            foreach (var tag in FoundryTags)
            {
                if (parts[i].Length > tag.Length && parts[i].EndsWith(tag, StringComparison.Ordinal))
                {
                    parts[i] = parts[i].Substring(0, parts[i].Length - tag.Length);
                    break;
                }
            }
        }
        return string.Join("-", parts);
    }

    /// <summary>Embed the first candidate family that resolves and covers every
    /// non-ASCII glyph of <paramref name="text"/> (first resolvable as best-effort
    /// when none covers), as a Type0/CID subset in the page's font dict.</summary>
    private static (string resName, byte[] hexIds)? EmbedFirstCovering(
        PdfDictionary pageDict, PdfReader reader, string text, List<string?> candidates)
    {
        if (FirstCovering(text, candidates) is not { } face) return null;
        try
        {
            var fonts = GetOrCreatePageFontDict(pageDict, reader);
            return Type0FontEmbedder.Embed(fonts, face.ttf, face.family, text, stripSpacesInBaseFont: true, missingCharactersReadBack: false);
        }
        catch { return null; }
    }

    /// <summary>The first candidate family that resolves and covers every non-ASCII character of the text; the first that
    /// resolves when none covers.</summary>
    private static (byte[] ttf, string family, bool covers)? FirstCovering(string text, List<string?> candidates)
    {
        // The non-ASCII characters that actually need a glyph in the fallback face.
        var need = text.Where(c => c > 0x7F).Distinct().ToArray();

        byte[]? firstAvail = null;
        var firstFamily = "";
        foreach (var c in candidates)
        {
            if (string.IsNullOrEmpty(c)) continue;
            byte[]? t;
            try { t = FontRepository.GetTtfDataForSubstitution(c); } catch { t = null; }
            if (t is not { Length: > 12 }) continue;
            if (firstAvail is null) { firstAvail = t; firstFamily = c; }
            // Prefer a face that actually covers every needed non-ASCII glyph —
            // the source family may be a Latin-only subset with no Hebrew/CJK.
            try
            {
                var gp = new GlyphOutlineParser(t);
                // (an isolated Arabic form is covered by its letter: the face draws it so)
                if (need.All(ch => (gp.CMap.TryGetValue(ch, out var g) && g != 0)
                        || (ArabicShaper.BaseOfIsolated(ch) is var b and not '\0' && gp.CMap.ContainsKey(b))))
                    return (t, c, true);
            }
            catch { /* unparseable — skip */ }
        }
        return firstAvail is null ? null : (firstAvail, firstFamily, false); // best-effort
    }

    /// <summary>
    /// Embed Times New Roman as a Type0/Identity-H subset covering <paramref name="text"/>
    /// and return its resource name + 2-byte glyph-id string. Used to font-switch a run
    /// whose source subset lacks glyphs for (Latin) replacement chars by substituting
    /// the whole run in Times. Returns null when Times isn't resolvable.
    /// </summary>
    private static (string resName, byte[] hexIds)? EmbedTimesCidForRun(
        PdfDictionary pageDict, PdfReader reader, string text, PdfDictionary? sourceFontDict, string? preferredFamily = null)
    {
        // Prefer re-embedding the SOURCE font's own family when it's installed (keep the
        // family, e.g. an Arial subset → Arial), else fall back to Times New Roman
        // (the source family isn't available to expand, e.g. Bookman/Folio not installed).
        byte[]? ttf = null;
        string family = "TimesNewRoman";
        // The stand-in keeps the replaced run's weight and slope, so a bold run does not
        // come back regular; the unstyled names close the list for the faces that do not
        // resolve a styled variant.
        var styled = "TimesNewRoman" + TimesStyleSuffix(sourceFontDict, reader);
        foreach (var fam in new[] { preferredFamily, SourceFontFamily(sourceFontDict, reader), styled, "TimesNewRoman", "Times New Roman", "Times" })
        {
            if (string.IsNullOrEmpty(fam)) continue;
            byte[]? t;
            try { t = FontRepository.GetTtfData(fam); } catch { t = null; }
            if (t is { Length: > 12 }) { ttf = t; family = fam; break; }
        }
        if (ttf is null) return null;
        try
        {
            var fonts = GetOrCreatePageFontDict(pageDict, reader);
            var emb = Type0FontEmbedder.Embed(fonts, ttf, family, text, stripSpacesInBaseFont: true, missingCharactersReadBack: false);
            RecordSwitchedFont(family);
            return emb;
        }
        catch { return null; }
    }

    /// <summary>
    /// Make ResolveFonts accessible for text replacement.
    /// </summary>
    internal static Dictionary<string, PdfDictionary> ResolveFonts(PdfDictionary pageDict, PdfReader reader)
        => TextAbsorber.ResolveFonts(pageDict, reader);
}
