namespace Aspose.Pdf.Text;

/// <summary>A CID-keyed CFF program states, glyph by glyph, the CID each glyph answers to (its charset); a
/// descendant CIDFontType0 has no CIDToGIDMap, so a reader takes each code of the text for a CID and looks the
/// glyph up there. The text this library writes in an embedded face is written in the face's glyph ids, so for
/// the two to agree the embedded copy of such a program is given the charset in which every glyph's CID is its
/// own id. A regional subset of a pan-CJK face is the case that needs it: its glyphs are renumbered and keep the
/// CIDs of the whole face, and its text, written in glyph ids, was drawn in the glyphs that carry those ids as
/// CIDs - other characters altogether.</summary>
internal static class CffIdentityCharset
{
    private const int SfntDirectoryStart = 12;
    private const int SfntRecordLength = 16;
    private const uint OpenTypeCffMagic = 0x4F54544F; // 'OTTO'
    private const uint CffTableTag = 0x43464620;      // 'CFF '
    private const int RosOperator = 1200 + 30;
    private const int CharsetOperator = 15;
    private const int CharStringsOperator = 17;

    /// <summary>The charset of a whole program in one range: format 2, first CID 1, the glyphs left after it.</summary>
    private const int IdentityCharsetLength = 5;
    private const byte RangeFormatOfWordCounts = 2;

    /// <summary>The program with its CID-keyed charset rewritten so that every glyph's CID is its glyph id; the
    /// same array for a program that is not an OpenType CID-keyed CFF, whose charset is that already, or that
    /// cannot be read. The new charset takes the place of the old one, which is never shorter.</summary>
    internal static byte[] Apply(byte[] program)
    {
        try
        {
            if (CffTable(program) is not var (start, length)) return program;
            var cff = new byte[length];
            Array.Copy(program, start, cff, 0, length);
            var pos = (int)cff[2];
            var names = CffParser.ParseIndex(cff, pos);
            var tops = CffParser.ParseIndex(cff, names.dataEnd);
            if (tops.count == 0) return program;
            var top = CffParser.ParseDict(CffParser.ReadIndexEntry(cff, tops, 0));
            if (!top.ContainsKey(RosOperator)) return program;
            var charset = Operand(top, CharsetOperator);
            var charStrings = Operand(top, CharStringsOperator);
            if (charset <= 2 || charset >= length || charStrings <= 0 || charStrings >= length) return program;
            var glyphs = CffParser.ParseIndex(cff, charStrings).count;
            if (glyphs < 2 || glyphs - 2 > ushort.MaxValue) return program;
            if (CharsetExtent(cff, charset, glyphs) is not var (extent, identity) || identity || extent < IdentityCharsetLength)
                return program;

            var patched = (byte[])program.Clone();
            var at = start + charset;
            patched[at] = RangeFormatOfWordCounts;
            patched[at + 1] = 0;
            patched[at + 2] = 1;
            patched[at + 3] = (byte)((glyphs - 2) >> 8);
            patched[at + 4] = (byte)(glyphs - 2);
            return patched;
        }
        catch (Exception)
        {
            return program; // a program that does not parse is embedded as it is
        }
    }

    private static int Operand(Dictionary<int, List<double>> dict, int op) =>
        dict.TryGetValue(op, out var values) && values.Count > 0 ? (int)values[0] : 0;

    /// <summary>Where the CFF table of an OpenType program with CFF outlines stands, or null.</summary>
    private static (int Start, int Length)? CffTable(byte[] data)
    {
        if (data.Length < SfntDirectoryStart || Word32(data, 0) != OpenTypeCffMagic) return null;
        var tables = (data[4] << 8) | data[5];
        for (var i = 0; i < tables; i++)
        {
            var record = SfntDirectoryStart + i * SfntRecordLength;
            if (record + SfntRecordLength > data.Length) return null;
            if (Word32(data, record) != CffTableTag) continue;
            long start = Word32(data, record + 8), length = Word32(data, record + 12);
            return length > 4 && start + length <= data.Length ? ((int)start, (int)length) : null;
        }
        return null;
    }

    private static uint Word32(byte[] data, int at) =>
        ((uint)data[at] << 24) | ((uint)data[at + 1] << 16) | ((uint)data[at + 2] << 8) | data[at + 3];

    /// <summary>The length in bytes of the charset at <paramref name="offset"/> and whether it already gives
    /// every glyph its own id as its CID; null for a charset that runs off the data or is of no known format.</summary>
    private static (int Extent, bool Identity)? CharsetExtent(byte[] cff, int offset, int glyphs)
    {
        var format = cff[offset];
        var cursor = offset + 1;
        var identity = true;
        var glyph = 1;
        if (format == 0)
        {
            if (cursor + 2 * (glyphs - 1) > cff.Length) return null;
            for (; glyph < glyphs; glyph++, cursor += 2)
                if (((cff[cursor] << 8) | cff[cursor + 1]) != glyph) identity = false;
            return (cursor - offset, identity);
        }
        if (format is not (1 or 2)) return null;
        var countBytes = format == 1 ? 1 : 2;
        while (glyph < glyphs)
        {
            if (cursor + 2 + countBytes > cff.Length) return null;
            var first = (cff[cursor] << 8) | cff[cursor + 1];
            var left = countBytes == 1 ? cff[cursor + 2] : (cff[cursor + 2] << 8) | cff[cursor + 3];
            if (first != glyph) identity = false;
            glyph += left + 1;
            cursor += 2 + countBytes;
        }
        return (cursor - offset, identity);
    }
}
