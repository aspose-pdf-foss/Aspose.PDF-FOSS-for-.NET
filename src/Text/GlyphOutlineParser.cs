using System.Text;

namespace Aspose.Pdf.Text;

/// <summary>A single point in a glyph contour.</summary>
internal readonly struct ContourPoint(double x, double y, bool onCurve)
{
    public double X { get; } = x;
    public double Y { get; } = y;
    public bool OnCurve { get; } = onCurve;
}

/// <summary>Parsed glyph outline: an array of contours.</summary>
internal sealed class GlyphOutline
{
    public ContourPoint[][] Contours { get; }
    public double XMin { get; }
    public double YMin { get; }
    public double XMax { get; }
    public double YMax { get; }

    public GlyphOutline(ContourPoint[][] contours, double xMin, double yMin, double xMax, double yMax)
    {
        Contours = contours;
        XMin = xMin; YMin = yMin; XMax = xMax; YMax = yMax;
    }
}

/// <summary>
/// Parses TrueType glyph outlines from the glyf table.
/// Handles both simple and composite glyphs.
/// </summary>
internal sealed partial class GlyphOutlineParser : IGlyphOutlineSource
{
    private readonly byte[] _data;
    private readonly Dictionary<string, (int offset, int length)> _tables = new();
    private int _numGlyphs;
    private bool _isLongLoca;
    private int[]? _locaOffsets;
    private int _glyfOffset;

    /// <summary>Font units per em.</summary>
    public int UnitsPerEm { get; private set; } = 1000;

    /// <summary>Whether the program holds outlines to draw: a glyf table and a loca table counting its glyphs. A
    /// damaged or truncated program parses to none, and a face that draws nothing is no face.</summary>
    public bool HasGlyphOutlines => _numGlyphs > 0 && _glyfOffset > 0 && _locaOffsets is { Length: > 1 };

    /// <summary>The number of glyphs the program holds (its maxp count).</summary>
    public int GlyphCount => _numGlyphs;

    /// <summary>hhea ascender in font units (0 when the program ships no hhea).</summary>
    public int Ascender { get; private set; }

    /// <summary>hhea descender in font units, negative below the baseline.</summary>
    public int Descender { get; private set; }

    /// <summary>CMap: character code → glyph ID.</summary>
    public Dictionary<int, int> CMap { get; } = new();

    /// <summary>The nearest shape a text face is likely to carry for a symbol drawn from a
    /// symbol font: an option's enclosing circle becomes a white circle, a ballot box a
    /// white square. Text faces (Arial, Times) cover the geometric-shapes block but not the
    /// enclosing marks or the ballot boxes, so without this an option mark and a checkbox
    /// both come out as the SAME missing-glyph box and an option reads as a checkbox.</summary>
    private static int LookAlikeFor(int cp) => cp switch
    {
        0x20DD => 0x25CB,   // COMBINING ENCLOSING CIRCLE  → WHITE CIRCLE
        0x20DF => 0x25CB,   // COMBINING ENCLOSING CIRCLE BACKSLASH
        0x20DE => 0x25A1,   // COMBINING ENCLOSING SQUARE  → WHITE SQUARE
        0x2610 or 0x2611 or 0x2612 => 0x25A1,   // BALLOT BOX (and its marked forms)
        0x2B24 or 0x2B58 => 0x25CF,             // BLACK LARGE CIRCLE / HEAVY CIRCLE
        // An isolated Arabic presentation form is drawn by the letter's own glyph.
        >= 0xFE70 and <= 0xFEFF when ArabicShaper.BaseOfIsolated((char)cp) is var b and not '\0' => b,
        _ => RadicalLookAlike(cp),
    };

