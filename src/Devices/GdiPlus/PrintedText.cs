using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.Versioning;
using Aspose.Pdf.Core;
using GdiMatrix = System.Drawing.Drawing2D.Matrix;

namespace Aspose.Pdf.Devices;

/// <summary>
/// Text sent to a printer as text, on request. A page drawn for a printer driver goes there as shapes - every glyph
/// a filled outline, the document's own - so what a driver that writes a file makes of it (a PDF printer, the XPS
/// writer) holds no text: it cannot be selected, copied or searched. With <see cref="PrintsSystemFontsAsText"/> set,
/// a glyph whose character is known is drawn as that character, at the glyph's own place and size, in the face
/// installed on this machine under the font's own name - when that face draws the character as the document's own
/// font does: the same advance and the same outline box. The page stays the document's page; any other glyph is
/// drawn as its outline.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class GdiPlusPageRenderer
{
    /// <summary>Whether glyphs of installed faces go to a printer as their characters; outlines otherwise, which is
    /// how a page is printed unless this is asked for (the rendering options' native rendering of system fonts).</summary>
    internal bool PrintsSystemFontsAsText { get; set; }

    /// <summary>The installed face of the run being drawn and where its baseline sits under the top of its line,
    /// in the font's own units; null when the run is drawn as outlines.</summary>
    private (Font Face, float Ascent, Text.GlyphOutlineParser Glyphs, string Name)? _printedFace;

    /// <summary>The character the next glyph shows; none when it is not known.</summary>
    private char _printedChar;

    private readonly Dictionary<string, (Font Face, float Ascent, Text.GlyphOutlineParser Glyphs, string Name)?> _printedFaces = new();

    /// <summary>Whether the installed face draws a character as the document's font draws its glyph, by face, character and glyph.</summary>
    private readonly Dictionary<(string Face, char Character, int Glyph), bool> _sameGlyph = new();

    /// <summary>How far, in ems, an installed glyph's advance or an edge of its outline box may stand from the
    /// document's own and still be the same glyph: the rounding of two builds of one face, not another design.</summary>
    private const double SameGlyphSlack = 0.008;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Family, FontStyle Style)?> InstalledFaces = new();

    /// <summary>The character each code of a run shows, read off the run's decoded text: one character per code, or
    /// one slot per byte of a code with the character in one of them and the others empty - the two shapes a run's
    /// text takes. Null when the text is neither, and a character cannot be told for each code.</summary>
    internal static char[]? CharactersPerCode(string? text, int codes, int bytesPerCode)
    {
        if (text is null || codes <= 0) return null;
        if (text.Length == codes) return text.ToCharArray();
        if (text.Length != codes * bytesPerCode) return null;
        var characters = new char[codes];
        for (var code = 0; code < codes; code++)
        {
            for (var slot = 0; slot < bytesPerCode; slot++)
            {
                var c = text[code * bytesPerCode + slot];
                if (c == '\0') continue;
                if (characters[code] != '\0') return null;
                characters[code] = c;
            }
        }
        return characters;
    }

    /// <summary>The installed face a printed run of the font named <paramref name="fontName"/> is drawn in, an em of it
    /// <paramref name="unitsPerEm"/> units tall, or null: the page is not for a printer, or no face of that name is installed.</summary>
    private (Font Face, float Ascent, Text.GlyphOutlineParser Glyphs, string Name)? PrintedFace(string? fontName, int unitsPerEm)
    {
        if (!_vectorTarget || !PrintsSystemFontsAsText || fontName is null || _scope.Fonts is null) return null;
        if (!_scope.Fonts.TryGetValue(fontName, out var fontDict)) return null;
        var baseFont = (_reader.Resolve(fontDict.Get("BaseFont")) as PdfName)?.Value;
        if (string.IsNullOrEmpty(baseFont)) return null;
        var key = baseFont + "/" + unitsPerEm;
        if (_printedFaces.TryGetValue(key, out var known)) return known;
        (Font Face, float Ascent, Text.GlyphOutlineParser Glyphs, string Name)? made = null;
        if (InstalledFaces.GetOrAdd(baseFont!, InstalledFace) is { } installed && InstalledGlyphs(baseFont!) is { } glyphs)
        {
            try
            {
                using var family = new FontFamily(installed.Family);
                var face = new Font(family, unitsPerEm, installed.Style, GraphicsUnit.World);
                made = (face, family.GetCellAscent(installed.Style) * (float)unitsPerEm / family.GetEmHeight(installed.Style), glyphs, baseFont!);
            }
            catch (ArgumentException)
            {
                made = null;
            }
        }
        return _printedFaces[key] = made;
    }

    /// <summary>The installed family and style a PDF font name stands for: its subset tag dropped, its style read
    /// off the name's end, and the family taken as written or as its PostScript name spells it
    /// ("TimesNewRomanPS-BoldMT" is Times New Roman, bold). Null when no such family is installed in that style.</summary>
    internal static (string Family, FontStyle Style)? InstalledFace(string baseFont)
    {
        const int subsetTagLength = 6;
        var name = baseFont.Length > subsetTagLength + 1 && baseFont[subsetTagLength] == '+' ? baseFont.Substring(subsetTagLength + 1) : baseFont;
        var cut = name.IndexOfAny(new[] { '-', ',' });
        var stem = cut < 0 ? name : name.Substring(0, cut);
        var tail = cut < 0 ? "" : name.Substring(cut + 1);
        var style = FontStyle.Regular;
        if (tail.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0) style |= FontStyle.Bold;
        if (tail.IndexOf("Italic", StringComparison.OrdinalIgnoreCase) >= 0 || tail.IndexOf("Oblique", StringComparison.OrdinalIgnoreCase) >= 0) style |= FontStyle.Italic;
        foreach (var suffix in new[] { "PSMT", "PS", "MT" })
            if (stem.Length > suffix.Length && stem.EndsWith(suffix, StringComparison.Ordinal)) { stem = stem.Substring(0, stem.Length - suffix.Length); break; }
        var spaced = new System.Text.StringBuilder();
        for (var i = 0; i < stem.Length; i++)
        {
            if (i > 0 && char.IsUpper(stem[i]) && char.IsLower(stem[i - 1])) spaced.Append(' ');
            spaced.Append(stem[i]);
        }
        foreach (var candidate in new[] { stem, spaced.ToString() }.Distinct())
        {
            try
            {
                using var family = new FontFamily(candidate);
                if (string.Equals(family.Name, candidate, StringComparison.OrdinalIgnoreCase) && family.IsStyleAvailable(style)) return (family.Name, style);
            }
            catch (ArgumentException)
            {
                // no family of that name is installed
            }
        }
        return null;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Text.GlyphOutlineParser?> InstalledPrograms = new();

    /// <summary>The outlines of the face installed under a PDF font name, read from its file; null when there is none.</summary>
    private static Text.GlyphOutlineParser? InstalledGlyphs(string baseFont) => InstalledPrograms.GetOrAdd(baseFont, name =>
    {
        try
        {
            return Text.SystemFontResolver.Resolve(name) is { Length: > 0 } program ? new Text.GlyphOutlineParser(program) : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IndexOutOfRangeException or System.IO.IOException)
        {
            return null;
        }
    });

    /// <summary>Whether the glyph about to be painted goes to the printer as its character: plain filled text in a
    /// solid colour, nothing that only an outline can carry - a stroke, a clip, a pattern, a mask, a see-through fill -
    /// and a character the installed face draws as the document's font draws this glyph.</summary>
    private bool PrintsAsCharacter(SolidBrush brush, Text.IGlyphOutlineSource own, int glyph) =>
        PaintsPlainText(brush) && InstalledFaceDrawsTheSame(own, glyph);

    private bool PaintsPlainText(SolidBrush brush) =>
        _printedFace is not null && _printedChar != '\0' && _curTextMode == 0 && _curTextSoftMask is null
        && _curTextState?.FillPatternName is null && !TextOpaque && TextBold <= 0 && brush.Color.A == byte.MaxValue;

    private bool InstalledFaceDrawsTheSame(Text.IGlyphOutlineSource own, int glyph)
    {
        var (_, _, installed, name) = _printedFace!.Value;
        var key = (name, _printedChar, glyph);
        if (_sameGlyph.TryGetValue(key, out var same)) return same;
        return _sameGlyph[key] = SameGlyph(own, glyph, installed, _printedChar);
    }

    /// <summary>Whether <paramref name="installed"/> holds <paramref name="character"/> and draws it as
    /// <paramref name="own"/> draws <paramref name="glyph"/>: advances and outline boxes, each in ems, within
    /// <see cref="SameGlyphSlack"/> of one another.</summary>
    internal static bool SameGlyph(Text.IGlyphOutlineSource own, int glyph, Text.GlyphOutlineParser installed, char character)
    {
        if (!installed.CMap.TryGetValue(character, out var there) || there <= 0) return false;
        if (own.UnitsPerEm <= 0 || installed.UnitsPerEm <= 0) return false;
        var (mine, theirs) = (own.GetOutline(glyph), installed.GetOutline(there));
        if (mine is null || theirs is null) return false;
        double a = 1.0 / own.UnitsPerEm, b = 1.0 / installed.UnitsPerEm;
        bool Near(double one, double other) => Math.Abs(one * a - other * b) <= SameGlyphSlack;
        return Near(own.GetAdvanceWidth(glyph), installed.GetAdvanceWidth(there))
            && Near(mine.XMin, theirs.XMin) && Near(mine.XMax, theirs.XMax)
            && Near(mine.YMin, theirs.YMin) && Near(mine.YMax, theirs.YMax)
            && mine.Contours.Length == theirs.Contours.Length;
    }

    /// <summary>Draws the character under <paramref name="world"/>, the glyph's own mapping from font units (y up)
    /// to the sheet: the face is an em of those units tall, so the character lands on the glyph's outline.</summary>
    private void PrintCharacter(GdiMatrix world, SolidBrush brush)
    {
        // The pass that only finds out whether the page can go as drawing commands has no sheet to draw on.
        if (_vectorProbe) return;
        var (face, ascent, _, _) = _printedFace!.Value;
        var saved = _g.Transform;
        using var text = world.Clone();
        using var flip = new GdiMatrix(1, 0, 0, -1, 0, 0);
        text.Multiply(flip, MatrixOrder.Prepend);
        _g.Transform = text;
        try
        {
            _g.DrawString(_printedChar.ToString(), face, brush, new PointF(0, -ascent), StringFormat.GenericTypographic);
        }
        finally
        {
            _g.Transform = saved;
            saved.Dispose();
        }
    }

    /// <summary>Lets go of the faces a printed page was drawn with.</summary>
    private void ReleasePrintedFaces()
    {
        foreach (var held in _printedFaces.Values) held?.Face.Dispose();
        _printedFaces.Clear();
        _sameGlyph.Clear();
        _printedFace = null;
    }
}
