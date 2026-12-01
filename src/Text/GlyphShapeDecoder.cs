using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

/// <summary>
/// Last-resort decoder for symbolic embedded TrueType fonts that carry NO
/// Unicode semantics at all — no /Encoding, no /ToUnicode, a post table
/// without glyph names and only a (1,0)/(3,0)-PUA cmap (the
/// subsets some converters write, whose codes are sequential-by-first-use bytes). This decoder
/// recognises each glyph by its OUTLINE SHAPE,
/// matching the embedded outlines against reference
/// shapes cut from the installed faces - Latin, Hebrew and Russian letters, digits and marks.
///
/// Gate (3-state machine, locked path): a code below 0x20 proves the
/// font is not character-coded and locks shape recognition on for the font.
/// Fonts that only ever show letter-plausible codes are left to the normal
/// decode chain (identity-like WinAnsi fallback).
/// </summary>
internal static class GlyphShapeDecoder
{
    private sealed class FontEntry
    {
        public bool Locked;
        public GlyphOutlineParser? Outlines;
        public Dictionary<byte, string>? CodeToText;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PdfDictionary, FontEntry> _cache = new();

    public static string? TryDecode(byte[] bytes, PdfDictionary fontDict, PdfReader reader)
    {
        if (bytes.Length == 0) return null;
        var entry = GetEntry(fontDict, reader);
        if (entry?.Outlines is null) return null;
        lock (entry)
        {
            if (!entry.Locked)
            {
                if (bytes.Any(b => b < 0x20)) { entry.Locked = true; }
                if (!entry.Locked) return null;
            }
            entry.CodeToText ??= ClassifyFont(entry.Outlines, fontDict, reader);
            var sb = new StringBuilder(bytes.Length);
            foreach (var b in bytes)
                sb.Append(entry.CodeToText.TryGetValue(b, out var s) ? s : ((char)b).ToString());
            return sb.ToString();
        }
    }

    private static FontEntry? GetEntry(PdfDictionary fontDict, PdfReader reader)
    {
        if (_cache.TryGetValue(fontDict, out var cached)) return cached;
        var entry = new FontEntry();
        if (fontDict.GetName("Subtype") == "TrueType"
            && reader.ResolveDict(fontDict.Get("FontDescriptor")) is { } fd
            && reader.ResolveStream(fd.Get("FontFile2")) is { } ff2)
        {
            try
            {
                var parser = new GlyphOutlineParser(reader.DecodeStream(ff2));
                parser.MirrorSymbolPuaEntries();
                if (parser.CMap.Count > 0) entry.Outlines = parser;
            }
            catch { /* malformed font program: stay ineligible */ }
        }
        _cache.AddOrUpdate(fontDict, entry);
        return entry;
    }