    /// <summary>A CJK radical (Radicals Supplement U+2E80–U+2EF3, Kangxi U+2F00–U+2FD5)
    /// is a compatibility form of a unified ideograph (⽇ U+2F47 ≡ 日 U+65E5), and most
    /// CJK text faces carry only the unified char — the radical is rendered
    /// with the unified glyph (such templates). NFKC yields the
    /// singleton; a radical with no mapping in the runtime's tables stays 0.</summary>
    internal static int RadicalLookAlike(int cp)
    {
        if (cp is < 0x2E80 or > 0x2FD5) return 0;
        try
        {
            var s = char.ConvertFromUtf32(cp).Normalize(System.Text.NormalizationForm.FormKC);
            if (s.Length == 0) return 0;
            var mapped = char.ConvertToUtf32(s, 0);
            return mapped != cp ? mapped : 0;
        }
        catch { return 0; }
    }

    /// <summary>Glyph id for a codepoint, falling back to the nearest shape this face DOES
    /// carry before giving up on the missing-glyph box. Every consumer that resolves a glyph
    /// — the measure, the kern pull-back and the embedded run — must use this, or the width
    /// the layout reserves and the glyph the page draws come from different characters.</summary>
    public int GlyphIdOrLookAlike(int cp)
    {
        if (CMap.TryGetValue(cp, out var gid) && gid != 0) return gid;
        var alt = LookAlikeFor(cp);
        return alt != 0 && CMap.TryGetValue(alt, out var altGid) ? altGid : 0;
    }

    /// <summary>Per-glyph advance widths in font units, indexed by glyph id.
    /// Sourced from the TrueType hmtx table; empty when the font omits hmtx.</summary>
    private int[] _advanceWidths = [];

    public GlyphOutlineParser(byte[] fontData)
    {
        _data = fontData;
        ParseTableDirectory();
        ParseHead();
        ParseMaxp();
        _locaOffsets = ParseLoca();
        if (_tables.TryGetValue("glyf", out var glyf))
            _glyfOffset = glyf.offset;
        ParseCMap();
        MirrorSymbolPuaEntries();
        ParseHmtx();
        ParsePost();
    }

    /// <inheritdoc />
    public int GetAdvanceWidth(int glyphId)
    {
        if (glyphId < 0 || glyphId >= _advanceWidths.Length) return 0;
        return _advanceWidths[glyphId];
    }

    /// <summary>Resolve a PDF /Encoding /Differences glyph name against this
    /// TrueType program: the "gNNN"/"glyphNNN"/"indexNNN" subset conventions carry
    /// the glyph index directly (such fonts usually ship no post/name table at
    /// all), while Adobe names (AGL, uniXXXX, uXXXX, GNN) resolve through the
    /// font's cmap via their Unicode value. Returns 0 when nothing matches.</summary>
    public int GidForName(string name)
    {
        if (string.IsNullOrEmpty(name) || name == ".notdef") return 0;

        if (TryParseGlyphIndexName(name, out var gidNum) && gidNum < _numGlyphs) return gidNum;

        var uni = TextAbsorber.ResolveGlyphName(name);
        if (!string.IsNullOrEmpty(uni)
            && CMap.TryGetValue(uni[0], out var gid) && gid > 0)
            return gid;
        return 0;
    }

    /// <summary>The glyph index a name of the subset conventions "gNNN", "glyphNNN" or
    /// "indexNNN" carries; false for any other name.</summary>
    public static bool TryParseGlyphIndexName(string name, out int gid)
    {
        gid = 0;
        var digits = 0;
        while (digits < name.Length - 1 && Compat.IsAsciiDigit(name[name.Length - 1 - digits])) digits++;
        if (digits == 0) return false;
        var prefix = name[..^digits];
        return (prefix == "g" || prefix == "glyph" || prefix == "index")
            && int.TryParse(name[^digits..], out gid) && gid > 0;
    }

