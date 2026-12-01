using System.Collections.Concurrent;
using System.IO;

namespace Aspose.Pdf.Text;

/// <summary>
/// A predefined CMap (ISO 32000-1 9.7.5.2, Table 118) a non-embedded CID font is declared
/// with: the codes its text is written in and the CID each one selects. The Unicode CMaps
/// (UniJIS-UCS2-H and its Chinese and Korean twins) take every character as its two-byte
/// UCS-2 code; 90ms-RKSJ-H takes Shift-JIS and GBK-EUC-H takes GBK, a byte for ASCII (and
/// half-width katakana) and two for the rest. The tables are Adobe's (see
/// Text/Resources/CMap.NOTICE.txt), written by build/cmap-tables.py: the codespace ranges as
/// (first code, last code, bytes per code), then sorted (first code, last code, first CID) ranges.
/// </summary>
internal sealed class PredefinedCMap
{
    /// <summary>The Shift-JIS CMap, the one legacy encoding a face can be declared in.</summary>
    public const string ShiftJis = "90ms-RKSJ-H";

    /// <summary>What the name of a CMap stream ends with when it is a horizontal table written
    /// for a vertical font (the font's CID-to-glyph map then leads to the vertical forms).</summary>
    public const string VerticalCopySuffix = "-Vertical";

    /// <summary>How many ranges one begincidrange block of a CMap file may hold.</summary>
    private const int RangesPerBlock = 100;

    private const int RangeFields = 3;
    private const int ByteBits = 8;
    private const int ByteMask = 0xFF;
    private const string ResourcePrefix = "Aspose.Pdf.Text.Resources.CMap.";
    private const string ResourceSuffix = ".bin";

    /// <summary>What a character the encoding cannot write is written as.</summary>
    private const char Unwritable = '?';

    private static readonly ConcurrentDictionary<string, PredefinedCMap> Loaded = new();

    /// <summary>(first code, last code, bytes per code) per codespace range.</summary>
    private readonly ushort[] _codespace;
    private readonly ushort[] _ranges;

    public string Name { get; }

    private bool IsShiftJis => Name == ShiftJis;

    private PredefinedCMap(string name, ushort[] codespace, ushort[] ranges)
    {
        Name = name;
        _codespace = codespace;
        _ranges = ranges;
    }

    public static PredefinedCMap Get(string name) => Loaded.GetOrAdd(name, Load);

    /// <summary>The predefined CMap a composite font is declared with, when the library has its
    /// table: by the name the font states, or by the name of the CMap stream it embeds - a
    /// predefined CMap may be carried as a stream, and PDF/A-1 requires it to be; one the
    /// conversion wrote for a vertical font is its horizontal table under
    /// <see cref="VerticalCopySuffix"/>. Null under Identity, a CMap without a table, or a
    /// stream under a name of its own.</summary>
    public static PredefinedCMap? DeclaredBy(Aspose.Pdf.Core.PdfDictionary font, Aspose.Pdf.IO.PdfReader reader)
    {
        var name = font.GetName("Encoding")
            ?? (reader.Resolve(font.Get("Encoding")) as Aspose.Pdf.Core.PdfStream)?.Dict.GetName("CMapName");
        if (name is null or "Identity-H" or "Identity-V") return null;
        if (font.GetName("Encoding") is null && name.EndsWith(VerticalCopySuffix, StringComparison.Ordinal))
            name = name[..^VerticalCopySuffix.Length];
        return TryGet(name);
    }

    /// <summary>The CMap <paramref name="name"/> names, or null when the library carries no table for it.</summary>
    public static PredefinedCMap? TryGet(string name) =>
        typeof(PredefinedCMap).Assembly.GetManifestResourceInfo(ResourcePrefix + name + ResourceSuffix) is null ? null : Get(name);

    private static PredefinedCMap Load(string name)
    {
        var asm = typeof(PredefinedCMap).Assembly;
        using var stream = asm.GetManifestResourceStream(ResourcePrefix + name + ResourceSuffix)
            ?? throw new InvalidOperationException("CMap table resource missing: " + name);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var raw = bytes.ToArray();
        var fields = new ushort[raw.Length / 2];
        for (var i = 0; i < fields.Length; i++)
            fields[i] = (ushort)(raw[i * 2] | (raw[i * 2 + 1] << ByteBits));
        // The first triple counts the codespace ranges that follow it; the rest are CID ranges.
        var codespaceFields = fields[0] * RangeFields;
        var codespace = new ushort[codespaceFields];
        Array.Copy(fields, RangeFields, codespace, 0, codespaceFields);
        var ranges = new ushort[fields.Length - RangeFields - codespaceFields];
        Array.Copy(fields, RangeFields + codespaceFields, ranges, 0, ranges.Length);
        return new PredefinedCMap(name, codespace, ranges);
    }

