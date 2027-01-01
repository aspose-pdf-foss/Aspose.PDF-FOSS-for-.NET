namespace Aspose.Pdf.Text.OpenType;

/// <summary>
/// Entry point for complex-script shaping: turns a run of text into the glyph run the
/// font's own layout rules call for. Non-Indic text is returned unshaped (one glyph per
/// codepoint), which is what every other script in this library already relied on.
/// </summary>
internal static class TextShaper
{
    // Features applied to a whole syllable, in the order the spec fixes. The masks let a
    // feature reach only the glyphs it is meant to: rphf only the leading ra, half only a
    // non-final consonant, and so on.
    private const uint MaskRphf = 1u << 1;
    private const uint MaskPref = 1u << 2;
    private const uint MaskBlwf = 1u << 3;
    private const uint MaskHalf = 1u << 4;
    private const uint MaskPstf = 1u << 5;
    private const uint MaskCjct = 1u << 6;
    private const uint MaskAbvf = 1u << 7;
    private const uint MaskAll = uint.MaxValue;

    /// <summary>The mask of a glyph only the features of the whole run may touch.</summary>
    private const uint MaskGeneral = 1u;

    // Khmer: the forms of what is joined to the base, in the order the script's model fixes. The syllable is
    // put in visual order BEFORE they run - the face's rules are written for that order.
    private static readonly (string tag, uint mask)[] KhmerSyllableFeatures =
    {
        ("pref", MaskPref),
        ("blwf", MaskBlwf),
        ("abvf", MaskAbvf),
        ("pstf", MaskPstf),
        ("cfar", MaskAll),
    };

    private static readonly string[] KhmerPresentationFeatures =
        { "pres", "abvs", "blws", "psts", "clig", "calt", "liga" };

    private static readonly (string tag, uint mask)[] SyllableFeatures =
    {
        ("nukt", MaskAll),
        ("akhn", MaskAll),
        ("rphf", MaskRphf),
        ("pref", MaskPref),
        ("blwf", MaskBlwf),
        ("half", MaskHalf),
        ("pstf", MaskPstf),
        ("vatu", MaskAll),
        ("cjct", MaskAll),
    };

