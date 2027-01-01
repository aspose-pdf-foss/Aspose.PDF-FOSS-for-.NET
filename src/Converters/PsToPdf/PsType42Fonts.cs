using System.Collections.Generic;
using System.Text;

namespace Aspose.Pdf.Converters.PsToPdf;

/// <summary>
/// Base fonts of type 42 a program defines itself (PLRM 3.0 §5.8, Adobe Type 42 Font Format): a TrueType program in
/// <c>sfnts</c> - the whole of it, or every table but the outlines with the glyphs delivered into a
/// <c>GlyphDirectory</c> as they are needed - its <c>CharStrings</c> naming the glyph id behind each glyph name, shown
/// one byte per code through its <c>Encoding</c>. A font a driver derives from one by copying it shares its glyphs, so
/// the program is read from the glyph store the copies share. It is written as a downloaded CID font is: a Type 0
/// font over the TrueType program, shown by glyph id; the text each glyph stands for comes from the
/// <c>GlyphNames2Unicode</c> a driver states in the font's <c>FontInfo</c>, else from the glyph's name.
/// </summary>
internal static class PsType42Fonts
{
    /// <summary>The font type of a TrueType-based font.</summary>
    private const int TrueTypeFontType = 42;

    /// <summary>Whether this font carries its own TrueType program.</summary>
    public static bool Applies(PsFontInstance? font) =>
        font?.Dict is not null && font.Dict.TryGet("FontType", out var type) && type.IsNumber
        && type.ToInt() == TrueTypeFontType && font.Dict.TryGet("sfnts", out var sfnts) && sfnts.AsArray is not null;

    /// <summary>The object the copies of one font share their glyphs through: the glyph directory, or the
    /// <c>sfnts</c> of a font that carries its whole program.</summary>
    public static object? GlyphStore(PsDictionary font)
    {
        if (font.TryGet("GlyphDirectory", out var d) && d.AsDictionary is { } directory) return directory;
        return font.TryGet("sfnts", out var s) ? s.AsArray : null;
    }

    /// <summary>The TrueType program the font amounts to so far, or null when it cannot be read.</summary>
    public static byte[]? Assemble(PsDictionary font) =>
        GlyphStore(font) is PsDictionary ? PsCidFonts.AssembleTrueType(font) : PsCidFonts.WholeTrueType(font);

    /// <summary>A count that grows whenever the program does, so it is read again only then: the glyphs delivered
    /// into the glyph directory, or, for a font that carries its whole program, the glyphs it names.</summary>
    public static int Growth(PsDictionary font) =>
        GlyphStore(font) is PsDictionary ? PsCidFonts.GlyphCount(font) : Count(font, "CharStrings");

    /// <summary>A count that grows whenever the font gains a glyph name or the text of one.</summary>
    public static int TextGrowth(PsDictionary font) => Count(font, "CharStrings") + Count(Unicodes(font), null);

    /// <summary>The glyph id a code shows: its name through the encoding, that name's entry in
    /// <c>CharStrings</c>; glyph 0 for a name the font has not got.</summary>
    public static int GlyphOf(PsFontInstance font, int code)
    {
        var name = PsEncodings.Lookup(font.Encoding, code);
        return font.Dict.TryGet("CharStrings", out var c) && c.AsDictionary is { } charStrings
            && charStrings.TryGet(name, out var gid) && gid.IsNumber ? gid.ToInt() : 0;
    }

    /// <summary>The width of a string in user space: each code's glyph advance.</summary>
    public static double Measure(PsInterpreter i, PsFontInstance font, PsString text)
    {
        if (i.Type42Program(font.Dict) is not { } program) return 0;
        var total = 0.0;
        for (var k = 0; k < text.Length; k++) total += program.WidthAtGlyph(GlyphOf(font, text[k]));
        return total / PsFontProgram.PdfUnitsPerEm * font.Advance;
    }

