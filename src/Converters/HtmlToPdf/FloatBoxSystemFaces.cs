using System;
using System.Collections.Generic;

namespace Aspose.Pdf.Converters;

// The installed faces of the positioned and the column claims: a family the sheet does not ship and the
// built-in faces do not stand for is drawn in the system's own program when one is installed (a certificate
// set in Calibri draws in Calibri, as a browser draws it), its bold weight in the family's bold
// program; measured, seated and embedded like one of the sheet's own faces. A family the system
// lacks falls through to the next one in the stack, as before. The column claim also draws Verdana, Tahoma
// and Georgia in their own programs where the built-in faces stood for them, a generic `cursive`, `fantasy`
// or `monospace` in the family the system resolves it to, and the slanted text of a built-in face in that
// family's italic program.
internal static partial class HtmlToPdfConverter
{
    /// <summary>Whether the family loop may take an installed face for this family.</summary>
    private static bool FbTakesSystemFace(FbState fb, string family)
        => (fb.positionedClaim || fb.columns) && fb.sheet is not null && Text.FontRepository.FaceInstalled(family);

    /// <summary>The family a generic name stands for where the built-in faces have none of its kind, as the
    /// system's browsers resolve it - a script hand, a display face, a typewriter face - or null.</summary>
    private static string? FbGenericFamily(string lower) => lower switch
    {
        "cursive" => "Comic Sans MS",
        "fantasy" => "Impact",
        "monospace" => "Courier New",
        _ => null,
    };

    /// <summary>The installed program of a family in a weight and slope, read once per document: the
    /// styled program (bold italic, bold, italic) when the family has it, else the nearest one it has -
    /// a bold italic run without that program takes the bold, then the italic - else the regular; null
    /// when none reads.</summary>
    private static FbFace? FbSystemFace(FbState fb, string family, bool bold, bool italic)
    {
        var key = family + (bold ? "|b" : "|") + (italic ? "i" : "");
        if (fb.systemFaceCache.TryGetValue(key, out var cached)) return cached;
        var tries = new List<string>();
        if (bold && italic) tries.Add("Bold Italic");
        if (bold) tries.Add("Bold");
        if (italic) tries.Add("Italic");
        byte[]? ttf = null;
        foreach (var style in tries)
        {
            ttf = FbInstalledProgram(family + " " + style, style);
            if (ttf is not null) break;
        }
        ttf ??= FbInstalledProgram(family, null);
        var face = ttf is null ? null : FbFaceOf(fb, family, ttf);
        fb.systemFaceCache[key] = face;
        return face;
    }

    /// <summary>An installed font's single-face TrueType program, or null; with a style tag, only a
    /// program whose name carries it (a family without a bold program does not pass its regular off as one).</summary>
    private static byte[]? FbInstalledProgram(string name, string? styleTag)
    {
        try
        {
            var data = Text.FontRepository.FindFontData(name);
            if (data?.TtfData is not { } ttf) return null;
            if (styleTag is not null && data.FontName?.Contains(styleTag, StringComparison.OrdinalIgnoreCase) != true) return null;
            return ttf;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    private static FbFace? FbFaceOf(FbState fb, string family, byte[] ttf)
    {
        try
        {
            var metrics = new Text.TrueTypeParser(ttf);
            metrics.Parse();
            return new FbFace { Family = family, Ttf = ttf, Glyphs = new Text.GlyphOutlineParser(ttf), Metrics = metrics, Res = "FS" + (fb.systemFaceCache.Count + 1) };
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or IndexOutOfRangeException)
        {
            return null;
        }
    }
}
