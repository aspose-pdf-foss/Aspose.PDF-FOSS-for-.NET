using System.Text;

namespace Aspose.Pdf.Text;

internal static partial class CffToTrueType
{
    // The name records a word processor finds a face by: family, style, unique name, full name, PostScript name.
    private const int FamilyNameId = 1, StyleNameId = 2, UniqueNameId = 3, FullNameId = 4, PostScriptNameId = 6;
    // The Windows platform's Unicode encoding and its English (United States) language.
    private const int WindowsPlatform = 3, UnicodeBmpEncoding = 1, EnglishUnitedStates = 0x0409;
    // In OS/2: where fsSelection stands, its "regular" flag, and where the weight class stands; the regular weight.
    private const int FsSelectionAt = 62, RegularSelection = 0x0040, WeightClassAt = 4, RegularWeight = 400;
    // In head: where the whole file's checksum adjustment and the Macintosh style flags stand; the sum a file adds up to.
    private const int ChecksumAdjustmentAt = 8, MacStyleAt = 44;
    private const uint FileChecksum = 0xB1B0AFBA;
    private const string RegularStyle = "Regular", AppleTrueTypeTag = "true";
    // In cmap: the header's and a record's length; the Unicode platform, and the last of its encodings that maps the
    // basic plane alone.
    private const int CmapHeader = 4, CmapRecord = 8, UnicodePlatform = 0, UnicodeBmpOnly = 3;
    // In OS/2: the four Unicode range words and the two code page words, where the first character's code stands;
    // the last Basic Latin code, and the bits saying Basic Latin and the Latin 1 code page (each the lowest of its word).
    private const int UnicodeRangesAt = 42, RangesLength = 16, CodePagesAt = 78, CodePagesLength = 8, FirstCharAt = 64;
    private const int LastBasicLatin = 0x7F;
    private const byte BasicLatinRange = 1, Latin1CodePage = 1;