    // Applied to the whole run once the syllables are reordered.
    private static readonly string[] PresentationFeatures =
        { "abvs", "blws", "psts", "haln", "calt", "liga" };

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], OtfLayout?> _cache = new();

    /// <summary>
    /// Shape <paramref name="text"/> applying the OpenType features NAMED by the caller,
    /// rather than the ones a script needs to be legible at all.
    ///
    /// This is the typographic half of shaping: `liga` for the fi and fl ligatures,
    /// `onum` for old-style figures, `ss01` for a face's first stylistic set. None of it
    /// is applied unless asked for — a Latin run is one glyph per character by default,
    /// which is what the rest of this library has always assumed and what the reference
    /// these features were measured against also does.
    ///
    /// Each glyph comes back with the CLUSTER it came from, because a ligature stands for
    /// several characters and the caller has to be able to say which: that is what lets
    /// the text be extracted from the page afterwards.
    ///
    /// Returns null when nothing applied, so the caller keeps its straight cmap walk and
    /// pays nothing for asking.
    /// </summary>
    internal static (ushort Glyph, int Cluster)[]? ShapeFeatures(
        byte[] ttf, string text, Func<int, ushort> glyphOf, IReadOnlyList<string> features)
    {
        if (string.IsNullOrEmpty(text) || features is null || features.Count == 0) return null;

        var layout = LayoutOf(ttf);
        if (layout is null || !layout.Has("GSUB")) return null;

        var scripts = layout.Scripts("GSUB");
        var buf = Buffer(text, glyphOf);
        var gsub = new GsubEngine(layout);
        var changed = false;

        // A Latin face lists its features under `latn`, and a face that serves several
        // scripts from one set lists them under the default script instead. Asking both
        // costs nothing when only one is present.
        foreach (var scriptTag in new[] { "latn", "DFLT" })
        {
            if (!scripts.Contains(scriptTag)) continue;
            foreach (var feature in features)
            {
                if (string.IsNullOrEmpty(feature)) continue;
                foreach (var lookup in layout.LookupsForFeature("GSUB", scriptTag, feature))
                    changed |= gsub.ApplyLookup(buf, lookup, MaskAll);
            }
        }

        if (!changed) return null;

        var result = new (ushort, int)[buf.Count];
        for (var i = 0; i < buf.Count; i++) result[i] = (buf[i].Glyph, buf[i].Cluster);
        return result;
    }

    /// <summary>One glyph per codepoint, each remembering where it came from.</summary>
    private static List<ShapedGlyph> Buffer(string text, Func<int, ushort> glyphOf)
    {
        var buf = new List<ShapedGlyph>(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                buf.Add(new ShapedGlyph(glyphOf(char.ConvertToUtf32(text[i], text[i + 1])), i));
                i += 2;
                continue;
            }
            buf.Add(new ShapedGlyph(glyphOf(text[i]), i));
            i++;
        }
        return buf;
    }

    private static OtfLayout? LayoutOf(byte[] ttf)
    {
        lock (_cache)
        {
            if (!_cache.TryGetValue(ttf, out var layout))
            {
                layout = OtfLayout.Open(ttf);
                _cache.Add(ttf, layout);
            }
            return layout;
        }
    }

    /// <summary>
    /// Shape <paramref name="text"/> with <paramref name="ttf"/>. Returns null when the run
    /// needs no shaping or the font carries no rules for it — the caller then keeps its
    /// straight cmap mapping.
    /// </summary>
    internal static ushort[]? Shape(byte[] ttf, string text, Func<int, ushort> glyphOf) =>
        ShapeClusters(ttf, text, glyphOf)?.Select(g => g.Glyph).ToArray();

    /// <summary>As <see cref="Shape"/>, each glyph with the index in <paramref name="text"/> of the first
    /// character it stands for (its cluster): a glyph made of several characters keeps the first one's.</summary>
    internal static (ushort Glyph, int Cluster)[]? ShapeClusters(byte[] ttf, string text, Func<int, ushort> glyphOf)
    {
        if (string.IsNullOrEmpty(text) || !IndicShaper.NeedsShaping(text)) return null;
        OtfLayout? layout;
        lock (_cache)
        {
            if (!_cache.TryGetValue(ttf, out layout))
            {
                layout = OtfLayout.Open(ttf);
                _cache.Add(ttf, layout);
            }
        }
        if (layout is null) return null;

        var buf = new List<ShapedGlyph>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var cp = text[i];
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                buf.Add(new ShapedGlyph(glyphOf(char.ConvertToUtf32(text[i], text[i + 1])), i)
                { Category = IndicShaper.CatOther });
#pragma warning disable S127 // a surrogate pair is one code point - the scan steps over its low half
                i++;
#pragma warning restore S127
                continue;
            }
            // A two-part vowel sign is drawn as its parts, the first of them before the consonant.
            foreach (var part in IndicShaper.SplitVowelSign(cp) ?? cp.ToString())
                buf.Add(new ShapedGlyph(glyphOf(part), i) { Category = IndicShaper.Categorise(part) });
        }

        var gsub = new GsubEngine(layout);
        var hasGsub = layout.Has("GSUB");
        var scripts = hasGsub ? layout.Scripts("GSUB") : new HashSet<string>(StringComparer.Ordinal);

        // 1. Segment into syllables and give every glyph its position and feature mask.
        //    Done for the WHOLE run first: substitution can merge glyphs away, and a
        //    syllable is then found again by its id rather than by an index range.
        var syllableScripts = new List<string?>();
        var start = 0;
        while (start < buf.Count)
        {
            if (buf[start].Category == IndicShaper.CatOther) { start++; continue; }
            var end = SyllableEnd(buf, start);
            var id = syllableScripts.Count;
            syllableScripts.Add(ScriptOfCluster(text, buf, start));
            if (syllableScripts[id] == IndicShaper.KhmerScriptTag) MarkAndOrderKhmerSyllable(buf, start, end, id);
            else MarkSyllable(buf, start, end, id);
            start = end;
        }

        // 2. Substitute. The masks scope each feature to the glyphs it may touch, so the
        //    lookups can run over the whole buffer.
        foreach (var scriptTag in ScriptsPresent(text))
        {
            if (!scripts.Contains(scriptTag)) continue;
            foreach (var (tag, mask) in scriptTag == IndicShaper.KhmerScriptTag ? KhmerSyllableFeatures : SyllableFeatures)
                foreach (var lk in layout.LookupsForFeature("GSUB", scriptTag, tag))
                    gsub.ApplyLookup(buf, lk, mask);
        }

        // 3. Reorder each syllable into visual order.
        for (var i = 0; i < buf.Count;)
        {
            var id = buf[i].Syllable;
            if (id < 0) { i++; continue; }
            var j = i;
            while (j < buf.Count && buf[j].Syllable == id) j++;
            // (a Khmer syllable was ordered before its forms were substituted)
            if (syllableScripts[id] != IndicShaper.KhmerScriptTag) Reorder(buf, i, j);
            i = j;
        }

        // Presentation features run over the whole run, per script present.
        if (hasGsub)
        {
            foreach (var scriptTag in ScriptsPresent(text))
            {
                if (!scripts.Contains(scriptTag)) continue;
                foreach (var feat in scriptTag == IndicShaper.KhmerScriptTag ? KhmerPresentationFeatures : PresentationFeatures)
                    foreach (var lk in layout.LookupsForFeature("GSUB", scriptTag, feat))
                        gsub.ApplyLookup(buf, lk, MaskAll);
            }
        }

        var result = new (ushort Glyph, int Cluster)[buf.Count];
        for (var i = 0; i < buf.Count; i++) result[i] = (buf[i].Glyph, buf[i].Cluster);
        return result;
    }

    private static IEnumerable<string> ScriptsPresent(string text)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ch in text)
            if (IndicShaper.ScriptTagOf(ch) is { } tag && seen.Add(tag))
                yield return tag;
    }

    private static string? ScriptOfCluster(string text, List<ShapedGlyph> buf, int at)
    {
        var cluster = buf[at].Cluster;
        if (cluster < 0 || cluster >= text.Length) return null;
        return IndicShaper.ScriptTagOf(text[cluster]);
    }

    /// <summary>One syllable: a run of consonants joined by viramas, its matras, and the
    /// signs that ride on it. Stops at the first character that cannot continue it.</summary>
    private static int SyllableEnd(List<ShapedGlyph> buf, int start)
    {
        var i = start;
        // consonant (+ nukta) { virama consonant (+ nukta) }  |  independent vowel
        if (buf[i].Category is IndicShaper.CatConsonant or IndicShaper.CatRa)
        {
            i++;
            if (i < buf.Count && buf[i].Category == IndicShaper.CatNukta) i++;
            while (i + 1 < buf.Count && buf[i].Category == IndicShaper.CatVirama
                   && buf[i + 1].Category is IndicShaper.CatConsonant or IndicShaper.CatRa)
            {
                i += 2;
                if (i < buf.Count && buf[i].Category == IndicShaper.CatNukta) i++;
                // a ZW(N)J after the cluster steers the join and belongs to the syllable
                if (i < buf.Count && buf[i].Category is IndicShaper.CatZwj or IndicShaper.CatZwnj) i++;
            }
            // a trailing virama (a dead consonant at the end of a word) stays in
            if (i < buf.Count && buf[i].Category == IndicShaper.CatVirama) i++;
        }
        else if (buf[i].Category == IndicShaper.CatVowel)
        {
            i++;
        }
        else
        {
            return start + 1;
        }
        // matras and signs
        while (i < buf.Count && buf[i].Category is IndicShaper.CatMatraPre or IndicShaper.CatMatraAbove
               or IndicShaper.CatMatraBelow or IndicShaper.CatMatraPost or IndicShaper.CatBindu)
            i++;
        return i;
    }

    /// <summary>Give one syllable's glyphs their id, their position within the syllable
    /// and the feature mask that decides which substitutions may reach them.</summary>
    private static void MarkSyllable(List<ShapedGlyph> buf, int start, int end, int id)
    {
        if (end - start <= 0) return;
        for (var i = start; i < end; i++) buf[i].Syllable = id;

        // The BASE is the last consonant not carrying a below/post-base form — for the
        // scripts here, the final consonant of the cluster.
        var baseIndex = -1;
        for (var i = start; i < end; i++)
            if (buf[i].Category is IndicShaper.CatConsonant or IndicShaper.CatRa or IndicShaper.CatVowel)
                baseIndex = i;

        // A leading "ra + virama" becomes a reph — but only when the cluster continues
        // past it (otherwise the ra IS the base).
        var hasReph = false;
        if (end - start >= 3 && buf[start].Category == IndicShaper.CatRa
            && buf[start + 1].Category == IndicShaper.CatVirama
            && baseIndex > start + 1)
        {
            hasReph = true;
            buf[start].Position = IndicShaper.PosRaToBecomeReph;
            buf[start].Mask = MaskRphf | MaskAll;
            buf[start + 1].Mask = MaskRphf | MaskAll;
        }

        for (var i = start; i < end; i++)
        {
            if (hasReph && (i == start || i == start + 1)) continue;
            var g = buf[i];
            g.Position = g.Category switch
            {
                IndicShaper.CatMatraPre => IndicShaper.PosPreBase,
                IndicShaper.CatMatraAbove => IndicShaper.PosAboveBase,
                IndicShaper.CatMatraBelow => IndicShaper.PosBelowBase,
                IndicShaper.CatMatraPost => IndicShaper.PosPostBase,
                IndicShaper.CatBindu => IndicShaper.PosSyllableEnd,
                _ => i <= baseIndex ? IndicShaper.PosBase : IndicShaper.PosAfterBase,
            };
            // A consonant before the base takes a half or below-base form.
            if (g.Category is IndicShaper.CatConsonant or IndicShaper.CatRa && i < baseIndex)
                g.Mask = MaskHalf | MaskBlwf | MaskCjct | MaskPref;
            else if (g.Category is IndicShaper.CatConsonant && i > baseIndex)
                g.Mask = MaskPstf | MaskBlwf | MaskCjct;
        }

    }

    /// <summary>
    /// A Khmer syllable: its first glyph is the base and everything after it is joined to it, so the forms
    /// below, above and after the base may reach those glyphs and not the base. The syllable is put in visual
    /// order at once: a coeng with RO goes to its start, where the form before the base is made of the two,
    /// and after it every vowel sign drawn before the base, which so stands first of all.
    /// </summary>
    private static void MarkAndOrderKhmerSyllable(List<ShapedGlyph> buf, int start, int end, int id)
    {
        if (end - start <= 0) return;
        for (var i = start; i < end; i++)
        {
            buf[i].Syllable = id;
            buf[i].Mask = i == start ? MaskGeneral : MaskGeneral | MaskBlwf | MaskAbvf | MaskPstf;
        }
        for (var i = start + 1; i + 1 < end; i++)
        {
            if (buf[i].Category != IndicShaper.CatVirama || buf[i + 1].Category != IndicShaper.CatRa) continue;
            buf[i].Mask |= MaskPref;
            buf[i + 1].Mask |= MaskPref;
            var pair = buf.GetRange(i, 2);
            buf.RemoveRange(i, 2);
            buf.InsertRange(start, pair);
            break;
        }
        for (var i = start + 1; i < end; i++)
        {
            if (buf[i].Category != IndicShaper.CatMatraPre) continue;
            var sign = buf[i];
            buf.RemoveAt(i);
            buf.Insert(start, sign);
        }
    }

    /// <summary>
    /// Put the syllable's glyphs in visual order: the pre-base matra first, then the base
    /// and what hangs off it, and the reph last. A stable sort on the assigned position
    /// keeps everything that shares a position in its original order.
    /// </summary>
    private static void Reorder(List<ShapedGlyph> buf, int start, int end)
    {
        if (end - start <= 1 || end > buf.Count) return;
        var slice = buf.GetRange(start, end - start);
        // The reph rides at the END of the syllable once it has been substituted.
        foreach (var g in slice)
            if (g.Position == IndicShaper.PosRaToBecomeReph)
                g.Position = IndicShaper.PosRephAfterBase;
        var sorted = slice
            .Select((g, i) => (g, i))
            .OrderBy(t => t.g.Position)
            .ThenBy(t => t.i)
            .Select(t => t.g)
            .ToList();
        for (var i = 0; i < sorted.Count; i++) buf[start + i] = sorted[i];
    }
}
