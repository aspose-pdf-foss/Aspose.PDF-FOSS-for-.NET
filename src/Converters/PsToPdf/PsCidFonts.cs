using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Aspose.Pdf.Converters.PsToPdf;

/// <summary>
/// CID-keyed fonts a driver downloads glyph by glyph: a <c>/CIDFont</c> resource of type 42 whose <c>sfnts</c>
/// carries every table but the outlines, with the glyphs themselves delivered into its <c>GlyphDirectory</c> as
/// they are needed, composed into a Type 0 font by <c>composefont</c> and shown with two-byte codes (PLRM 3.0
/// §5.11, Type 42 Font Format). The glyph directory and the sfnts are put back together into one TrueType program,
/// and the glyphs are written the way every other face is: outlined into Type 3 fonts, one per block of 256 glyph
/// ids, so a show of a long string is a run of ordinary one-byte shows.
/// </summary>
internal static class PsCidFonts
{
    /// <summary>The key <c>composefont</c> records the CID font under on the font it builds.</summary>
    public const string CidFontKey = "PsToPdfCidFont";

    /// <summary>The font type <c>composefont</c> gives the font it builds.</summary>
    private const int CompositeFontType = 0;

    /// <summary>The bytes of one code in an Identity CMap.</summary>
    private const int CodeBytes = 2;

    /// <summary>Whether this font shows CIDs through a downloaded CID font.</summary>
    public static bool Applies(PsFontInstance? font) =>
        font?.Dict is not null && font.Dict.TryGet(CidFontKey, out var cid) && cid.AsDictionary is not null;

    /// <summary>How many bytes one character code of a font takes in a string shown with it.</summary>
    public static int CodeLength(PsFontInstance? font) => Applies(font) ? CodeBytes : 1;

    /// <summary>The character codes of a string shown with a font, each <see cref="CodeLength"/> bytes.</summary>
    public static IEnumerable<int> Codes(PsFontInstance? font, PsString text)
    {
        var length = CodeLength(font);
        for (var k = 0; k + length <= text.Length; k += length)
        {
            var code = 0;
            for (var b = 0; b < length; b++) code = (code << 8) | text[k + b];
            yield return code;
        }
    }

    /// <summary><c>composefont</c>: the font named is defined as a Type 0 font over the first CID font the
    /// descendant array names, when that resource exists; else the stub the operator was before, a font that
    /// draws nothing.</summary>
    public static PsValue Compose(PsInterpreter i, PsValue name, PsValue cmap, PsArray descendants)
    {
        var dict = new PsDictionary();
        dict.Put("FontName", name);
        dict.Put("FontType", PsValue.Int(CompositeFontType));
        dict.Put("CMap", cmap);
        dict.Put("FontMatrix", PsValue.Arr(new PsArray(new[]
        {
            PsValue.Int(1), PsValue.Int(0), PsValue.Int(0), PsValue.Int(1), PsValue.Int(0), PsValue.Int(0),
        })));
        if (descendants.Length > 0 && Resolve(i, descendants[0]) is { } cidFont)
            dict.Put(CidFontKey, PsValue.Dict(cidFont));
        var font = PsValue.Font(dict);
        i.FontDirectory.Put(name, font);
        return font;
    }

    private static PsDictionary? Resolve(PsInterpreter i, PsValue descendant)
    {
        if (descendant.AsDictionary is { } direct) return direct;
        return i.ResourceCategory("CIDFont").TryGet(descendant, out var found) ? found.AsDictionary : null;
    }

    /// <summary>The width of a string in user space: each code's glyph advance.</summary>
    public static double Measure(PsInterpreter i, PsFontInstance font, PsString text)
    {
        var cidFont = font.Dict.TryGet(CidFontKey, out var c) ? c.AsDictionary : null;
        if (cidFont is null || i.CidFontProgram(cidFont) is not { } program) return 0;
        var total = 0.0;
        foreach (var code in Codes(font, text))
            total += program.WidthAtGlyph(GlyphOf(cidFont, code));
        return total / PsFontProgram.PdfUnitsPerEm * font.Advance;
    }

    /// <summary>Show a string: its codes' glyph ids, two bytes each, in the embedded font; returns the advance
    /// consumed in user space.</summary>
    public static double Show(PsInterpreter i, PsFontInstance font, PsString text, double startX, double startY)
    {
        var cidFont = font.Dict.TryGet(CidFontKey, out var c) ? c.AsDictionary : null;
        if (cidFont is null || i.CidFontProgram(cidFont) is not { } program) return 0;
        var codes = new List<byte>();
        var pen = 0.0;
        foreach (var code in Codes(font, text))
        {
            var gid = GlyphOf(cidFont, code);
            codes.Add((byte)(gid >> 8));
            codes.Add((byte)gid);
            pen += program.WidthAtGlyph(gid) / PsFontProgram.PdfUnitsPerEm * font.Advance;
        }
        var resource = i.Graphics.Marking && codes.Count > 0 ? i.CidFontResource(cidFont) : null;
        if (resource is not null) PsInterpreter.PaintCodes(i, font, resource, codes.ToArray(), startX, startY, hexCodes: true);
        return pen;
    }