    /// <summary>The sfnt named <paramref name="family"/>, the regular face of a family of its own: its name table
    /// states that family alone, and its style flags say regular whatever weight or slant its outlines have - the face
    /// a document carries for the text set in it, found by that name and drawn as it is. Null when the program cannot be
    /// read: a face that does not answer to the name is of no use under it.</summary>
    public static byte[]? Named(byte[] sfnt, string family)
    {
        try
        {
            if (ReadTables(sfnt) is not { } tables || !tables.TryGetValue("head", out var head) || head.Length < MacStyleAt + 2) return null;
            tables["name"] = BuildName(family);
            head = (byte[])head.Clone();
            (head[MacStyleAt], head[MacStyleAt + 1]) = (0, 0);
            tables["head"] = head;
            if (tables.TryGetValue("OS/2", out var os2) && os2.Length >= FsSelectionAt + 2)
            {
                os2 = (byte[])os2.Clone();
                (os2[FsSelectionAt], os2[FsSelectionAt + 1]) = (RegularSelection >> 8, RegularSelection & 0xFF);
                (os2[WeightClassAt], os2[WeightClassAt + 1]) = (RegularWeight >> 8, RegularWeight & 0xFF);
                tables["OS/2"] = os2;
            }
            return Assembled(tables);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The sfnt with its OS/2 table saying what its character map covers, where it says nothing: a program
    /// converted from PostScript outlines states no Unicode range and no code page, and a word processor that reads
    /// those to choose a face for Latin text passes such a face over and sets the text in another. A face whose first
    /// character is a Basic Latin one states that range and the Latin 1 code page; any other, and one that states its
    /// own, is left as it is.</summary>
    public static byte[] StatingLatinCoverage(byte[] sfnt)
    {
        try
        {
            if (ReadTables(sfnt) is not { } tables || !tables.ContainsKey("head") || !tables.TryGetValue("OS/2", out var os2)
                || os2.Length < FirstCharAt + 2 || ((os2[FirstCharAt] << 8) | os2[FirstCharAt + 1]) > LastBasicLatin
                || Enumerable.Range(UnicodeRangesAt, RangesLength).Any(i => os2[i] != 0)) return sfnt;
            os2 = (byte[])os2.Clone();
            os2[UnicodeRangesAt + 3] = BasicLatinRange;
            // (the code pages stand in a table of version 1 and later, which is that long)
            if (os2.Length >= CodePagesAt + CodePagesLength && ((os2[0] << 8) | os2[1]) >= 1
                && Enumerable.Range(CodePagesAt, CodePagesLength).All(i => os2[i] == 0)) os2[CodePagesAt + 3] = Latin1CodePage;
            tables["OS/2"] = os2;
            return Assembled(tables);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return sfnt;
        }
    }

    /// <summary>The sfnt opening with the version number of TrueType outlines, where it opens with the tag an Apple
    /// system writes for them ('true'): the same tables, which Windows loads under the number alone - a face a
    /// document carries under the tag is passed over there.</summary>
    public static byte[] UnderTheTrueTypeVersion(byte[] sfnt)
    {
        try
        {
            if (sfnt.Length < 4 || Encoding.ASCII.GetString(sfnt, 0, 4) != AppleTrueTypeTag
                || ReadTables(sfnt) is not { } tables || !tables.ContainsKey("head")) return sfnt;
            return Assembled(tables);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return sfnt;
        }
    }

    /// <summary>The sfnt with its Unicode character map listed for the Windows platform too, where it is listed for
    /// the Unicode platform alone: the same map under a second record, which is where Windows looks for it.</summary>
    public static byte[] WithAWindowsCharacterMap(byte[] sfnt)
    {
        try
        {
            if (ReadTables(sfnt) is not { } tables || !tables.ContainsKey("head") || !tables.TryGetValue("cmap", out var cmap) || cmap.Length < CmapHeader) return sfnt;
            static int U16(byte[] b, int o) => (b[o] << 8) | b[o + 1];
            var count = U16(cmap, 2);
            if (cmap.Length < CmapHeader + count * CmapRecord) return sfnt;
            var records = Enumerable.Range(0, count).Select(i => CmapHeader + i * CmapRecord).ToList();
            if (records.Any(r => U16(cmap, r) == WindowsPlatform)) return sfnt;
            // (the Unicode platform's map of the basic plane: any of its encodings but the variation sequences')
            var unicode = records.Where(r => U16(cmap, r) == UnicodePlatform && U16(cmap, r + 2) <= UnicodeBmpOnly).ToList();
            if (unicode.Count == 0) return sfnt;
            var ms = new MemoryStream();
            var w = new BigEndianWriter(ms);
            w.U16((ushort)U16(cmap, 0)); w.U16((ushort)(count + 1));
            // every map moves down by the record added; the Windows record sorts after the others, whose platforms are lower
            foreach (var r in records)
            {
                w.U16((ushort)U16(cmap, r)); w.U16((ushort)U16(cmap, r + 2));
                w.U32((uint)(((long)U16(cmap, r + 4) << 16) + U16(cmap, r + 6) + CmapRecord));
            }
            w.U16(WindowsPlatform); w.U16(UnicodeBmpEncoding);
            w.U32((uint)(((long)U16(cmap, unicode[unicode.Count - 1] + 4) << 16) + U16(cmap, unicode[unicode.Count - 1] + 6) + CmapRecord));
            ms.Write(cmap, CmapHeader + count * CmapRecord, cmap.Length - CmapHeader - count * CmapRecord);
            tables["cmap"] = ms.ToArray();
            return Assembled(tables);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return sfnt;
        }
    }

    /// <summary>The tables put together as a TrueType file, its own checksum stated in its head table.</summary>
    private static byte[] Assembled(SortedDictionary<string, byte[]> tables)
    {
        var head = (byte[])tables["head"].Clone();
        for (var i = 0; i < 4; i++) head[ChecksumAdjustmentAt + i] = 0;
        tables["head"] = head;
        var file = AssembleSfnt(tables);
        var adjustment = unchecked(FileChecksum - Checksum(file));
        var at = HeadOffset(file) + ChecksumAdjustmentAt;
        for (var i = 0; i < 4; i++) file[at + i] = (byte)(adjustment >> (24 - 8 * i));
        return file;
    }

    /// <summary>The tables of an sfnt by their tags; null when its directory cannot be read.</summary>
    private static SortedDictionary<string, byte[]>? ReadTables(byte[] sfnt)
    {
        if (sfnt.Length < 12) return null;
        static int U16(byte[] b, int o) => (b[o] << 8) | b[o + 1];
        static long U32(byte[] b, int o) => ((long)b[o] << 24) | ((long)b[o + 1] << 16) | ((long)b[o + 2] << 8) | b[o + 3];
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        for (var i = 0; i < U16(sfnt, 4); i++)
        {
            var entry = 12 + i * 16;
            if (entry + 16 > sfnt.Length) return null;
            var (offset, length) = (U32(sfnt, entry + 8), U32(sfnt, entry + 12));
            if (offset + length > sfnt.Length) return null;
            var data = new byte[length];
            Array.Copy(sfnt, offset, data, 0, length);
            tables[Encoding.ASCII.GetString(sfnt, entry, 4)] = data;
        }
        return tables;
    }

    /// <summary>Where the head table stands in an assembled sfnt.</summary>
    private static int HeadOffset(byte[] sfnt)
    {
        for (var entry = 12; entry + 16 <= sfnt.Length; entry += 16)
            if (Encoding.ASCII.GetString(sfnt, entry, 4) == "head")
                return (sfnt[entry + 8] << 24) | (sfnt[entry + 9] << 16) | (sfnt[entry + 10] << 8) | sfnt[entry + 11];
        throw new InvalidOperationException("The font has no head table.");
    }

    /// <summary>A name table stating <paramref name="family"/> as the family, the full, the unique and (its spaces
    /// taken out) the PostScript name of a regular face, for the Windows platform in Unicode.</summary>
    private static byte[] BuildName(string family)
    {
        var records = new (int Id, string Text)[]
        {
            (FamilyNameId, family), (StyleNameId, RegularStyle), (UniqueNameId, family), (FullNameId, family),
            (PostScriptNameId, new string(family.Where(c => c is > ' ' and < (char)127 && "[](){}<>/%".IndexOf(c) < 0).ToArray())),
        };
        var ms = new MemoryStream();
        var w = new BigEndianWriter(ms);
        const int header = 6, record = 12;
        w.U16(0); w.U16((ushort)records.Length); w.U16((ushort)(header + record * records.Length));
        var strings = new MemoryStream();
        foreach (var (id, text) in records)
        {
            var bytes = Encoding.BigEndianUnicode.GetBytes(text);
            w.U16(WindowsPlatform); w.U16(UnicodeBmpEncoding); w.U16(EnglishUnitedStates); w.U16((ushort)id);
            w.U16((ushort)bytes.Length); w.U16((ushort)strings.Length);
            strings.Write(bytes, 0, bytes.Length);
        }
        strings.WriteTo(ms);
        return ms.ToArray();
    }
}