    /// <summary>The codes <paramref name="text"/> is written in, one per character.</summary>
    public int[] Codes(string text)
    {
        var codes = new int[text.Length];
        for (var i = 0; i < text.Length; i++) codes[i] = Code(text[i]);
        return codes;
    }

    private int Code(char c)
    {
        if (!IsShiftJis) return c;
        return SjisTable.FromUnicode(c) ?? Unwritable;
    }

    /// <summary>The codes a show string's <paramref name="bytes"/> hold, each as long as the
    /// codespace range its first byte starts (9.7.6.2); a trailing partial code is dropped.</summary>
    public int[] Codes(byte[] bytes)
    {
        var codes = new System.Collections.Generic.List<int>(bytes.Length);
        var i = 0;
        while (i < bytes.Length)
        {
            var width = CodeWidth(bytes[i]);
            if (i + width > bytes.Length) break;
            var code = 0;
            for (var k = 0; k < width; k++) code = (code << ByteBits) | bytes[i + k];
            codes.Add(code);
            i += width;
        }
        return codes.ToArray();
    }

    /// <summary>The bytes of <paramref name="codes"/> in a content stream: as many per code
    /// as the codespace range holding it declares.</summary>
    public byte[] Bytes(int[] codes)
    {
        var bytes = new System.Collections.Generic.List<byte>(codes.Length * 2);
        foreach (var code in codes)
        {
            for (var k = CodeWidth(code) - 1; k >= 0; k--)
                bytes.Add((byte)((code >> (k * ByteBits)) & ByteMask));
        }
        return bytes.ToArray();
    }

    /// <summary>The CID <paramref name="code"/> selects: 0, the missing glyph, when the
    /// CMap does not map it (9.7.6.3).</summary>
    public int Cid(int code)
    {
        int lo = 0, hi = _ranges.Length / RangeFields - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var at = mid * RangeFields;
            if (code < _ranges[at]) hi = mid - 1;
            else if (code > _ranges[at + 1]) lo = mid + 1;
            else return _ranges[at + 2] + code - _ranges[at];
        }
        return 0;
    }

    /// <summary>This CMap as a CMap file (ISO 32000-1 9.7.5.4), to embed where a predefined name
    /// may not stand alone: its codespace ranges and CID ranges, named <paramref name="name"/>,
    /// over the collection given, with the writing mode given (0 horizontal, 1 vertical).</summary>
    public string Program(string name, string registry, string ordering, int supplement, int writingMode)
    {
        var text = new System.Text.StringBuilder();
        text.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n");
        text.Append("/CIDSystemInfo 3 dict dup begin\n/Registry (").Append(registry).Append(") def\n/Ordering (")
            .Append(ordering).Append(") def\n/Supplement ").Append(supplement).Append(" def\nend def\n");
        text.Append("/CMapName /").Append(name).Append(" def\n/CMapVersion 1 def\n/CMapType 1 def\n");
        text.Append("/WMode ").Append(writingMode).Append(" def\n");
        text.Append(_codespace.Length / RangeFields).Append(" begincodespacerange\n");
        for (var at = 0; at < _codespace.Length; at += RangeFields)
            text.Append('<').Append(Hex(_codespace[at], _codespace[at + 2])).Append("> <")
                .Append(Hex(_codespace[at + 1], _codespace[at + 2])).Append(">\n");
        text.Append("endcodespacerange\n");
        var ranges = _ranges.Length / RangeFields;
        for (var block = 0; block < ranges; block += RangesPerBlock)
        {
            var count = Math.Min(RangesPerBlock, ranges - block);
            text.Append(count).Append(" begincidrange\n");
            for (var at = block * RangeFields; at < (block + count) * RangeFields; at += RangeFields)
            {
                var width = CodeWidth(_ranges[at]);
                text.Append('<').Append(Hex(_ranges[at], width)).Append("> <").Append(Hex(_ranges[at + 1], width))
                    .Append("> ").Append(_ranges[at + 2]).Append('\n');
            }
            text.Append("endcidrange\n");
        }
        text.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return text.ToString();
    }

    private static string Hex(int code, int width) =>
        code.ToString("X" + (width * 2), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Bytes per code of the codespace range holding <paramref name="code"/> — a
    /// whole code, or its first byte alone, which decides the width while reading (9.7.6.2):
    /// a range's first bytes are those of its first and last code. A code outside every range
    /// takes the shortest width the CMap declares.</summary>
    private int CodeWidth(int code)
    {
        var shortest = int.MaxValue;
        for (var at = 0; at < _codespace.Length; at += RangeFields)
        {
            int first = _codespace[at], last = _codespace[at + 1], width = _codespace[at + 2];
            if (width < shortest) shortest = width;
            var leadShift = code <= ByteMask && width > 1 ? (width - 1) * ByteBits : 0;
            if (code >= first >> leadShift && code <= last >> leadShift) return width;
        }
        return shortest;
    }
}