    // hmtx is laid out as a sequence of `longHorMetric` entries (advanceWidth u16 + lsb i16)
    // followed by trailing lsb-only entries — but for advance widths we only need the first
    // `numberOfHMetrics` (from hhea); glyphs beyond that all share the last metric's advance.
    private void ParseHmtx()
    {
        if (!_tables.TryGetValue("hmtx", out var hmtx)) return;
        if (!_tables.TryGetValue("hhea", out var hhea)) return;
        if (hhea.offset + 36 > _data.Length) return;
        Ascender = ReadInt16(hhea.offset + 4);
        Descender = ReadInt16(hhea.offset + 6);
        // hhea.numberOfHMetrics is the last field, at offset +34 (u16).
        var numHMetrics = ReadUInt16(hhea.offset + 34);
        if (numHMetrics == 0) return;

        _advanceWidths = new int[_numGlyphs];
        var lastWidth = 0;
        for (var i = 0; i < _numGlyphs; i++)
        {
            if (i < numHMetrics)
            {
                var entry = hmtx.offset + i * 4;
                if (entry + 2 > _data.Length) break;
                lastWidth = ReadUInt16(entry);
            }
            _advanceWidths[i] = lastWidth;
        }
    }

    // Legacy 'kern' pair kerning (format-0 horizontal subtables), parsed on first use.
    // Key = (leftGid << 16) | rightGid; value in font units (negative pulls glyphs together).
    private Dictionary<uint, short>? _kernPairs;

    /// <summary>Pair-kerning adjustment between two glyph ids in font units (0 when the
    /// font has no 'kern' table or the pair is unkerned).</summary>
    public int GetKernAdjustment(int leftGid, int rightGid)
    {
        _kernPairs ??= ParseKern();
        return _kernPairs.TryGetValue(((uint)(ushort)leftGid << 16) | (ushort)rightGid, out var v) ? v : 0;
    }

    private Dictionary<uint, short> ParseKern()
    {
        var pairs = new Dictionary<uint, short>();
        if (!_tables.TryGetValue("kern", out var t) || t.offset + 4 > _data.Length) return pairs;
        var nTables = ReadUInt16(t.offset + 2);
        var pos = t.offset + 4;
        var end = Math.Min(t.offset + t.length, _data.Length);
        for (var i = 0; i < nTables && pos + 6 <= end; i++)
        {
            var subLength = ReadUInt16(pos + 2);
            var coverage = ReadUInt16(pos + 4);
            // format-0 horizontal, not cross-stream
            if ((coverage >> 8) == 0 && (coverage & 1) != 0 && (coverage & 4) == 0 && pos + 14 <= end)
            {
                var nPairs = ReadUInt16(pos + 6);
                var p = pos + 14;
                for (var k = 0; k < nPairs && p + 6 <= end; k++, p += 6)
                {
                    var key = ((uint)ReadUInt16(p) << 16) | (uint)ReadUInt16(p + 2);
                    pairs[key] = (short)ReadUInt16(p + 4);
                }
            }
            pos += subLength >= 6 ? subLength : 6;
        }
        return pairs;
    }

    /// <summary>The lowest and highest point of a glyph, in font units, as its glyf header states them - a
    /// composite glyph's whole box, its accent included; null for an empty or missing glyph.</summary>
    public (double YMin, double YMax)? GetVerticalExtent(int glyphId)
    {
        if (_locaOffsets is null || glyphId < 0 || glyphId + 1 >= _locaOffsets.Length) return null;
        var start = _glyfOffset + _locaOffsets[glyphId];
        var end = _glyfOffset + _locaOffsets[glyphId + 1];
        if (start >= end || start + 10 > _data.Length) return null;
        return (ReadInt16(start + 4), ReadInt16(start + 8));
    }

    /// <summary>Get glyph outline by glyph ID, or null for empty/missing glyphs.</summary>
    public GlyphOutline? GetOutline(int glyphId)
    {
        if (_locaOffsets is null || glyphId < 0 || glyphId >= _numGlyphs)
            return null;

        return ParseGlyph(glyphId, 0);
    }