    /// <summary>
    /// The text of every code the font program maps, decided for the font as a whole: these
    /// subsets give each character they show one code, so two codes never read as the same
    /// character - each character goes to the glyph that looks most like it, read in the
    /// words the document shows.
    /// </summary>
    private static Dictionary<byte, string> ClassifyFont(GlyphOutlineParser outlines, PdfDictionary fontDict, PdfReader reader)
    {
        var map = new Dictionary<byte, string>();
        var codes = new List<byte>();
        var shapes = new List<GlyphOutline>();
        var blanks = new HashSet<byte>();
        for (var code = 0; code <= byte.MaxValue; code++)
        {
            if (!outlines.CMap.TryGetValue(code, out var gid)) continue;
            var outline = outlines.GetOutline(gid);
            // A mapped glyph with no ink is the font's space.
            if (outline is null || outline.Contours.Length == 0) { map[(byte)code] = " "; blanks.Add((byte)code); continue; }
            codes.Add((byte)code);
            shapes.Add(outline);
        }
        IReadOnlyList<int[]> Words() => GlyphShapeUsage.Words(fontDict, reader, blanks)
            .Select(word => word.Select(code => codes.IndexOf(code)).ToArray()).ToList();
        var chars = GlyphShapeClassifier.ClassifyAll(shapes, outlines.UnitsPerEm, Words);
        for (var i = 0; i < codes.Count; i++)
            map[codes[i]] = (chars[i] ?? (char)codes[i]).ToString();
        return map;
    }
}

/// <summary>
/// Matches the glyph outlines of one font against reference character shapes. Both sides
/// are filled into a bounding-box-normalised occupancy grid and an em-anchored one; a
/// candidate's score is the grid agreement (IoU) minus penalties on what the grids do not
/// show: the em-relative measures (height, width, descender) that the normalisation
/// removes - they separate 'C' from 'c' and 'O' from 'o' - and the count of outline parts
/// and holes, which no stroke weight changes. The font's glyphs then take their characters
/// together, each character going to the glyph that looks most like it.
/// </summary>
internal static class GlyphShapeClassifier
{
    private const int N = 24;              // occupancy grid resolution
    private const int M = 16;              // em-anchored grid resolution
    private const double MinScore = 0.35;  // below this, no candidate is credible
    private const double ShapeWeight = 0.55, PlacementWeight = 0.45;
    private const double HeightPenalty = 0.8, WidthPenalty = 0.3, DescentPenalty = 0.8;
    private const double TopologyPenalty = 0.1;   // per outline part or hole the two shapes differ by...
    private const int TopologyDifferenceCap = 2;  // ...up to this many of each
    private const int ChordsPerCurve = 8;
    private const int CellsPerByte = 8;

    // Characters first shown next to one another come from the same words, and these
    // subsets number their codes by first use: a glyph whose neighbours (this many codes
    // to either side) clearly read as letters of one script is the likelier a letter of
    // that script itself, one among digits a digit - which is what tells ח from n, ס from
    // o and 7 from z in a face that draws them alike, and Cyrillic А from Latin A, drawn
    // the same in every face. Weighed only in a font that shows a script beside Latin.
    private const int NeighbourSpan = 3;
    private const double NeighbourBonus = 0.15;

    // A glyph reads clearly as a kind when its best candidate leads those of every other
    // kind by this much; a script is the font's when this many glyphs clearly read as it.
    private const double ClearLead = 0.03;
    private const int MinScriptGlyphs = 3;

    // A glyph reads as a character another glyph has taken when its own next choice
    // scores this much lower: two hyphens of a font are both hyphens.
    private const double ShareMargin = 0.25;

    // The Hebrew final forms with the plain letters whose upper part they repeat: a final
    // form settles on another when its upper part agrees this well with that one's sister
    // in the font, and this much better than with its own.
    private static readonly (char Final, string Sisters)[] FinalForms =
        { ('ך', "רדכ"), ('ץ', "צ"), ('ן', "ו"), ('ף', "פ") };
    private const double SisterMatch = 0.8, SisterLead = 0.1;

    // Times the words read a font's glyphs again at the most.
    private const int WordRounds = 4;

    private enum Kind { Other, Latin, Hebrew, Cyrillic, Digit }

    // Em-anchored window shared by both sides: x spans one em centred on the
    // glyph bbox centre; y spans baseline−0.30 em … baseline+0.80 em (row 0 = top).
    private const double EmYTop = 0.80, EmYBot = 0.30;

    private sealed class Shape
    {
        public byte[] Grid = System.Array.Empty<byte>();    // bbox-stretched; a bit per cell
        public byte[] EmGrid = System.Array.Empty<byte>();  // em-anchored (size/position preserved)
        public double RelH, RelW, RelBot;  // bbox height/width per em; descent below baseline per em
        public int Parts, Holes;           // separate outlines; counters inside them
    }

    /// <summary>A character's shape in one face. A Hebrew face sets its digits to the height
    /// of its letters, where a Latin face sets them to the capitals: a digit cut to letter
    /// height is a shape of its own, tried only for a font that shows Hebrew.</summary>
    private readonly record struct Reference(char Ch, Shape Shape, bool LetterHeightDigit);

    private const string Digits = "0123456789";
    private const string HebrewLetters = "אבגדהוזחטיךכלםמןנסעףפץצקרשת";
    private const char HebrewHeightLetter = 'ב';  // a letter of plain square height
    private const string CyrillicLetters = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя";