    /// <summary>Append the outline of each code's glyph to the current path, each at its own pen position on
    /// the baseline, mapped from the program's em into user space and then through the CTM.</summary>
    public static void AppendOutlines(PsInterpreter i, PsFontInstance font, PsString text, PsFontProgram program,
        double startX, double startY)
    {
        var pen = startX;
        var scale = program.ToPdfUnits * font.Size / PsFontProgram.PdfUnitsPerEm;
        for (var k = 0; k < text.Length; k++)
        {
            var gid = GlyphOf(font, text[k]);
            var originX = pen;
            if (program.OutlineAtGlyph(gid) is { } outline)
                PsGlyphOutline.AppendToPath(i.Graphics.Path, outline, (gx, gy) =>
                {
                    i.Graphics.ToDevice(originX + gx * scale, startY + gy * scale, out var dx, out var dy);
                    return (dx, dy);
                });
            pen += program.WidthAtGlyph(gid) / PsFontProgram.PdfUnitsPerEm * font.Advance;
        }
    }

    /// <summary>Show a string: its codes' glyph ids, two bytes each, in the embedded font; returns the advance
    /// consumed in user space.</summary>
    public static double Show(PsInterpreter i, PsFontInstance font, PsString text, double startX, double startY)
    {
        if (i.Type42Program(font.Dict) is not { } program) return 0;
        var codes = new List<byte>();
        var pen = 0.0;
        for (var k = 0; k < text.Length; k++)
        {
            var gid = GlyphOf(font, text[k]);
            codes.Add((byte)(gid >> 8));
            codes.Add((byte)gid);
            pen += program.WidthAtGlyph(gid) / PsFontProgram.PdfUnitsPerEm * font.Advance;
        }
        var resource = i.Graphics.Marking && codes.Count > 0 ? i.Type42FontResource(font.Dict) : null;
        if (resource is not null) PsInterpreter.PaintCodes(i, font, resource, codes.ToArray(), startX, startY, hexCodes: true);
        return pen;
    }

    /// <summary>The glyph ids the font holds: those delivered into its glyph directory, else those it names.</summary>
    public static IEnumerable<int> GlyphIds(PsDictionary font)
    {
        if (GlyphStore(font) is PsDictionary) return PsCidFonts.GlyphIds(font);
        return NamedGlyphIds(font);
    }

    private static IEnumerable<int> NamedGlyphIds(PsDictionary font)
    {
        if (!font.TryGet("CharStrings", out var c) || c.AsDictionary is not { } charStrings) yield break;
        foreach (var pair in charStrings.Entries)
            if (pair.Value.IsNumber) yield return pair.Value.ToInt();
    }

    /// <summary>The text each named glyph stands for, by glyph id: the driver's own statement of it first, then
    /// what the glyph's name stands for; the glyph that stands for nothing is left out.</summary>
    public static Dictionary<int, string> TextByGlyph(PsDictionary font)
    {
        var map = new Dictionary<int, string>();
        if (!font.TryGet("CharStrings", out var c) || c.AsDictionary is not { } charStrings) return map;
        var unicodes = Unicodes(font);
        foreach (var pair in charStrings.Entries)
        {
            if (!pair.Value.IsNumber || pair.Key.Text is not { } name || name == PsEncodings.NotDefined) continue;
            var gid = pair.Value.ToInt();
            if (gid <= 0 || map.ContainsKey(gid)) continue;
            var text = StatedText(unicodes, name) ?? NamedText(name);
            if (!string.IsNullOrEmpty(text)) map[gid] = text!;
        }
        return map;
    }

    /// <summary>The name the font is written under: the face a driver says it came from, else its own name.</summary>
    public static string? FaceName(PsDictionary font)
    {
        if (font.TryGet("FontInfo", out var i) && i.AsDictionary is { } info && info.TryGet("OrigFontName", out var o))
        {
            if (o.AsString is { } bytes) return Encoding.ASCII.GetString(bytes.ToArray());
            if (o.Text is { } text) return text;
        }
        return font.TryGet("FontName", out var n) ? n.Text ?? n.AsString?.ToString() : null;
    }