    /// <summary>The glyph ids the font's directory holds.</summary>
    public static IEnumerable<int> GlyphIds(PsDictionary cidFont)
    {
        if (!cidFont.TryGet("GlyphDirectory", out var d) || d.AsDictionary is not { } directory) yield break;
        foreach (var pair in directory.Entries)
            if (pair.Key.IsNumber) yield return pair.Key.ToInt();
    }

    /// <summary>The glyph id a CID maps to through the font's <c>CIDMap</c>: an array of strings holding
    /// <c>GDBytes</c> bytes per CID (an entry a program replaced by a number is that number), a single such
    /// string, or, with no map, the CID itself.</summary>
    public static int GlyphOf(PsDictionary cidFont, int cid)
    {
        var bytes = cidFont.TryGet("GDBytes", out var g) && g.IsNumber ? g.ToInt() : CodeBytes;
        if (!cidFont.TryGet("CIDMap", out var map)) return cid;
        if (map.AsString is { } one) return ReadEntry(new[] { one }, bytes, cid) ?? cid;
        if (map.AsArray is not { } array) return cid;
        if (cid < array.Length && array[cid].IsNumber) return array[cid].ToInt();
        var strings = new List<PsString>();
        for (var k = 0; k < array.Length; k++)
            if (array[k].AsString is { } s) strings.Add(s);
        return ReadEntry(strings, bytes, cid) ?? cid;
    }

    private static int? ReadEntry(IReadOnlyList<PsString> strings, int bytes, int cid)
    {
        var at = cid * bytes;
        var value = 0;
        for (var b = 0; b < bytes; b++)
        {
            var position = at + b;
            var k = 0;
            while (k < strings.Count && position >= strings[k].Length) { position -= strings[k].Length; k++; }
            if (k >= strings.Count) return null;
            value = (value << 8) | strings[k][position];
        }
        return value;
    }

    /// <summary>How many glyphs the font's directory holds: the program is put together again when it grows.</summary>
    public static int GlyphCount(PsDictionary cidFont) =>
        cidFont.TryGet("GlyphDirectory", out var d) && d.AsDictionary is { } directory ? directory.Count : 0;

    /// <summary>One TrueType program from the font's <c>sfnts</c> and the glyphs its directory holds, or null when
    /// either is missing: the sfnts tables other than the outline placeholders, plus a <c>glyf</c> of the delivered
    /// glyphs in id order and the <c>loca</c> that indexes it.</summary>
    public static byte[]? AssembleTrueType(PsDictionary font)
    {
        var sfnts = font.TryGet("sfnts", out var s) ? s.AsArray : null;
        var directory = font.TryGet("GlyphDirectory", out var d) ? d.AsDictionary : null;
        if (sfnts is null || directory is null) return null;
        var data = Concat(sfnts);
        if (data.Length < SfntHeaderBytes) return null;
        var tables = ReadTables(data, OutlineTags);
        if (tables is null) return null;

        var glyphs = new SortedDictionary<int, byte[]>();
        foreach (var pair in directory.Entries)
            if (pair.Key.IsNumber && pair.Value.AsString is { } glyph && pair.Key.ToInt() >= 0)
                glyphs[pair.Key.ToInt()] = glyph.ToArray();
        if (glyphs.Count == 0) return null;
        // The glyph count the program states stands: its metrics cover that many glyphs, and a glyph never
        // delivered is one with no outline.
        var count = Math.Max(glyphs.Keys.Max() + 1, StatedGlyphCount(tables));

        var glyf = new List<byte>();
        var loca = new byte[(count + 1) * LongLocaEntryBytes];
        for (var gid = 0; gid < count; gid++)
        {
            Put32(loca, gid * LongLocaEntryBytes, glyf.Count);
            if (!glyphs.TryGetValue(gid, out var glyph)) continue;
            glyf.AddRange(glyph);
            while (glyf.Count % LongLocaEntryBytes != 0) glyf.Add(0);
        }
        Put32(loca, count * LongLocaEntryBytes, glyf.Count);

        tables["glyf"] = glyf.ToArray();
        tables["loca"] = loca;
        if (tables.TryGetValue("head", out var head) && head.Length > HeadLocaFormatOffset + 1)
        {
            head = (byte[])head.Clone();
            Put16(head, HeadLocaFormatOffset, 1);
            tables["head"] = head;
        }
        if (tables.TryGetValue("maxp", out var maxp) && maxp.Length > MaxpGlyphCountOffset + 1)
        {
            maxp = (byte[])maxp.Clone();
            Put16(maxp, MaxpGlyphCountOffset, count);
            tables["maxp"] = maxp;
        }
        return WriteSfnt(data, tables);
    }

    /// <summary>The TrueType program a font carries whole in its <c>sfnts</c>, or null when its strings do not
    /// read as one.</summary>
    public static byte[]? WholeTrueType(PsDictionary font)
    {
        if (!font.TryGet("sfnts", out var s) || s.AsArray is not { } sfnts) return null;
        var data = Concat(sfnts);
        return data.Length >= SfntHeaderBytes && ReadTables(data, NoTags) is { } tables && tables.ContainsKey("glyf") ? data : null;
    }