    private GlyphOutline? ParseGlyph(int glyphId, int depth)
    {
        if (depth > 10 || _locaOffsets is null) return null;
        // A composite glyph names its components by index, straight out of the font file,
        // and reaches this method without passing GetOutline's range check. A component
        // index past the end of /loca then read one entry BEYOND it for the glyph's end
        // offset and took the page down with it.
        if (glyphId < 0 || glyphId + 1 >= _locaOffsets.Length) return null;

        var start = _glyfOffset + _locaOffsets[glyphId];
        var end = _glyfOffset + _locaOffsets[glyphId + 1];
        if (start >= end || start + 10 > _data.Length) return null;

        var numContours = ReadInt16(start);
        var xMin = ReadInt16(start + 2);
        var yMin = ReadInt16(start + 4);
        var xMax = ReadInt16(start + 6);
        var yMax = ReadInt16(start + 8);

        if (depth == 0 && TryInstructedGlyph(glyphId, start + 10, numContours) is { } assembled) return assembled;
        if (numContours >= 0)
            return ParseSimpleGlyph(start + 10, numContours, xMin, yMin, xMax, yMax);
        else
            return ParseCompositeGlyph(start + 10, depth, xMin, yMin, xMax, yMax);
    }

    private GlyphOutline? ParseSimpleGlyph(int offset, int numContours, double xMin, double yMin, double xMax, double yMax)
    {
        var sg = new SimpleGlyphState();
        sg.offset = offset;
        sg.numContours = numContours;
        sg.xMin = xMin;
        sg.yMin = yMin;
        sg.xMax = xMax;
        sg.yMax = yMax;
        if (sg.numContours == 0) return null;

        sg.endPts = new int[sg.numContours];
        for (var i = 0; i < sg.numContours; i++)
        {
            if (sg.offset + 2 > _data.Length) return null;
            sg.endPts[i] = ReadUInt16(sg.offset);
            sg.offset += 2;
        }

        sg.numPoints = sg.endPts[sg.numContours - 1] + 1;

        // Skip instructions
        if (sg.offset + 2 > _data.Length) return null;
        sg.instrLen = ReadUInt16(sg.offset);
        sg.offset += 2 + sg.instrLen;

        sg.flags = new byte[sg.numPoints];
        for (var i = 0; i < sg.numPoints; i++)
        {
            var lastFlagged = ReadGlyphFlags(sg, i);
            if (lastFlagged is null) return null;
#pragma warning disable S127 // a repeated flag fills several points - the scan steps past the repeats
            i = lastFlagged.Value;
#pragma warning restore S127
        }

        sg.xCoords = new double[sg.numPoints];
        sg.x = 0;
        for (var i = 0; i < sg.numPoints; i++)
        {
            if (!ReadGlyphXCoords(sg, i)) return null;
        }

        sg.yCoords = new double[sg.numPoints];
        sg.y = 0;
        for (var i = 0; i < sg.numPoints; i++)
        {
            if (!ReadGlyphYCoords(sg, i)) return null;
        }

        sg.contours = new ContourPoint[sg.numContours][];
        sg.ptIdx = 0;
        for (var c = 0; c < sg.numContours; c++)
        {
            if (!BuildGlyphContours(sg, c)) return null;
        }

        return new GlyphOutline(sg.contours, sg.xMin, sg.yMin, sg.xMax, sg.yMax);
    }