    private static PsDictionary? Unicodes(PsDictionary font) =>
        font.TryGet("FontInfo", out var i) && i.AsDictionary is { } info
        && info.TryGet("GlyphNames2Unicode", out var g) ? g.AsDictionary : null;

    /// <summary>The text a driver states for a glyph name: a string of UTF-16 code units, high byte first, or a
    /// single code point.</summary>
    private static string? StatedText(PsDictionary? unicodes, string name)
    {
        if (unicodes is null || !unicodes.TryGet(name, out var value)) return null;
        if (value.IsNumber) return CharacterText(value.ToInt());
        if (value.AsString is not { } s || s.Length < 2) return null;
        var bytes = s.ToArray();
        return Encoding.BigEndianUnicode.GetString(bytes, 0, bytes.Length / 2 * 2);
    }

    private static string? NamedText(string name) => CharacterText(PsFontProgram.UnicodeFor(name));

    /// <summary>A code point as text; null for one that is no character.</summary>
    private static string? CharacterText(int code) =>
        code > 0 && code <= LastCodePoint && (code < FirstSurrogate || code > LastSurrogate)
            ? char.ConvertFromUtf32(code)
            : null;

    private const int LastCodePoint = 0x10FFFF;
    private const int FirstSurrogate = 0xD800;
    private const int LastSurrogate = 0xDFFF;

    private static int Count(PsDictionary? font, string? key)
    {
        if (font is null) return 0;
        if (key is null) return font.Count;
        return font.TryGet(key, out var v) && v.AsDictionary is { } d ? d.Count : 0;
    }
}

/// <summary>
/// What one glyph store of a type 42 font has come to: the program read from it, and the text of its glyphs as the
/// fonts that share it name them, gathered as they are shown - a driver splits a font of more glyphs than one byte
/// can show into copies, each naming its own share.
/// </summary>
internal sealed class PsType42Store
{
    public PsType42Store(int id) => Id = id;

    /// <summary>The number that tells this store apart from the document's others.</summary>
    public int Id { get; }

    /// <summary>The TrueType program as last read, or null.</summary>
    public byte[]? Data { get; private set; }

    /// <summary>The text of each glyph, by glyph id.</summary>
    public Dictionary<int, string> Text { get; } = new();

    private PsFontProgram? _program;
    private int _growth = -1;
    private PsDictionary? _learnedFrom;
    private int _learnedGrowth = -1;
    private int _writtenGrowth = -1;
    private int _writtenText = -1;

    /// <summary>The program, read again when <paramref name="font"/> shows that the store has grown.</summary>
    public PsFontProgram? ProgramFor(PsDictionary font)
    {
        var growth = PsType42Fonts.Growth(font);
        if (growth == _growth) return _program;
        Data = PsType42Fonts.Assemble(font);
        _program = Data is null ? null : PsFontProgram.FromBytes(Data);
        _growth = growth;
        return _program;
    }

    /// <summary>Take in the text <paramref name="font"/> gives glyphs the store has none for yet.</summary>
    public void Learn(PsDictionary font)
    {
        var growth = PsType42Fonts.TextGrowth(font);
        if (ReferenceEquals(font, _learnedFrom) && growth == _learnedGrowth) return;
        foreach (var pair in PsType42Fonts.TextByGlyph(font))
            if (!Text.ContainsKey(pair.Key)) Text[pair.Key] = pair.Value;
        _learnedFrom = font;
        _learnedGrowth = growth;
    }

    /// <summary>Whether the store has changed since the font written for it was last brought up to date - never on
    /// the first call, when the font is built from the store as it stands.</summary>
    public bool TakeChange()
    {
        var changed = _writtenGrowth >= 0 && (_growth != _writtenGrowth || Text.Count != _writtenText);
        _writtenGrowth = _growth;
        _writtenText = Text.Count;
        return changed;
    }
}