    private const int SfntHeaderBytes = 12;
    private const int SfntEntryBytes = 16;
    private const int LongLocaEntryBytes = 4;
    private const int HeadLocaFormatOffset = 50;
    private const int MaxpGlyphCountOffset = 4;

    private static int StatedGlyphCount(Dictionary<string, byte[]> tables) =>
        tables.TryGetValue("maxp", out var maxp) && maxp.Length > MaxpGlyphCountOffset + 1
            ? (maxp[MaxpGlyphCountOffset] << 8) | maxp[MaxpGlyphCountOffset + 1]
            : 0;

    /// <summary>The program the <c>sfnts</c> strings carry: a string of odd length ends in a byte that only pads it
    /// to an even one, and that byte is no part of the program (Adobe Technical Note 5012, the sfnts array).</summary>
    private static byte[] Concat(PsArray strings)
    {
        var all = new List<byte>();
        for (var k = 0; k < strings.Length; k++)
        {
            if (strings[k].AsString is not { } s) continue;
            var bytes = s.ToArray();
            all.AddRange(bytes.Length % 2 == 0 ? bytes : bytes.Take(bytes.Length - 1));
        }
        return all.ToArray();
    }

    /// <summary>The tables a font whose glyphs come one by one carries only as placeholders: the outlines and their
    /// index, under their own tags or the ones a driver renames them to so that nothing reads them (Adobe Technical
    /// Note 5012, incremental downloading), and the glyph directory's marker.</summary>
    private static readonly HashSet<string> OutlineTags = new(StringComparer.Ordinal) { "glyf", "loca", "glyx", "locx", "gdir" };

    private static readonly HashSet<string> NoTags = new(StringComparer.Ordinal);

    /// <summary>The tables of an sfnt, by tag, but for the <paramref name="skipped"/> ones; null when the directory
    /// does not fit the data.</summary>
    private static Dictionary<string, byte[]>? ReadTables(byte[] data, HashSet<string> skipped)
    {
        var count = (data[4] << 8) | data[5];
        var tables = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        for (var k = 0; k < count; k++)
        {
            var entry = SfntHeaderBytes + k * SfntEntryBytes;
            if (entry + SfntEntryBytes > data.Length) return null;
            var tag = Encoding.ASCII.GetString(data, entry, 4);
            if (skipped.Contains(tag)) continue;
            var offset = (int)Read32(data, entry + 8);
            var length = (int)Read32(data, entry + 12);
            if (offset < 0 || length < 0 || offset + length > data.Length) return null;
            var table = new byte[length];
            Array.Copy(data, offset, table, 0, length);
            tables[tag] = table;
        }
        return tables;
    }

    /// <summary>An sfnt of the tables, the header's version kept, the directory in tag order and every table on a
    /// four-byte boundary.</summary>
    private static byte[] WriteSfnt(byte[] original, Dictionary<string, byte[]> tables)
    {
        var tags = new List<string>(tables.Keys);
        tags.Sort(StringComparer.Ordinal);
        // Lay the tables out first, then write the header, the directory and the tables in one go.
        var starts = new int[tags.Count];
        var at = SfntHeaderBytes + tags.Count * SfntEntryBytes;
        for (var k = 0; k < tags.Count; k++)
        {
            starts[k] = at;
            at += (tables[tags[k]].Length + LongLocaEntryBytes - 1) / LongLocaEntryBytes * LongLocaEntryBytes;
        }
        var output = new byte[at];
        Array.Copy(original, 0, output, 0, 4);
        Put16(output, 4, tags.Count);
        var power = 1; var log = 0;
        while (power * 2 <= tags.Count) { power *= 2; log++; }
        Put16(output, 6, power * SfntEntryBytes);
        Put16(output, 8, log);
        Put16(output, 10, tags.Count * SfntEntryBytes - power * SfntEntryBytes);
        for (var k = 0; k < tags.Count; k++)
        {
            var entry = SfntHeaderBytes + k * SfntEntryBytes;
            Encoding.ASCII.GetBytes(tags[k].PadRight(4), 0, 4, output, entry);
            Put32(output, entry + 8, starts[k]);
            Put32(output, entry + 12, tables[tags[k]].Length);
            Array.Copy(tables[tags[k]], 0, output, starts[k], tables[tags[k]].Length);
        }
        return output;
    }

    private static uint Read32(byte[] b, int at) =>
        ((uint)b[at] << 24) | ((uint)b[at + 1] << 16) | ((uint)b[at + 2] << 8) | b[at + 3];

    private static void Put16(byte[] b, int at, int value)
    {
        b[at] = (byte)(value >> 8); b[at + 1] = (byte)value;
    }

    private static void Put32(byte[] b, int at, int value)
    {
        b[at] = (byte)(value >> 24); b[at + 1] = (byte)(value >> 16); b[at + 2] = (byte)(value >> 8); b[at + 3] = (byte)value;
    }
}