    private GlyphOutline? ParseCompositeGlyph(int offset, int depth,
        double xMin, double yMin, double xMax, double yMax)
    {
        var allContours = new List<ContourPoint[]>();

        while (offset + 4 <= _data.Length)
        {
            var compFlags = ReadUInt16(offset);
            var compGid = ReadUInt16(offset + 2);
            offset += 4;

            // Read arguments (translation offsets)
            double dx = 0, dy = 0;
            if ((compFlags & 0x0001) != 0) // ARG_1_AND_2_ARE_WORDS
            {
                if (offset + 4 > _data.Length) break;
                dx = ReadInt16(offset);
                dy = ReadInt16(offset + 2);
                offset += 4;
            }
            else
            {
                if (offset + 2 > _data.Length) break;
                dx = (sbyte)_data[offset];
                dy = (sbyte)_data[offset + 1];
                offset += 2;
            }

            // Read transform
            double a = 1, b = 0, c = 0, d = 1;
            if ((compFlags & 0x0008) != 0) // WE_HAVE_A_SCALE
            {
                if (offset + 2 > _data.Length) break;
                a = d = ReadFixed2Dot14(offset);
                offset += 2;
            }
            else if ((compFlags & 0x0040) != 0) // WE_HAVE_AN_X_AND_Y_SCALE
            {
                if (offset + 4 > _data.Length) break;
                a = ReadFixed2Dot14(offset);
                d = ReadFixed2Dot14(offset + 2);
                offset += 4;
            }
            else if ((compFlags & 0x0080) != 0) // WE_HAVE_A_TWO_BY_TWO
            {
                if (offset + 8 > _data.Length) break;
                a = ReadFixed2Dot14(offset);
                b = ReadFixed2Dot14(offset + 2);
                c = ReadFixed2Dot14(offset + 4);
                d = ReadFixed2Dot14(offset + 6);
                offset += 8;
            }

            // Recursively get component outline
            var compOutline = ParseGlyph(compGid, depth + 1);
            if (compOutline is not null)
            {
                foreach (var contour in compOutline.Contours)
                {
                    var transformed = new ContourPoint[contour.Length];
                    for (var i = 0; i < contour.Length; i++)
                    {
                        var p = contour[i];
                        var tx = a * p.X + c * p.Y + dx;
                        var ty = b * p.X + d * p.Y + dy;
                        transformed[i] = new ContourPoint(tx, ty, p.OnCurve);
                    }
                    allContours.Add(transformed);
                }
            }

            if ((compFlags & 0x0020) == 0) // no MORE_COMPONENTS
                break;
        }

        if (allContours.Count == 0) return null;
        return new GlyphOutline(allContours.ToArray(), xMin, yMin, xMax, yMax);
    }

    #region Table parsing helpers

    private void ParseTableDirectory()
    {
        if (_data.Length < 12) return;
        // TrueType Collection ('ttcf'): the file starts with a TTC header, not an
        // sfnt table directory. The offset table for the first embedded font lives
        // at the first entry of the TTC's offset array (byte 12); rebase there.
        // Table offsets inside the directory are absolute from the start of the
        // file, so no further adjustment is needed once we read the right directory.
        int baseOff = 0;
        if (_data.Length >= 16 && _data[0] == (byte)'t' && _data[1] == (byte)'t'
            && _data[2] == (byte)'c' && _data[3] == (byte)'f')
        {
            baseOff = (int)ReadUInt32(12);
            if (baseOff < 0 || baseOff + 12 > _data.Length) return;
        }
        var numTables = ReadUInt16(baseOff + 4);
        for (var i = 0; i < numTables; i++)
        {
            var entryOffset = baseOff + 12 + i * 16;
            if (entryOffset + 16 > _data.Length) break;
            var tag = Encoding.ASCII.GetString(_data, entryOffset, 4);
            var offset = (int)ReadUInt32(entryOffset + 8);
            var length = (int)ReadUInt32(entryOffset + 12);
            _tables[tag] = (offset, length);
        }
    }

    private void ParseHead()
    {
        if (!_tables.TryGetValue("head", out var t) || t.offset + 54 > _data.Length) return;
        UnitsPerEm = ReadUInt16(t.offset + 18);
        // indexToLocFormat: 0 = short (2-byte) loca, anything else = long (4-byte).
        // The spec only defines 0/1, but some subsetters emit a non-standard value such
        // as 0x0100; FreeType/fontTools treat any non-zero as long, so a strict `== 1`
        // wrongly falls back to short loca and reads every glyph at the wrong offset
        // (outlines come out as .notdef boxes or empty).
        _isLongLoca = ReadInt16(t.offset + 50) != 0;
    }

    private void ParseMaxp()
    {
        if (!_tables.TryGetValue("maxp", out var t) || t.offset + 6 > _data.Length) return;
        _numGlyphs = ReadUInt16(t.offset + 4);
    }

    private int[]? ParseLoca()
    {
        if (!_tables.TryGetValue("loca", out var t)) return null;
        var offsets = new int[_numGlyphs + 1];
        for (var i = 0; i <= _numGlyphs; i++)
        {
            if (_isLongLoca)
            {
                var pos = t.offset + i * 4;
                if (pos + 4 > _data.Length) break;
                offsets[i] = (int)ReadUInt32(pos);
            }
            else
            {
                var pos = t.offset + i * 2;
                if (pos + 2 > _data.Length) break;
                offsets[i] = ReadUInt16(pos) * 2;
            }
        }
        return offsets;
    }