    // Latin letters with the accented ones of the western languages (an accent is one
    // more outline part, which tells it from the bare letter - but for the small i, whose
    // dot is a part already: its accented forms are left out), digits and the
    // punctuation/symbol repertoire these subsets are observed to use, the Hebrew letters
    // with their final forms and the Russian alphabet.
    private const string Candidates =
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz" + Digits +
        ".,:;/()+-_@®&%!?'\"*=€ß" +
        "àáâãäåçèéêëñòóôõöùúûüýÀÁÂÃÄÅÇÈÉÊËÌÍÎÏÑÒÓÔÕÖÙÚÛÜÝ" + HebrewLetters + CyrillicLetters;

    // Shapes whose OUTPUT differs from the character actually drawn:
    // small filled bullet separators (disc, diamond
    // or square dingbats) classify as '®' (bate_map 0x3d→®) — register the
    // bullet shapes under that output so they decode accordingly.
    private static readonly (char Shape, char Output)[] AliasCandidates =
        { ('•', '®'), ('◆', '®'), ('●', '®'), ('■', '®'), ('▪', '®') };

    // Several reference faces blunt single-typeface idiosyncrasies (a Verdana
    // '2' catches grotesque '2's that Arial's misses), in the regular and the bold
    // weight - a heavy glyph agrees poorly with a light shape of the same letter - and
    // the symbol face that holds the bullets.
    private static readonly string[] ReferenceFonts =
    {
        "Arial", "Verdana", "Tahoma", "Calibri", "Segoe UI", "Times New Roman", "Courier New", "Microsoft Sans Serif",
        "Arial-Bold", "Verdana-Bold", "Tahoma-Bold", "Calibri-Bold", "Segoe UI-Bold", "Times New Roman-Bold", "Courier New-Bold",
        "Segoe UI Symbol",
    };

    private static List<Reference>? _refs;
    private static readonly object _initLock = new();

    /// <summary>The characters of one font's glyphs, given in code order; null where no
    /// candidate is credible. <paramref name="words"/> gives the words the font shows, as
    /// glyph indexes (-1 for a code that is no glyph), for a font that shows a script
    /// beside Latin.</summary>
    public static char?[] ClassifyAll(IReadOnlyList<GlyphOutline> glyphs, int unitsPerEm, System.Func<IReadOnlyList<int[]>>? words = null)
    {
        var refs = _refs;
        if (refs is null)
        {
            lock (_initLock) { refs = _refs ??= BuildReferenceShapes(); }
        }

        var shapes = new Shape?[glyphs.Count];
        var scores = new Dictionary<char, double>[glyphs.Count];
        for (var g = 0; g < glyphs.Count; g++)
        {
            scores[g] = new Dictionary<char, double>();
            shapes[g] = RasterizeOutline(glyphs[g], unitsPerEm);
            if (shapes[g] is { } shape) AddBestScores(scores[g], shape, refs, letterHeightDigits: false);
        }
        // A font shows one script beside Latin - the one most of its glyphs clearly read
        // as, a few at the least; the letters of another are no candidates.
        var kinds = ClearKinds(scores);
        var script = new[] { Kind.Hebrew, Kind.Cyrillic }.MaxBy(kind => kinds.Count(k => k == kind));
        if (kinds.Count(k => k == script) < MinScriptGlyphs) script = Kind.Latin;
        foreach (var candidates in scores)
        {
            foreach (var ch in candidates.Keys.Where(c => KindOf(c) is Kind.Hebrew or Kind.Cyrillic && KindOf(c) != script).ToList())
                candidates.Remove(ch);
        }
        if (script == Kind.Latin) return Assign(scores);

        if (script == Kind.Hebrew)
        {
            for (var g = 0; g < glyphs.Count; g++)
                if (shapes[g] is { } shape) AddBestScores(scores[g], shape, refs, letterHeightDigits: true);
        }
        kinds = ClearKinds(scores);
        for (var g = 0; g < glyphs.Count; g++)
        {
            foreach (var ch in scores[g].Keys.ToList())
                scores[g][ch] += NeighbourBonus * ShareAround(kinds, g, KindOf(ch));
        }
        // The words read the glyphs again: what a reading rules out goes, and the font is
        // read anew, until no reading rules out more.
        var chars = Assign(scores);
        var shown = words?.Invoke();
        for (var round = 0; round < WordRounds; round++)
        {
            var changed = shown is not null && KeepWordsInScript(scores, chars, shown, script);
            if (script == Kind.Hebrew)
                changed = (shown is not null && KeepFinalFormsAtEnds(scores, chars, shown)) | SettleFinalForms(scores, chars, glyphs) | changed;
            if (!changed) break;
            chars = Assign(scores);
        }
        return chars;
    }

