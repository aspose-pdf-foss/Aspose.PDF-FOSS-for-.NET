using System.Collections.Generic;

namespace Aspose.Pdf.Converters;

// A character the face of its run has no glyph for: a web font shipped as a subset holds only the
// glyphs of the text it was cut for, so a word edited in later ("[ADDED TEXT]" in a page export)
// asks for glyphs the program lacks. A browser draws such a character in the next face that has it;
// the formatter draws it in the built-in face the run would take without its own face - the rest of
// the word stays in the run's face, the line's metrics unchanged. A private-use character no face
// holds - an icon font's code point (`.fa-sticky-note:before { content: "249" }`) whose remote
// face is not loaded - is an icon without its picture: it draws nothing, not the '?' of an unknown
// letter.
internal static partial class HtmlToPdfConverter
{
    /// <summary>The text without its private-use characters (an icon font's code points), for a run
    /// no face holds.</summary>
    private static string FbDropPrivateUse(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text)
            if (char.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.PrivateUse) sb.Append(ch);
        return sb.Length == text.Length ? text : sb.ToString();
    }

    /// <summary>Does the face lack a glyph for one of the word's characters?</summary>
    private static bool FbFaceLacksGlyphs(FbFace face, string word)
    {
        foreach (var ch in word)
            if (!FbFaceHasGlyph(face, ch)) return true;
        return false;
    }

    private static bool FbFaceHasGlyph(FbFace face, char ch)
    {
        var cmap = face.Glyphs.CMap;
        return (cmap.TryGetValue(ch, out var gid) && gid != 0) || (ch == ' ' && cmap.ContainsKey(' '));
    }

    /// <summary>Add the word as runs of characters the face holds and runs it lacks, each in its own
    /// face; the pieces of one word stand together (no space between them).</summary>
    private static void FbAddFallbackSegments(FbState fb, List<FbItem> run, string word, FbStyle st, FbFace own, double above, double below)
    {
        var fallback = FbFallbackStyle(fb, st);
        var start = 0;
        while (start < word.Length)
        {
            var has = FbFaceHasGlyph(own, word[start]);
            var end = start + 1;
            while (end < word.Length && FbFaceHasGlyph(own, word[end]) == has) end++;
            var piece = word[start..end];
            var pst = has ? st : fallback;
            run.Add(new FbItem { Text = piece, St = pst, Adv = FbMeasure(pst, piece), Above = above, Below = below });
            start = end;
        }
    }

    /// <summary>The run's style in the built-in face, one per style.</summary>
    private static FbStyle FbFallbackStyle(FbState fb, FbStyle st)
    {
        if (fb.fallbackStyles.TryGetValue(st, out var fallback)) return fallback;
        fallback = st.Clone();
        fallback.Own = null;
        fallback.SystemFamily = null;
        fb.fallbackStyles[st] = fallback;
        return fallback;
    }
}