    private const int UnicodePlatform = 0;
    private const int WindowsPlatform = 3;
    private const int WindowsSymbolEncoding = 0;

    /// <summary>Where a symbol table keeps the font's codes: code c at U+F000 + c.</summary>
    internal const int SymbolCodeBase = 0xF000;

    /// <summary>True when the character table read is the Windows symbol one and the program
    /// carries no Unicode table: an entry of <see cref="CMap"/> at U+F000 + code is then that
    /// code's glyph, and its mirror at the code is not a character's.</summary>
    public bool HasSymbolTableOnly { get; private set; }

    private void ParseCMap()
    {
        if (!_tables.TryGetValue("cmap", out var t)) return;
        var off = t.offset;
        if (off + 4 > _data.Length) return;
        var numSubtables = ReadUInt16(off + 2);

        // Prefer formats by priority: 12 (full Unicode) > 4 (BMP) > 6 (Mac Roman trimmed)
        // > 0 (Mac byte table). Formats 6 and 0 / platform 1 are what PDF tools emit for
        // embedded subset TrueType fonts — the bytes in the content stream are direct
        // codes into these trimmed tables, not Unicode code points. Without parsing them
        // the cmap stays empty for those fonts and the renderer can't find any glyph.
        int fmt0Offset = -1, fmt4Offset = -1, fmt6Offset = -1, fmt12Offset = -1;
        var fmt4IsSymbol = false;
        var hasUnicodeTable = false;
        for (var i = 0; i < numSubtables; i++)
        {
            var subOff = off + 4 + i * 8;
            if (subOff + 8 > _data.Length) break;
            var platform = ReadUInt16(subOff);
            var encoding = ReadUInt16(subOff + 2);
            var subtableOffset = off + (int)ReadUInt32(subOff + 4);

            if (subtableOffset + 2 > _data.Length) continue;
            var format = ReadUInt16(subtableOffset);
            if (platform == UnicodePlatform || (platform == WindowsPlatform && encoding != WindowsSymbolEncoding))
                hasUnicodeTable = true;
            if (format == 12) fmt12Offset = subtableOffset;
            else if (format == 4 && fmt4Offset < 0)
            {
                fmt4Offset = subtableOffset;
                fmt4IsSymbol = platform == WindowsPlatform && encoding == WindowsSymbolEncoding;
            }
            else if (format == 6 && fmt6Offset < 0) fmt6Offset = subtableOffset;
            else if (format == 0 && fmt0Offset < 0) fmt0Offset = subtableOffset;
        }

        HasSymbolTableOnly = fmt12Offset < 0 && fmt4IsSymbol && !hasUnicodeTable;
        if (fmt12Offset >= 0)
            ParseCMapFormat12(fmt12Offset);
        else if (fmt4Offset >= 0)
            ParseCMapFormat4(fmt4Offset);
        else if (fmt6Offset >= 0)
            ParseCMapFormat6(fmt6Offset);
        else if (fmt0Offset >= 0)
            ParseCMapFormat0(fmt0Offset);
    }

    // Format 0 (byte encoding table, OpenType §cmap): 2 (format) + 2 (length) +
    // 2 (language) followed by a 256-entry array mapping each byte code directly to a
    // glyph id. Common in subset TrueType fonts carrying only a (1,0) Mac cmap.
    private void ParseCMapFormat0(int off)
    {
        var arrayOff = off + 6;
        if (arrayOff + 256 > _data.Length) return;
        for (var c = 0; c < 256; c++)
        {
            int gid = _data[arrayOff + c];
            if (gid != 0) CMap.TryAdd(c, gid);
        }
    }

