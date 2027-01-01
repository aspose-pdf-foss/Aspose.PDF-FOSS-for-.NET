using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextAbsorber
{
    /// <summary>True when the font's /Encoding /Differences carries glyph names that
    /// aren't Adobe-Glyph-List-resolvable (custom "G12"-style or arbitrary tags) — the
    /// decoded text for such runs is best-effort, and with
    /// <see cref="TextSearchOptions.LogTextExtractionErrors"/> each affected show
    /// operator is reported through <see cref="Errors"/>.</summary>
    internal static bool DifferencesNotAglCompliant(PdfDictionary? fontDict, PdfReader reader)
    {
        if (fontDict is null) return false;
        var encodingObj = fontDict.Get("Encoding");
        var encodingDict = encodingObj as PdfDictionary ?? (encodingObj is null ? null : reader.ResolveDict(encodingObj));
        if (encodingDict is null) return false;
        var diffObj = reader.Resolve(encodingDict.Get("Differences"));
        if (diffObj is not PdfArray diffArray || diffArray.Count == 0) return false;
        foreach (var item in diffArray)
        {
            if (item is not PdfName nameVal) continue;
            var name = nameVal.Value;
            if (name.Length == 1) continue;
            if (GlyphNameToUnicode.ContainsKey(name)) continue;
            if (name.StartsWith("uni", StringComparison.Ordinal) && name.Length >= 7 && IsAllHex(name.Substring(3))) continue;
            if (name.Length >= 5 && name.Length <= 7 && name[0] == 'u' && IsAllHex(name.Substring(1))) continue;
            if (IsUnicName(name)) continue;
            return true; // e.g. "G12" glyph-index names, producer-specific tags
        }
        return false;
    }

    private void RecordAglError(string? fontKey, string extracted, double x, double y)
    {
        var key = fontKey ?? "?";
        var summary = $"Font {key} contains glyphs notification that isn't compliant with Adobe Glyph List.";
        var description = "The font has Differences array. It is used for glyph to Unicode mapping. "
            + "But font's glyphs notification isn't compliant with Adobe Glyph List. "
            + string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "The text on position {{X={0:0.###},Y={1:0.###}}} may be extracted incorrectly.", x, y);
        Errors.Add(new TextExtractionError
        {
            PageIndex = _currentPageNumber,
            Message = summary,
            Summary = summary,
            Description = description,
            ExtractedText = extracted,
            FontKey = key,
            Location = new TextExtractionErrorLocation
            {
                PageNumber = _currentPageNumber,
                FontUsedKey = key,
                TextStartPoint = new Aspose.Pdf.Point(x, y),
            },
        });
    }

    /// <summary>
    /// Decode a byte string using the font's encoding. Used by both TextAbsorber and TextFragmentAbsorber.
    /// </summary>
    internal static string DecodeStringPublic(byte[] bytes, Dictionary<int, string>? toUnicode,
        PdfDictionary? fontDict, PdfReader reader, bool foldNbsp = true)
        => NormalizeDecoded(DecodeString(bytes, toUnicode, fontDict, reader), foldNbsp);

    /// <summary>
    /// Normalize a decoded text string for extraction. Full-page plain extraction
    /// folds U+00A0 (non-breaking space) to a regular
    /// space, but RECT-LIMITED extraction preserves NBSP verbatim: the
    /// windowed output keeps the source's NBSP glyphs, and phrase
    /// asserts depend on it. Fragment extraction (TextFragmentAbsorber) always
    /// preserves it (foldNbsp=false).
    /// </summary>
    private static string NormalizeDecoded(string s, bool foldNbsp = true)
    {
        if (foldNbsp && s.IndexOf('\u00a0') >= 0) s = s.Replace('\u00a0', ' ');
        // Some PDFs ship a buggy ToUnicode CMap that maps a whitespace glyph to a
        // sequence containing CR/LF (e.g. the space glyph -> "\t\r  "). Those are
        // glyph text, not line structure (the absorber emits its own line breaks
        // from Td/T*/' positioning), so a stray CR/LF inside decoded glyph text
        // would corrupt extraction. Collapse any whitespace run that contains a
        // CR or LF into a single space; tab-only and normal spacing are untouched.
        // This holds in RAW mode too: the raw output of a document whose space
        // glyph decodes to CR/LF keeps its words on one line.
        if (s.IndexOf('\r') >= 0 || s.IndexOf('\n') >= 0)
            s = CollapseControlWhitespace(s);
        return s;
    }

    private static string CollapseControlWhitespace(string s)
    {
        static bool IsWs(char c) => c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f' || c == '\v';
        var sb = new System.Text.StringBuilder(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            if (IsWs(s[i]))
            {
                int j = i;
                bool hasBreak = false;
                while (j < s.Length && IsWs(s[j]))
                {
                    if (s[j] == '\r' || s[j] == '\n') hasBreak = true;
                    j++;
                }
                if (hasBreak) sb.Append(' ');          // whitespace run with CR/LF -> single space
                else sb.Append(s, i, j - i);            // no CR/LF -> leave untouched
                i = j;
            }
            else
            {
                sb.Append(s[i]);
                i++;
            }
        }
        return sb.ToString();
    }

    private static string DecodeString(byte[] bytes, Dictionary<int, string>? toUnicode,
        PdfDictionary? fontDict, PdfReader reader)
    {
        // Resolve Differences encoding upfront (used as fallback below)
        Dictionary<int, string>? differences = null;
        string? baseEncodingName = null;

        var encodingObj = fontDict?.Get("Encoding");
        PdfDictionary? encodingDict = null;
        if (encodingObj is PdfDictionary ed)
            encodingDict = ed;
        else if (encodingObj is not null)
            encodingDict = reader.ResolveDict(encodingObj);

        if (encodingDict is not null)
        {
            differences = GlyphIndexDifferences(fontDict, encodingDict, reader) ?? ParseDifferencesEncoding(encodingDict, reader);
            baseEncodingName = encodingDict.GetName("BaseEncoding");
        }

        // 1. ToUnicode CMap — highest priority; Differences used as fallback for unmapped codes
        if (toUnicode is not null)
        {
            return MapSymbolPrivateUse(DecodeWithToUnicode(bytes, toUnicode, fontDict, differences, baseEncodingName, reader), fontDict);
        }

        // Identity-H / Identity-V — 2-byte CID encoding
        // Also handle Uni*-UCS2-* / Uni*-UTF16-* predefined CMaps (2-byte big-endian → Unicode codepoint)
        if (DecodeType0String(bytes, toUnicode, fontDict, reader) is { } decodeType0StringResult) return decodeType0StringResult;
        // 2. Differences from Encoding dict
        if (differences is not null)
        {
            var sb = new StringBuilder();
            foreach (var b in bytes)
            {
                if (differences.TryGetValue(b, out var mapped))
                    sb.Append(mapped);
                else if (baseEncodingName is null && BuiltInStandardCharacter(b, fontDict) is { } builtIn)
                    sb.Append(builtIn);
                else
                    sb.Append(DecodeByteWithEncoding(b, baseEncodingName));
            }
            return sb.ToString();
        }

        // 3. BaseEncoding from Encoding dict (no Differences)
        if (baseEncodingName is not null)
            return DecodeWithNamedEncoding(bytes, baseEncodingName);

        // 4. Encoding is a name
        var encoding = fontDict?.GetName("Encoding");
        if (encoding is not null)
            return DecodeWithNamedEncoding(bytes, encoding);

        // 4b. No /ToUnicode and no /Encoding at all: a symbolic embedded subset font
        // (FirstChar 1, custom glyph order) whose only Unicode signal is its own program.
        // Recover code → Unicode from the embedded cmap + post glyph names (Adobe Glyph
        // List). Without this the bytes fall through to WinAnsi and Cyrillic/Greek subsets
        // decode as control-char mojibake.
        if (DecodeWithoutEncodingEntry(bytes, encodingObj, fontDict, reader) is { } decodeWithoutEncodingEntryResult) return decodeWithoutEncodingEntryResult;
        // 5. Check for Symbol or ZapfDingbats built-in font encoding
        if (DecodeSymbolFontString(bytes, fontDict) is { } decodeSymbolFontStringResult) return decodeSymbolFontStringResult;
        // 6. Default: WinAnsiEncoding
        return DecodeWithNamedEncoding(bytes, null);
    }

    /// <summary>The character a code shows through a Latin Standard-14 font's own encoding where a
    /// /Differences array names no other: StandardEncoding's high range (0xAE is fi, 0xD0 the em
    /// dash), not WinAnsi's (the registered sign, Eth). Null for any other font, or a code below
    /// the range the two encodings disagree in.</summary>
    internal static string? BuiltInStandardCharacter(byte code, PdfDictionary? fontDict)
    {
        if (fontDict is null || !IsStandardLatinType1(fontDict)) return null;
        if (code < StandardHighRangeStart && code != QuoteRightCode && code != QuoteLeftCode) return null;
        // A code StandardEncoding leaves undefined shows nothing through the face's own encoding.
        if (Type1StandardEncoding.GetName(code) is not { } glyphName) return string.Empty;
        return GlyphNameToUnicode.TryGetValue(glyphName, out var character) ? character : null;
    }

    // The first code StandardEncoding and WinAnsi disagree on outside the quotes (ISO 32000-1 Annex D),
    // and the two quote codes they disagree on in the ASCII range (quoteright, quoteleft).
    private const byte StandardHighRangeStart = 0xA1;
    private const byte QuoteRightCode = 0x27;
    private const byte QuoteLeftCode = 0x60;

    /// <summary>True for a non-embedded Latin Standard-14 Type 1 font (Helvetica /
    /// Times / Courier families) — the fonts whose built-in encoding is Adobe
    /// StandardEncoding. Symbol and ZapfDingbats have their own built-ins and are
    /// handled separately; an embedded program carries its own encoding.</summary>
    internal static bool IsStandardLatinType1(PdfDictionary fontDict)
    {
        if (fontDict.GetName("Subtype") != "Type1") return false;
        var baseFont = fontDict.GetName("BaseFont");
        if (baseFont is null) return false;
        var clean = baseFont.Contains('+') ? baseFont[(baseFont.IndexOf('+') + 1)..] : baseFont;
        return clean is "Helvetica" or "Helvetica-Bold" or "Helvetica-Oblique" or "Helvetica-BoldOblique"
            or "Times-Roman" or "Times-Bold" or "Times-Italic" or "Times-BoldItalic"
            or "Courier" or "Courier-Bold" or "Courier-Oblique" or "Courier-BoldOblique";
    }

    private static string DecodeWithNamedEncoding(byte[] bytes, string? encoding)
    {
        if (encoding == "MacRomanEncoding")
        {
            var sb = new StringBuilder(bytes.Length);
            foreach (var b in bytes)
                sb.Append(DecodeByteWithEncoding(b, "MacRomanEncoding"));
            return sb.ToString();
        }

        // WinAnsiEncoding or null (default)
        if (encoding == "WinAnsiEncoding" || encoding is null)
        {
            var sb = new StringBuilder(bytes.Length);
            foreach (var b in bytes)
                sb.Append(DecodeByteWithEncoding(b, "WinAnsiEncoding"));
            return sb.ToString();
        }

        // Identity-H / Identity-V and other 2-byte predefined CJK CMaps
        if (encoding == "Identity-H" || encoding == "Identity-V" ||
            encoding.Contains("-UCS2-") || encoding.Contains("-UTF16-"))
            return DecodeCidString(bytes, null);

        // Unknown encoding — treat as WinAnsi
        var sb2 = new StringBuilder(bytes.Length);
        foreach (var b in bytes)
            sb2.Append(DecodeByteWithEncoding(b, "WinAnsiEncoding"));
        return sb2.ToString();
    }

    private static char DecodeByteWithEncoding(byte b, string? encoding)
    {
        if (encoding == "MacRomanEncoding")
        {
            if (b < 128)
                return (char)b;
            return MacRomanEncoding.TryGetValue(b, out var ch) ? ch : (char)b;
        }

        // WinAnsiEncoding (default)
        if (b < 128)
            return (char)b;
        return WinAnsiEncoding.TryGetValue(b, out var wch) ? wch : (char)b;
    }

    /// <summary>
    /// Parse the /Differences array from an encoding dictionary.
    /// Returns a map from byte code to Unicode string, or null if no Differences found.
    /// </summary>
    internal static Dictionary<int, string>? ParseDifferencesEncoding(PdfDictionary encodingDict, PdfReader reader)
    {
        // The map is read for every string shown under the font; it is parsed once per
        // encoding dictionary and held beside it for as long as the dictionary lives.
        return DifferencesByEncoding.GetValue(encodingDict, d => new ParsedDifferences(ParseDifferences(d, reader))).Map;
    }

    private sealed record ParsedDifferences(Dictionary<int, string>? Map);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PdfDictionary, ParsedDifferences> DifferencesByEncoding = new();

    private static Dictionary<int, string>? ParseDifferences(PdfDictionary encodingDict, PdfReader reader)
    {
        var diffObj = encodingDict.Get("Differences");
        PdfArray? diffArray = null;

        if (diffObj is PdfArray arr)
            diffArray = arr;
        else if (diffObj is not null)
        {
            // Could be an indirect reference
            var resolved = reader.Resolve(diffObj);
            if (resolved is PdfArray resolvedArr)
                diffArray = resolvedArr;
        }

        if (diffArray is null || diffArray.Count == 0)
            return null;

        var map = new Dictionary<int, string>();
        var currentCode = 0;

        foreach (var item in diffArray)
        {
            if (item is PdfInteger intVal)
            {
                currentCode = (int)intVal.Value;
            }
            else if (item is PdfName nameVal)
            {
                var glyphName = nameVal.Value;
                var resolved = ResolveGlyphName(glyphName);
                if (resolved is not null)
                    map[currentCode] = resolved;
                else
                    map[currentCode] = ((char)currentCode).ToString(); // fallback to code point
                currentCode++;
            }
        }

        return map.Count > 0 ? map : null;
    }

    /// <summary>
    /// Resolve an Adobe glyph name to its Unicode string representation.
    /// Supports dictionary lookup, uni&lt;XXXX&gt; and u&lt;XXXX&gt; patterns.
    /// </summary>
    internal static string? ResolveGlyphName(string name)
    {
        // Single ASCII character — return as-is
        if (name.Length == 1) return name;

        // Dictionary lookup
        if (GlyphNameToUnicode.TryGetValue(name, out var unicode))
            return unicode;

        // uni<XXXX> form — explicit Unicode codepoint(s), groups of 4 hex digits
        if (name.Length >= 7 && name.StartsWith("uni", StringComparison.Ordinal))
        {
            var hex = name.Substring(3);
            if (hex.Length % 4 == 0 && IsAllHex(hex))
            {
                var sb = new StringBuilder();
                for (int i = 0; i < hex.Length; i += 4)
                    sb.Append((char)Convert.ToInt32(hex.Substring(i, 4), 16));
                return sb.Length > 0 ? sb.ToString() : null;
            }
        }

        // u<XXXX> form — single codepoint, 4-6 hex digits
        if (name.Length >= 5 && name.Length <= 7 && name[0] == 'u' && IsAllHex(name.Substring(1)))
            return char.ConvertFromUtf32(Convert.ToInt32(name.Substring(1), 16));

        if (IsUnicName(name))
            return ((char)Convert.ToInt32(name.Substring(UnicPrefix.Length), 16)).ToString();

        // AGL underscore ligatures — components joined with '_' (/f_i, /f_f_i):
        // the joined component NAME is looked up first so the standard ligature
        // codepoints apply ("f"+"i" → "fi" → U+FB01), else the components'
        // resolutions concatenate.
#pragma warning disable S2692 // a match at index 0 is deliberately excluded here
        if (name.IndexOf('_') > 0)
#pragma warning restore S2692
        {
            var parts = name.Split('_');
            var joinedName = string.Concat(parts);
            if (GlyphNameToUnicode.TryGetValue(joinedName, out var lig))
                return lig;
            var sb = new StringBuilder();
            foreach (var part in parts)
            {
                if (part.Length == 0) continue;
                var comp = ResolveGlyphName(part);
                if (comp is null) return null;
                sb.Append(comp);
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }

        // G<number> form — glyph index used as character code (common in subset fonts)
        // e.g. /G65 → 'A', /G32 → ' ', /G147 → U+201C via WinAnsi
        if (name.Length >= 2 && name[0] == 'G')
        {
            var suffix = name.Substring(1);
            if (suffix.Length > 0 && suffix.All(Compat.IsAsciiDigit))
            {
                var code = int.Parse(suffix);
                if (code < 128)
                    return ((char)code).ToString();
                // Map through WinAnsiEncoding for 128-255
                if (code < 256 && WinAnsiEncoding.TryGetValue((byte)code, out var wch))
                    return wch.ToString();
                return char.ConvertFromUtf32(code);
            }
        }

        return null;
    }

    private const string UnicPrefix = "UNIC";
    private const int HexDigitsPerCodeUnit = 4;

    /// <summary>"UNIC" and four hex digits (/UNIC00E8): a producer's upper-case spelling of the
    /// uni&lt;XXXX&gt; form, naming the character by its code point as that form does.</summary>
    private static bool IsUnicName(string name) =>
        name.Length == UnicPrefix.Length + HexDigitsPerCodeUnit
        && name.StartsWith(UnicPrefix, StringComparison.Ordinal) && IsAllHex(name.Substring(UnicPrefix.Length));

    private static bool IsAllHex(string s)
    {
        foreach (var c in s)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f')))
                return false;
        }
        return s.Length > 0;
    }

    /// <summary>A ToUnicode destination of a lone noncharacter (U+FFFF/U+FFFE)
    /// marks "unicode unknown", not a mapping.</summary>
    internal static bool IsUnknownToUnicodeDst(string s)
        => s.Length == 1 && (s[0] == '￿' || s[0] == '￾');

    /// <summary>The characters that ARE ligatures: the Latin ij/IJ pair, the f-ligature
    /// block, and the ae/oe letters. A glyph the encoding names as one of these keeps it
    /// even when the CMap spells the ligature out letter by letter.</summary>
    private static bool IsLigatureChar(char c) =>
        c is '\u0132' or '\u0133'                       // IJ, ij
          or '\u00C6' or '\u00E6'                       // AE, ae
          or '\u0152' or '\u0153'                       // OE, oe
          or >= '\uFB00' and <= '\uFB06';               // ff, fi, fl, ffi, ffl, st

    /// <summary>True when <paramref name="mapped"/> is the first letter only of the
    /// several letters <paramref name="ligature"/> stands for ("f" for U+FB01).</summary>
    private static bool IsTruncatedLigature(char mapped, char ligature)
    {
        var letters = ligature.ToString().Normalize(NormalizationForm.FormKC);
        return letters.Length > 1 && letters[0] == mapped;
    }

    /// <summary>The text of a show string through the font's ToUnicode map, each code cut as the font
    /// cuts it: a simple font's codes are one byte each (9.6.2) and a composite font's take the bytes
    /// its CMap's codespace ranges give them (9.7.6.2), so no code is read together with the byte after
    /// it - a simple font whose code 0 is a letter keeps that letter, where the pair 00 nn read as the
    /// two-byte key 0x00nn took the next code's text in its place. A composite font whose codes are
    /// all two bytes, and a font the caller does not name, take the two-byte code first.</summary>
    private static string DecodeWithToUnicode(byte[] bytes, Dictionary<int, string> map,
        PdfDictionary? fontDict,
        Dictionary<int, string>? differences = null, string? baseEncodingName = null, PdfReader? reader = null)
    {
        var isCid = fontDict?.GetName("Subtype") == "Type0";
        if (fontDict is not null && !isCid)
            return DecodeSimpleWithToUnicode(bytes, map, differences, baseEncodingName);
        if (isCid && ShowCodespace.Of(fontDict, reader) is { IsTwoByte: false } codespace)
            return DecodeByCodespace(bytes, map, codespace, fontDict, reader);
        var sb = new StringBuilder();
        var i = 0;

        while (i < bytes.Length)
        {
            // Try 2-byte lookup first (a CID font's codes)
            if (i + 1 < bytes.Length)
            {
                var code2 = (bytes[i] << 8) | bytes[i + 1];
                // Bypass a U+FFFF "unicode unknown" destination only when there is a
                // /Differences glyph name to fall through to (pdfTeX ligature codes in a
                // simple font). A CID font has no Differences, so its U+FFFF separators
                // must be kept — they get stripped downstream and replaced with the
                // U+A880 placeholder; the raw-code fallback below would corrupt them.
                if (map.TryGetValue(code2, out var mapped2) &&
                    !(IsUnknownToUnicodeDst(mapped2) && differences is not null && differences.ContainsKey(code2)))
                {
                    sb.Append(mapped2);
                    i += 2;
                    continue;
                }
            }

            var code1 = bytes[i];
            // (a composite font whose codes are all two bytes has no one-byte code to read: the first byte of a code the
            // map leaves out is not code 0)
            var wholeCode = isCid && i + 1 < bytes.Length;
            if (!wholeCode && MappedOneByteCode(map, code1, differences, isCid) is { } mapped1)
            {
                sb.Append(mapped1);
                i++;
                continue;
            }

            // Try Differences encoding as fallback (single byte)
            if (differences is not null && differences.TryGetValue(code1, out var diffMapped))
            {
                sb.Append(diffMapped);
                i++;
                continue;
            }

            // Fallback for CID fonts: interpret 2-byte value as direct Unicode (UCS-2/UTF-16)
            if (isCid && i + 1 < bytes.Length)
            {
                sb.Append(UnmappedCompositeCode(fontDict, reader, (bytes[i] << 8) | bytes[i + 1]));
                i += 2;
            }
            else
            {
                sb.Append(DecodeByteWithEncoding(bytes[i], baseEncodingName));
                i++;
            }
        }

        return sb.ToString();
    }

    /// <summary>A simple font's show string through its ToUnicode map, one byte per code; a code the
    /// map does not name reads through the /Differences glyph names, then the base encoding.</summary>
    private static string DecodeSimpleWithToUnicode(byte[] bytes, Dictionary<int, string> map,
        Dictionary<int, string>? differences, string? baseEncodingName)
    {
        var sb = new StringBuilder(bytes.Length);
        foreach (var code in bytes)
        {
            if (MappedOneByteCode(map, code, differences, isCid: false) is { } mapped)
                sb.Append(mapped);
            else if (differences is not null && differences.TryGetValue(code, out var diffMapped))
                sb.Append(diffMapped);
            else
                sb.Append(DecodeByteWithEncoding(code, baseEncodingName));
        }
        return sb.ToString();
    }

    /// <summary>A composite font's show string through its ToUnicode map, each code as long as the
    /// codespace range holding it says (a CMap of one-byte codes, or of one- and two-byte codes); a code
    /// the map does not name reads as the font program names its glyph, else as its own value.</summary>
    private static string DecodeByCodespace(byte[] bytes, Dictionary<int, string> map, ShowCodespace codespace,
        PdfDictionary? fontDict, PdfReader? reader)
    {
        const int byteBits = 8;
        var sb = new StringBuilder(bytes.Length);
        var i = 0;
        while (i < bytes.Length)
        {
            var length = codespace.CodeLength(bytes, i);
            var code = 0;
            for (var k = 0; k < length; k++) code = (code << byteBits) | bytes[i + k];
            sb.Append(map.TryGetValue(code, out var mapped) ? mapped : UnmappedCompositeCode(fontDict, reader, code));
            i += length;
        }
        return sb.ToString();
    }

    /// <summary>A composite font's code its ToUnicode map does not name: the character the font program
    /// gives its glyph, else the code read as a UTF-16 unit (producers commonly make CID = Unicode), else -
    /// a code that would be a control character among them - the replacement character.</summary>
    private static string UnmappedCompositeCode(PdfDictionary? fontDict, PdfReader? reader, int code)
    {
        if (UnmappedCidText(fontDict, reader, code) is { } programText) return programText;
        return code is >= ' ' and < 0xD800 or > 0xDFFF and <= 0xFFFF ? ((char)code).ToString() : UnknownCharacter.ToString();
    }

    /// <summary>What a glyph reads as that neither the file nor its font gives a character for.</summary>
    internal const char UnknownCharacter = '\uFFFD';

    /// <summary>What a one-byte code reads as through the ToUnicode map; null when the map does not name
    /// it. A U+FFFF/U+FFFE destination is the producer saying "unicode unknown" (pdfTeX writes it for
    /// ligature glyphs), not a mapping: such a code falls through to its /Differences glyph name, which
    /// does resolve (/f_i is U+FB01).</summary>
    private static string? MappedOneByteCode(Dictionary<int, string> map, int code,
        Dictionary<int, string>? differences, bool isCid)
    {
        if (!map.TryGetValue(code, out var mapped)
            || (IsUnknownToUnicodeDst(mapped) && differences is not null && differences.ContainsKey(code)))
            return null;
        // A LIGATURE keeps its own character. When the CMap spells the glyph out
        // as the letters it is made of (a producer writing "ij" so the text can be
        // copied as separate letters) but the encoding names the glyph as a real
        // ligature character, the named one wins — that single character is what
        // the page draws and reads as. The test is deliberately narrow: only a
        // NAMED ligature qualifies, so a code whose CMap value merely carries a
        // trailing line break, or whose subset name resolves through a numeric
        // convention, keeps every character the CMap gave it. A CMap that gives only
        // the ligature's FIRST letter (a producer mapping the fi glyph to "f") loses
        // the rest of it, so the named ligature wins there too.
        if (!isCid && mapped.Length > 0 && !char.IsSurrogate(mapped[0])
            && differences is not null && differences.TryGetValue(code, out var ligature)
            && ligature.Length == 1 && IsLigatureChar(ligature[0])
            && (mapped.Length > 1 || IsTruncatedLigature(mapped[0], ligature[0])))
            return ligature;
        return mapped;
    }

    /// <summary>
    /// Extracts the CIDSystemInfo /Ordering from the first DescendantFont of a Type0 font.
    /// Returns null if not available or if Registry is not "Adobe".
    /// </summary>
    private static string? GetCidOrdering(PdfDictionary type0FontDict, PdfReader reader)
    {
        if (reader is null) return null;
        var descObj = reader.Resolve(type0FontDict.Get("DescendantFonts"));
        if (descObj is not PdfArray descArr || descArr.Count == 0) return null;
        var cidFontDict = reader.ResolveDict(descArr[0]);
        if (cidFontDict is null) return null;
        var cidSystemInfo = reader.ResolveDict(cidFontDict.Get("CIDSystemInfo"));
        if (cidSystemInfo is null) return null;
        // Registry and Ordering are PDF strings (not names)
        var registryObj = cidSystemInfo.Get("Registry");
        var registry = registryObj switch { PdfString rs => rs.ToText(), PdfName rn => rn.Value, _ => null };
        if (registry != "Adobe") return null;
        var orderingObj = cidSystemInfo.Get("Ordering");
        return orderingObj switch { PdfString os => os.ToText(), PdfName on2 => on2.Value, _ => null };
    }

    private static string DecodeCidString(byte[] bytes, Dictionary<int, string>? toUnicode,
        string? cidOrdering = null, Dictionary<int, int>? gidToUnicode = null)
    {
        if (toUnicode is not null)
            return DecodeWithToUnicode(bytes, toUnicode, null);

        var sb = new StringBuilder();
        for (var i = 0; i + 1 < bytes.Length; i += 2)
        {
            var code = (bytes[i] << 8) | bytes[i + 1];
            // Try Adobe predefined CID collection lookup first
            if (cidOrdering is not null)
            {
                var unicode = AdobeCidTables.LookupCid(cidOrdering, code);
                if (unicode is not null)
                {
                    sb.Append(char.ConvertFromUtf32(unicode.Value));
                    continue;
                }
            }
            // Identity ordering with no ToUnicode: reverse-map the glyph id to Unicode
            // through the embedded font program's cmap (built once per font).
            if (gidToUnicode is not null && gidToUnicode.TryGetValue(code, out var u))
            {
                sb.Append(char.ConvertFromUtf32(u));
                continue;
            }
            sb.Append((char)code);
        }
        return sb.ToString();
    }

    private sealed class PostNameMapEntry { public Dictionary<int, string>? Map; }

    /// <summary>
    /// Recover a byte-code → Unicode map for a simple (non-Type0) embedded TrueType font
    /// that carries neither /ToUnicode nor an /Encoding: walk the embedded program's cmap
    /// (code → glyph id) then its version-2.0 post table (glyph id → PostScript name) and
    /// resolve each name to Unicode through the Adobe Glyph List. This is how
    /// Cyrillic/Greek subset fonts (FirstChar 1, symbolic flag) that would otherwise
    /// decode as WinAnsi mojibake are read. Returns null when the font lacks embedded post names.
    /// Cached per font dictionary.
    /// </summary>
    private static Dictionary<int, string>? GetPostNameCodeToUnicode(PdfDictionary fontDict, PdfReader reader)
    {
        if (_postNameCache.TryGetValue(fontDict, out var cached)) return cached.Map;
        var entry = new PostNameMapEntry();
        try
        {
            var fd = reader.ResolveDict(fontDict.Get("FontDescriptor"));
            var ff2 = fd?.Get("FontFile2");
            var stream = ff2 is null ? null : reader.ResolveStream(ff2);
            var data = stream is not null ? reader.DecodeStream(stream) : null;
            if (data is not null)
            {
                var parser = new TrueTypeParser(data);
                parser.Parse();
                if (parser.GlyphNames.Count > 0 && parser.CMap.Count > 0)
                {
                    var map = new Dictionary<int, string>(parser.CMap.Count);
                    foreach (var kv in parser.CMap)
                    {
                        if (kv.Key > 0xFF) continue; // simple fonts use single-byte codes
                        if (parser.GlyphNames.TryGetValue(kv.Value, out var gname)
                            && ResolveGlyphName(gname) is { Length: > 0 } u)
                            map[kv.Key] = u;
                    }
                    if (map.Count > 0) entry.Map = map;
                }
            }
        }
        catch { entry.Map = null; }
        _postNameCache.AddOrUpdate(fontDict, entry);
        return entry.Map;
    }

    /// <summary>CidFontInfo for a Type0 font whose /Encoding is a predefined legacy
    /// national CMap (LegacyCodepage != 0); null for every other font. Cached per dict.</summary>
    private static CidFontInfo? GetLegacyCidInfo(PdfDictionary fontDict, PdfReader reader)
    {
        if (_legacyCidCache.TryGetValue(fontDict, out var cached)) return cached;
        CidFontInfo? info = null;
        try
        {
            var built = CidFontInfo.TryBuild(fontDict, reader)?.ForReadingText();
            if (built is { LegacyCodepage: not 0 }) info = built;
        }
        catch { info = null; }
        _legacyCidCache.Add(fontDict, info);
        return info;
    }

    /// <summary>
    /// Build a glyph-id → Unicode map for an Identity-encoded Type0 font that lacks a
    /// /ToUnicode CMap, by inverting a TrueType cmap (threading the CID→GID mapping when
    /// /CIDToGIDMap is a stream). The inversion source is the embedded program when present,
    /// otherwise the installed system face named by /BaseFont. Cached per font dictionary.
    /// </summary>
    private static Dictionary<int, int>? GetGidToUnicode(PdfDictionary fontDict, PdfReader reader)
    {
        if (_gidToUnicodeCache.TryGetValue(fontDict, out var cached))
            return cached.Count > 0 ? cached : null;

        var map = new Dictionary<int, int>();
        try
        {
            var descArr = reader.Resolve(fontDict.Get("DescendantFonts")) as PdfArray;
            var descendant = descArr is { Count: > 0 } ? reader.ResolveDict(descArr[0]) : null;
            var fd = descendant is null ? null : reader.ResolveDict(descendant.Get("FontDescriptor"));
            var ff2 = fd?.Get("FontFile2") ?? fd?.Get("FontFile3");
            var stream = ff2 is null ? null : reader.ResolveStream(ff2);
            byte[]? embedded = stream is not null ? reader.DecodeStream(stream) : null;
            var baseFont = fontDict.GetName("BaseFont");
            var parser = embedded is not null ? ParseTrueType(embedded) : null;
            // A NON-embedded Identity CID font draws with the glyph ids of the real face
            // it names, so the installed system font's cmap carries the same gid → Unicode
            // relation the producer used. Resolve it as the inversion source. So does an
            // embedded program with no cmap of its own (a CID-keyed CFF converted from a
            // TrueType face keeps that face's glyph ids as its CIDs) - but only when the
            // installed face IS the one named and its glyph ids are the font's. This runs too
            // when a /ToUnicode is present but unreadable: every code is then left to it.
            if (embedded is null && baseFont is not null && SystemFontResolver.Resolve(baseFont) is { } face)
                parser = ParseTrueType(face);
            else if (parser is not { CMap.Count: > 0 } && baseFont is not null && descendant is not null)
                parser = InstalledFaceWithTheseGlyphIds(baseFont, descendant, reader);
            if (parser is not null)
            {
                // parser.CMap is Unicode → glyph id; invert it. When several codepoints map
                // to the SAME glyph (e.g. a hyphen glyph reachable from both U+002D
                // hyphen-minus and U+00AD soft-hyphen), prefer the SMALLEST codepoint — the
                // canonical ASCII/base character — instead of letting iteration order decide.
                // EXCEPT Arabic: shaped fonts map a contextual glyph from both its base
                // letter and its presentation form(s), and font-engine extraction reports
                // the PRESENTATION FORM (Arabic FE-block first, then FB-block Farsi/ligature
                // forms, then the base letter) in font-engine extraction.
                var gidToUni = new Dictionary<int, int>(parser.CMap.Count);
                static int ArabicRank(int c) =>
                    c switch { >= 0xFE70 and <= 0xFEFF => 3, >= 0xFB50 and <= 0xFDFF => 2, >= 0x0600 and <= 0x06FF => 1, _ => 0 };
                foreach (var kv in parser.CMap)
                {
                    if (!gidToUni.TryGetValue(kv.Value, out var existing))
                    {
                        gidToUni[kv.Value] = kv.Key;
                        continue;
                    }
                    var ra = ArabicRank(existing);
                    var rb = ArabicRank(kv.Key);
                    if (rb > ra || (rb == ra && kv.Key < existing))
                        gidToUni[kv.Value] = kv.Key;
                }

                // CIDToGIDMap: Identity (default) means CID == GID, so the 2-byte code is
                // already the glyph id. A stream maps CID → GID as packed big-endian uint16s.
                var c2g = descendant!.Get("CIDToGIDMap");
                var c2gStream = c2g is not null ? reader.ResolveStream(c2g) : null;
                if (c2gStream is not null)
                {
                    var cg = reader.DecodeStream(c2gStream);
                    for (int cid = 0; cid * 2 + 1 < cg.Length; cid++)
                    {
                        int gid = (cg[cid * 2] << 8) | cg[cid * 2 + 1];
                        if (gid != 0 && gidToUni.TryGetValue(gid, out var u)) map[cid] = u;
                    }
                }
                else
                {
                    foreach (var kv in gidToUni) map[kv.Key] = kv.Value;
                }
            }
            // No character map anywhere: the standard order of a face's first glyphs, where the widths bear it out.
            else if (descendant is not null) AddStandardOrderCids(descendant, reader, map);
        }
        catch { /* best-effort: leave the map empty so the caller falls back */ }

        _gidToUnicodeCache.AddOrUpdate(fontDict, map);
        return map.Count > 0 ? map : null;
    }

    /// <summary>A TrueType program parsed, or null when the data is no TrueType (a CFF program).</summary>
    private static TrueTypeParser? ParseTrueType(byte[] data)
    {
        try
        {
            var parser = new TrueTypeParser(data);
            parser.Parse();
            return parser;
        }
        catch { return null; }
    }

    /// <summary>The installed face whose PostScript name is the one <paramref name="baseFont"/>
    /// names (subset prefix and encoding suffix aside) and whose glyph ids provably are the
    /// font's CIDs: the advances it gives those glyphs are the font's /W widths. A subset
    /// renumbered from the face (its glyph 5 may be any glyph of the face), a face known only
    /// through a stand-in, a font with no /W to compare or a /CIDToGIDMap stream gets none.</summary>
    private static TrueTypeParser? InstalledFaceWithTheseGlyphIds(string baseFont, PdfDictionary descendant, PdfReader reader)
    {
        if (descendant.Get("CIDToGIDMap") is { } cidToGid && reader.Resolve(cidToGid) is not PdfName) return null;
        var name = SystemFontResolver.NormalizeBaseFontName(baseFont);
        if (SystemFontResolver.Resolve(baseFont) is not { } face || ParseTrueType(face) is not { } parser
            || !string.Equals(parser.PostScriptName, name, StringComparison.Ordinal))
            return null;
        var compared = 0;
        foreach (var (cid, width) in TrueTypeAdvances.CidWidths(reader.Resolve(descendant.Get("W")) as PdfArray, reader))
        {
            if (compared == MaxWidthComparisons) break;
            if (cid >= parser.GlyphWidths.Length
                || Math.Abs(parser.GlyphWidths[cid] * GlyphSpaceUnits / parser.UnitsPerEm - width) > WidthRounding)
                return null;
            compared++;
        }
        return compared >= MinWidthComparisons ? parser : null;
    }

    // Widths compared before an installed face counts as the font's own (a handful could match by
    // chance; every width of a large font need not be read), the rounding a producer writes them
    // with, and the 1000-unit glyph space /W is written in.
    private const int MinWidthComparisons = 4;
    private const int MaxWidthComparisons = 256;
    private const double WidthRounding = 1.0;
    private const double GlyphSpaceUnits = 1000.0;

    /// <summary>Arabic lam-alef is drawn by ONE glyph, and a CMap spells its
    /// destination out as the two letters it stands for (&lt;03F7&gt; →
    /// &lt;06440623&gt;). Taken literally that turns one glyph into two characters,
    /// and the visual-to-logical reorder then splits the pair and emits the alef
    /// ahead of the lam. Fold such a destination back to the single Presentation
    /// Forms-B ligature so one glyph stays one character (measured:
    /// the isolated form, never the final one).</summary>
    private static void FoldLamAlefLigatures(Dictionary<int, string> map)
    {
        List<int>? codes = null;
        foreach (var (code, dest) in map)
            if (dest.Length == 2 && dest[0] == ArabicLam && LamAlefLigature(dest[1]) != '\0')
                (codes ??= []).Add(code);
        if (codes is null) return;
        foreach (var code in codes)
            map[code] = LamAlefLigature(map[code][1]).ToString();
    }

    /// <summary>U+0644 ARABIC LETTER LAM.</summary>
    private const char ArabicLam = 'ل';

    /// <summary>The isolated lam-alef ligature standing for lam plus this alef
    /// variant, or NUL when the character is not an alef.</summary>
    private static char LamAlefLigature(char alef) => alef switch
    {
        'آ' => 'ﻵ', // alef with madda above
        'أ' => 'ﻷ', // alef with hamza above
        'إ' => 'ﻹ', // alef with hamza below
        'ا' => 'ﻻ', // plain alef
        _ => '\0',
    };

    /// <summary>A single glyph mapped (via ToUnicode or a marked-content
    /// /ActualText) to a TWO-letter ligature decomposition surfaces as the
    /// ligature codepoint — a "fi"-mapped glyph and an ActualText("fi") span both
    /// surface as U+FB01. A THREE-letter decomposition
    /// stays as its letters (e.g. "Effizent" stays searchable, not
    /// E+U+FB03+zent).</summary>
    private static string CollapseTwoCharLigature(string result) => result switch
    {
        "fi" => "ﬁ",
        "fl" => "ﬂ",
        "ff" => "ﬀ",
        _ => result,
    };

    /// <summary>
    /// Decode a PDF text string (handles BOM for UTF-16BE, otherwise Latin1).
    /// </summary>
    internal static string DecodeTextString(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        return Compat.Latin1.GetString(bytes);
    }
}