    /// <summary>
    /// A word does not mix scripts: a glyph read as a Latin letter whose neighbouring letters,
    /// in every word that shows it, read as letters of the font's script - one at the least -
    /// is a letter of that script, and only the letters of that script are its candidates.
    /// </summary>
    private static bool KeepWordsInScript(Dictionary<char, double>[] scores, char?[] chars, IReadOnlyList<int[]> words, Kind script)
    {
        var inScript = new int[chars.Length];
        var latin = new int[chars.Length];
        bool IsLetter(int glyph) => glyph >= 0 && chars[glyph] is { } c && char.IsLetter(c);
        foreach (var word in words)
        {
            for (var i = 0; i < word.Length; i++)
            {
                if (!IsLetter(word[i])) continue;
                foreach (var step in new[] { -1, 1 })
                {
                    var j = i + step;
                    while (j >= 0 && j < word.Length && !IsLetter(word[j])) j += step;
                    if (j < 0 || j >= word.Length) continue;
                    var kind = KindOf(chars[word[j]]!.Value);
                    if (kind == script) inScript[word[i]]++;
                    else if (kind == Kind.Latin) latin[word[i]]++;
                }
            }
        }
        var changed = false;
        for (var g = 0; g < chars.Length; g++)
        {
            if (chars[g] is not { } ch || KindOf(ch) != Kind.Latin || inScript[g] == 0 || latin[g] > 0
                || !scores[g].Keys.Any(c => KindOf(c) == script)) continue;
            foreach (var c in scores[g].Keys.Where(c => KindOf(c) != script).ToList()) scores[g].Remove(c);
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// A final form ends its word - the word's left end on the page, Hebrew running right to
    /// left: a glyph read as a final form with a letter to its left in every word that shows
    /// it is no final form.
    /// </summary>
    private static bool KeepFinalFormsAtEnds(Dictionary<char, double>[] scores, char?[] chars, IReadOnlyList<int[]> words)
    {
        var atEnd = new int[chars.Length];
        var inside = new int[chars.Length];
        foreach (var word in words)
        {
            var letterBefore = false;
            foreach (var glyph in word)
            {
                if (glyph < 0 || chars[glyph] is not { } c || !char.IsLetter(c)) continue;
                if (letterBefore) inside[glyph]++; else atEnd[glyph]++;
                letterBefore = true;
            }
        }
        var changed = false;
        for (var g = 0; g < chars.Length; g++)
        {
            if (chars[g] is not { } ch || !IsFinalForm(ch) || inside[g] == 0 || atEnd[g] > 0
                || !scores[g].Keys.Any(c => KindOf(c) == Kind.Hebrew && !IsFinalForm(c))) continue;
            foreach (var c in scores[g].Keys.Where(IsFinalForm).ToList()) scores[g].Remove(c);
            changed = true;
        }
        return changed;
    }

    private static bool IsFinalForm(char c) => c is 'ך' or 'ם' or 'ן' or 'ף' or 'ץ';

    /// <summary>
    /// A final form is its plain sister drawn on below the baseline, and above the baseline
    /// it looks like the font's own sister: a glyph read as one final form whose upper part
    /// is clearly that of another final form's sister in the font is that final form.
    /// </summary>
    private static bool SettleFinalForms(Dictionary<char, double>[] scores, char?[] chars, IReadOnlyList<GlyphOutline> glyphs)
    {
        var tops = new byte[]?[glyphs.Count];
        byte[]? Top(int g) => tops[g] ??= TopGrid(glyphs[g]);
        double Sister(int glyph, string sisters)
        {
            var best = 0.0;
            for (var h = 0; h < chars.Length; h++)
            {
                if (h == glyph || chars[h] is not { } c || sisters.IndexOf(c) < 0 || Top(h) is not { } other || Top(glyph) is not { } top) continue;
                best = System.Math.Max(best, Agreement(top, other));
            }
            return best;
        }
        var changed = false;
        for (var g = 0; g < chars.Length; g++)
        {
            if (chars[g] is not { } ch) continue;
            var own = System.Array.FindIndex(FinalForms, f => f.Final == ch);
            if (own < 0) continue;
            var agreement = FinalForms.Select(f => Sister(g, f.Sisters)).ToArray();
            var best = System.Array.IndexOf(agreement, agreement.Max());
            if (best == own || agreement[best] < SisterMatch || agreement[best] - agreement[own] < SisterLead) continue;
            scores[g][FinalForms[best].Final] = scores[g].Values.Max() + ClearLead;
            changed = true;
        }
        return changed;
    }

    private static Kind KindOf(char c)
    {
        if (c >= HebrewLetters[0] && c <= HebrewLetters[^1]) return Kind.Hebrew;
        if (CyrillicLetters.Contains(c)) return Kind.Cyrillic;
        if (char.IsLetter(c)) return Kind.Latin;
        return char.IsDigit(c) ? Kind.Digit : Kind.Other;
    }

    /// <summary>The kind each glyph clearly reads as: that of its best candidate, when no
    /// candidate of another kind comes within <see cref="ClearLead"/> of it.</summary>
    private static Kind[] ClearKinds(Dictionary<char, double>[] scores)
    {
        var kinds = new Kind[scores.Length];
        for (var g = 0; g < scores.Length; g++)
        {
            if (scores[g].Count == 0) continue;
            var top = scores[g].MaxBy(kv => kv.Value);
            var kind = KindOf(top.Key);
            if (scores[g].All(kv => KindOf(kv.Key) == kind || kv.Value <= top.Value - ClearLead)) kinds[g] = kind;
        }
        return kinds;
    }

    /// <summary>Among the glyphs within <see cref="NeighbourSpan"/> of this one that clearly
    /// read as letters or digits, the share that are of the kind - among all the font's, where
    /// no neighbour reads clearly; none for what is neither letter nor digit.</summary>
    private static double ShareAround(Kind[] kinds, int glyph, Kind kind)
    {
        if (kind == Kind.Other) return 0;
        foreach (var span in new[] { NeighbourSpan, kinds.Length })
        {
            var all = 0; var same = 0;
            for (var g = System.Math.Max(0, glyph - span); g <= System.Math.Min(kinds.Length - 1, glyph + span); g++)
            {
                if (g == glyph || kinds[g] == Kind.Other) continue;
                all++;
                if (kinds[g] == kind) same++;
            }
            if (all > 0) return (double)same / all;
        }
        return 0;
    }

    /// <summary>Each character's best score over the reference faces, into <paramref name="best"/>.</summary>
    private static void AddBestScores(Dictionary<char, double> best, Shape shape, List<Reference> refs, bool letterHeightDigits)
    {
        foreach (var reference in refs)
        {
            if (reference.LetterHeightDigit != letterHeightDigits) continue;
            var score = Score(shape, reference.Shape);
            if (score >= MinScore && (!best.TryGetValue(reference.Ch, out var known) || score > known)) best[reference.Ch] = score;
        }
    }

    private static double Score(Shape glyph, Shape reference)
    {
        var topology = System.Math.Min(TopologyDifferenceCap, System.Math.Abs(glyph.Parts - reference.Parts))
                     + System.Math.Min(TopologyDifferenceCap, System.Math.Abs(glyph.Holes - reference.Holes));
        var penalty = HeightPenalty * System.Math.Abs(glyph.RelH - reference.RelH)
                    + WidthPenalty * System.Math.Abs(glyph.RelW - reference.RelW)
                    + DescentPenalty * System.Math.Abs(glyph.RelBot - reference.RelBot)
                    + TopologyPenalty * topology;
        // Full agreement is worth one: a penalty that leaves less than the minimum settles it.
        if (ShapeWeight + PlacementWeight - penalty < MinScore) return 0;
        return ShapeWeight * Agreement(glyph.Grid, reference.Grid)          // pure shape, size-independent
             + PlacementWeight * Agreement(glyph.EmGrid, reference.EmGrid)  // size and baseline position: C/c, I/l/1/t
             - penalty;
    }

    /// <summary>Cells both grids fill over cells either fills.</summary>
    private static double Agreement(byte[] a, byte[] b)
    {
        var inter = 0; var union = 0;
        for (var i = 0; i < a.Length; i++)
        {
            inter += Compat.PopCount((byte)(a[i] & b[i]));
            union += Compat.PopCount((byte)(a[i] | b[i]));
        }
        return union == 0 ? 0 : (double)inter / union;
    }

    /// <summary>
    /// The assignment of characters to glyphs with the highest total score, a character
    /// going to one glyph (the Hungarian method). Each glyph also has a column of its own,
    /// worth its best score less <see cref="ShareMargin"/> and never under the bare
    /// minimum: there it reads as its best candidate whoever else has taken it - or as
    /// nothing, without one - and costs no other glyph its match.
    /// </summary>
    private static char?[] Assign(Dictionary<char, double>[] scores)
    {
        var n = scores.Length;
        var chars = scores.SelectMany(s => s.Keys).Distinct().OrderBy(c => c).ToList();
        var m = chars.Count + n;
        var value = new double[n, m];
        var best = new char?[n];
        for (var g = 0; g < n; g++)
        {
            for (var j = 0; j < chars.Count; j++)
                if (scores[g].TryGetValue(chars[j], out var score)) value[g, j] = score;
            value[g, chars.Count + g] = MinScore;
            if (scores[g].Count == 0) continue;
            var top = scores[g].MaxBy(kv => kv.Value);
            best[g] = top.Key;
            value[g, chars.Count + g] = System.Math.Max(MinScore, top.Value - ShareMargin);
        }

        // Rows and columns are 1-based; column 0 is the method's scratch column.
        var u = new double[n + 1]; var v = new double[m + 1];
        var rowOfColumn = new int[m + 1]; var previous = new int[m + 1];
        for (var row = 1; row <= n; row++)
        {
            rowOfColumn[0] = row;
            var column = 0;
            var slack = new double[m + 1]; var used = new bool[m + 1];
            for (var j = 0; j <= m; j++) slack[j] = double.MaxValue;
            do
            {
                used[column] = true;
                var current = rowOfColumn[column]; var delta = double.MaxValue; var next = 0;
                for (var j = 1; j <= m; j++)
                {
                    if (used[j]) continue;
                    var reduced = -value[current - 1, j - 1] - u[current] - v[j];
                    if (reduced < slack[j]) { slack[j] = reduced; previous[j] = column; }
                    if (slack[j] < delta) { delta = slack[j]; next = j; }
                }
                for (var j = 0; j <= m; j++)
                {
                    if (used[j]) { u[rowOfColumn[j]] += delta; v[j] -= delta; }
                    else slack[j] -= delta;
                }
                column = next;
            } while (rowOfColumn[column] != 0);
            do
            {
                var before = previous[column];
                rowOfColumn[column] = rowOfColumn[before];
                column = before;
            } while (column != 0);
        }

        var result = new char?[n];
        for (var j = 1; j <= m; j++)
        {
            var glyph = rowOfColumn[j] - 1;
            if (glyph < 0 || value[glyph, j - 1] < MinScore) continue;
            result[glyph] = j <= chars.Count ? chars[j - 1] : best[glyph];
        }
        return result;
    }

    /// <summary>Flatten the glyph's quadratic contours and scanline-fill them
    /// (even-odd) into the two comparison grids: an N×N grid stretched over the
    /// glyph bbox and an M×M em-anchored grid; row 0 = top in both.</summary>
    private static Shape? RasterizeOutline(GlyphOutline outline, double unitsPerEm)
    {
        var w = outline.XMax - outline.XMin;
        var h = outline.YMax - outline.YMin;
        if (w <= 0 || h <= 0 || unitsPerEm <= 0) return null;

        var polys = Polygons(outline);
        if (polys.Count == 0) return null;

        var em = unitsPerEm;
        var shape = new Shape
        {
            Grid = new byte[(N * N + CellsPerByte - 1) / CellsPerByte],
            EmGrid = new byte[(M * M + CellsPerByte - 1) / CellsPerByte],
            RelH = h / em,
            RelW = w / em,
            RelBot = -outline.YMin / em, // descent below the baseline (positive down)
        };
        for (var row = 0; row < N; row++)
        {
            var y = outline.YMax - (row + 0.5) * h / N;
            FillRow(shape.Grid, N, row, Crossings(polys, y), outline.XMin, w);
        }
        var ex0 = (outline.XMin + outline.XMax) / 2 - em / 2;
        for (var row = 0; row < M; row++)
        {
            var y = EmYTop * em - (row + 0.5) * (EmYTop + EmYBot) * em / M; // baseline-relative
            FillRow(shape.EmGrid, M, row, Crossings(polys, y), ex0, em);
        }
        // A contour that starts inside an odd number of the others is a hole.
        for (var i = 0; i < polys.Count; i++)
        {
            var around = 0;
            for (var j = 0; j < polys.Count; j++)
                if (j != i && Contains(polys[j], polys[i][0])) around++;
            if (around % 2 == 0) shape.Parts++; else shape.Holes++;
        }
        return shape;
    }

    private static List<List<(double X, double Y)>> Polygons(GlyphOutline outline)
    {
        var polys = new List<List<(double X, double Y)>>();
        foreach (var contour in outline.Contours)
        {
            var pts = ExpandContour(contour);
            if (pts.Count >= 3) polys.Add(pts);
        }
        return polys;
    }

    /// <summary>The part of the glyph above the baseline, filled into an N×N grid stretched over it; null for a glyph with none.</summary>
    private static byte[]? TopGrid(GlyphOutline outline)
    {
        var bottom = System.Math.Max(0, outline.YMin);
        var w = outline.XMax - outline.XMin;
        var h = outline.YMax - bottom;
        var polys = Polygons(outline);
        if (w <= 0 || h <= 0 || polys.Count == 0) return null;
        var grid = new byte[(N * N + CellsPerByte - 1) / CellsPerByte];
        for (var row = 0; row < N; row++)
            FillRow(grid, N, row, Crossings(polys, outline.YMax - (row + 0.5) * h / N), outline.XMin, w);
        return grid;
    }

    private static bool Contains(List<(double X, double Y)> poly, (double X, double Y) point)
    {
        var inside = false;
        for (var i = 0; i < poly.Count; i++)
        {
            var (x1, y1) = poly[i];
            var (x2, y2) = poly[(i + 1) % poly.Count];
            if (((y1 <= point.Y && y2 > point.Y) || (y2 <= point.Y && y1 > point.Y))
                && x1 + (point.Y - y1) / (y2 - y1) * (x2 - x1) > point.X)
                inside = !inside;
        }
        return inside;
    }

    private static List<double> Crossings(List<List<(double X, double Y)>> polys, double y)
    {
        var xs = new List<double>();
        foreach (var poly in polys)
        {
            for (var i = 0; i < poly.Count; i++)
            {
                var (x1, y1) = poly[i];
                var (x2, y2) = poly[(i + 1) % poly.Count];
                if ((y1 <= y && y2 > y) || (y2 <= y && y1 > y))
                    xs.Add(x1 + (y - y1) / (y2 - y1) * (x2 - x1));
            }
        }
        xs.Sort();
        return xs;
    }

    private static void FillRow(byte[] g, int cells, int row, List<double> xs, double x0, double span)
    {
        for (var k = 0; k + 1 < xs.Count; k += 2)
        {
            var c0 = (int)System.Math.Ceiling((xs[k] - x0) / span * cells - 0.5);
            var c1 = (int)System.Math.Floor((xs[k + 1] - x0) / span * cells - 0.5);
            for (var c = System.Math.Max(0, c0); c <= System.Math.Min(cells - 1, c1); c++)
            {
                var cell = row * cells + c;
                g[cell / CellsPerByte] |= (byte)(1 << (cell % CellsPerByte));
            }
        }
    }

    /// <summary>TrueType contour → polyline: consecutive off-curve points imply an
    /// on-curve midpoint; each quadratic segment is subdivided into chords.</summary>
    private static List<(double X, double Y)> ExpandContour(ContourPoint[] contour)
    {
        var result = new List<(double, double)>();
        if (contour.Length == 0) return result;

        // Normalise so the sequence starts on-curve.
        var pts = new List<ContourPoint>(contour);
        if (!pts[0].OnCurve)
        {
            var last = pts[^1];
            if (last.OnCurve) { pts.Insert(0, last); pts.RemoveAt(pts.Count - 1); }
            else pts.Insert(0, new ContourPoint((pts[0].X + last.X) / 2, (pts[0].Y + last.Y) / 2, true));
        }

        var n = pts.Count;
        var i = 0;
        while (i < n)
        {
            var cur = pts[i];
            var next = pts[(i + 1) % n];
            if (next.OnCurve)
            {
                result.Add((cur.X, cur.Y));
                i++;
                continue;
            }
            // cur (on) → next (off) → after: quadratic; synthesise the implied
            // on-curve point when two off-curve points are adjacent.
            var after = pts[(i + 2) % n];
            var end = after.OnCurve
                ? after
                : new ContourPoint((next.X + after.X) / 2, (next.Y + after.Y) / 2, true);
            result.Add((cur.X, cur.Y));
            for (var t = 1; t < ChordsPerCurve; t++)
            {
                var tt = t / (double)ChordsPerCurve;
                var mt = 1 - tt;
                result.Add((mt * mt * cur.X + 2 * mt * tt * next.X + tt * tt * end.X,
                            mt * mt * cur.Y + 2 * mt * tt * next.Y + tt * tt * end.Y));
            }
            if (after.OnCurve) i += 2;
            else { pts[(i + 1) % n] = end; i++; }
        }
        return result;
    }

    /// <summary>
    /// The reference shapes, read from the installed faces' font files: each candidate's
    /// outline goes through the very same <see cref="RasterizeOutline"/> the subject glyph
    /// uses, so both sides are filled by one rasteriser, with identical grids and identical
    /// relative measures. A face without a candidate's glyph adds no shape for it.
    /// </summary>
    private static List<Reference> BuildReferenceShapes()
    {
        var refs = new List<Reference>();
        var pairs = new List<(char Shape, char Output)>();
        foreach (var c in Candidates) pairs.Add((c, c));
        pairs.AddRange(AliasCandidates);
        foreach (var fontName in ReferenceFonts)
        {
            try
            {
                var bytes = SystemFontResolver.Resolve(fontName);
                if (bytes is null || bytes.Length == 0) continue;
                var parser = new GlyphOutlineParser(bytes);
                Shape? ShapeOf(char ch, double scale = 1) =>
                    parser.CMap.TryGetValue(ch, out var gid) && gid != 0 && parser.GetOutline(gid) is { } outline
                        ? RasterizeOutline(outline, parser.UnitsPerEm / scale)
                        : null;

                foreach (var (shapeCh, ch) in pairs)
                    if (ShapeOf(shapeCh) is { } shape) refs.Add(new Reference(ch, shape, false));

                if (ShapeOf(HebrewHeightLetter) is not { } letter || ShapeOf(Digits[0]) is not { } zero) continue;
                foreach (var digit in Digits)
                    if (ShapeOf(digit, letter.RelH / zero.RelH) is { } cut) refs.Add(new Reference(digit, cut, true));
            }
            catch
            {
                // Face not installed or unreadable: skip this family.
            }
        }
        return refs;
    }
}