    private void ParseCMapFormat6(int off)
    {
        if (off + 10 > _data.Length) return;
        var firstCode = ReadUInt16(off + 6);
        var entryCount = ReadUInt16(off + 8);
        var arrayOff = off + 10;
        if (arrayOff + entryCount * 2 > _data.Length) return;
        for (var i = 0; i < entryCount; i++)
        {
            var gid = ReadUInt16(arrayOff + i * 2);
            if (gid != 0) CMap.TryAdd(firstCode + i, gid);
        }
    }

    /// <summary>
    /// Some PDF tools embed subset fonts whose only cmap subtable is Symbol-encoding
    /// (platform 3 / encoding 0). Symbol fonts map characters to the Private Use Area
    /// 0xF000-0xF0FF, so when the content stream contains byte 0x21 the cmap entry
    /// for it sits under code 0xF021. Subset fonts that number their glyphs from 1 use
    /// the low part of that range (0xF001-0xF01F) too, so mirror the whole 0xF000-0xF0FF
    /// block down to its low-byte equivalent so lookups keyed by the raw content-stream
    /// byte hit.
    /// </summary>
    internal void MirrorSymbolPuaEntries()
    {
        var puaPairs = new List<(int low, int gid)>();
        foreach (var kv in CMap)
        {
            if (kv.Key >= 0xF000 && kv.Key <= 0xF0FF)
                puaPairs.Add((kv.Key & 0xFF, kv.Value));
        }
        foreach (var (low, gid) in puaPairs)
            CMap.TryAdd(low, gid);
    }

    private void ParseCMapFormat4(int off)
    {
        if (off + 14 > _data.Length) return;
        var segCount = ReadUInt16(off + 6) / 2;
        var endCodesOff = off + 14;
        var startCodesOff = endCodesOff + segCount * 2 + 2; // +2 for reservedPad
        var idDeltaOff = startCodesOff + segCount * 2;
        var idRangeOff = idDeltaOff + segCount * 2;

        for (var i = 0; i < segCount; i++)
        {
            var endCode = ReadUInt16(endCodesOff + i * 2);
            var startCode = ReadUInt16(startCodesOff + i * 2);
            var idDelta = ReadInt16(idDeltaOff + i * 2);
            var idRangeOffset = ReadUInt16(idRangeOff + i * 2);

            if (startCode == 0xFFFF) break;

            for (var c = startCode; c <= endCode; c++)
            {
                int gid;
                if (idRangeOffset == 0)
                {
                    gid = (c + idDelta) & 0xFFFF;
                }
                else
                {
                    var glyphOff = idRangeOff + i * 2 + idRangeOffset + (c - startCode) * 2;
                    if (glyphOff + 2 > _data.Length) continue;
                    gid = ReadUInt16(glyphOff);
                    if (gid != 0) gid = (gid + idDelta) & 0xFFFF;
                }
                if (gid != 0)
                    CMap.TryAdd(c, gid);
            }
        }
    }

    private void ParseCMapFormat12(int off)
    {
        if (off + 16 > _data.Length) return;
        var numGroups = (int)ReadUInt32(off + 12);
        var groupOff = off + 16;
        for (var i = 0; i < numGroups; i++)
        {
            var gOff = groupOff + i * 12;
            if (gOff + 12 > _data.Length) break;
            var startCharCode = (int)ReadUInt32(gOff);
            var endCharCode = (int)ReadUInt32(gOff + 4);
            var startGlyphId = (int)ReadUInt32(gOff + 8);
            for (var c = startCharCode; c <= endCharCode; c++)
                CMap.TryAdd(c, startGlyphId + (c - startCharCode));
        }
    }

    #endregion

    #region Binary reading

    private short ReadInt16(int offset) =>
        (short)((_data[offset] << 8) | _data[offset + 1]);

    private int ReadUInt16(int offset) =>
        (_data[offset] << 8) | _data[offset + 1];

    private uint ReadUInt32(int offset) =>
        ((uint)_data[offset] << 24) | ((uint)_data[offset + 1] << 16) |
        ((uint)_data[offset + 2] << 8) | _data[offset + 3];

    private double ReadFixed2Dot14(int offset)
    {
        var raw = ReadInt16(offset);
        return raw / 16384.0;
    }

    #endregion
}
