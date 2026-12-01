using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

/// <summary>
/// Resolves Standard 14 and common PDF font names to system TrueType font files.
/// Cross-platform: searches macOS, Linux, and Windows font directories.
/// </summary>
internal static partial class SystemFontResolver
{
    private static readonly Dictionary<string, byte[]?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object _lock = new();

    /// <summary>The face text is drawn in when its own is out of reach with the host's fonts cut off.</summary>
    private const string SubstituteWithoutHostFonts = "Helvetica";

    // The font programs the name cache holds, counted once each however many names lead to
    // one, and the files read from disk, one copy a path. Both are let go whole once they
    // hold more than their bound: a process that meets hundreds of faces over its life -
    // a server converting other people's documents - kept every one of them for good.
    private const long MaxResolvedBytes = 96L << 20;
    private const long MaxFileBytes = 64L << 20;
    private static readonly Dictionary<(int Length, ulong Hash), byte[]> _programsByContent = new();
    private static long _resolvedBytes;
    private static readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private static long _fileBytes;

    /// <summary>The bytes of a font file, read once a path (see the bounds above).</summary>
    internal static byte[] ReadFontFile(string path)
    {
        lock (_lock)
        {
            if (_files.TryGetValue(path, out var known)) return known;
        }
        var data = File.ReadAllBytes(path);
        lock (_lock)
        {
            if (_files.TryGetValue(path, out var raced)) return raced;
            if (_fileBytes + data.Length > MaxFileBytes) { _files.Clear(); _fileBytes = 0; }
            _files[path] = data;
            _fileBytes += data.Length;
        }
        return data;
    }

    /// <summary>Takes a resolved name into the cache and answers the program to hand out for
    /// it: the copy already held when another name led to the same program (a face cut out of
    /// a collection is a fresh array every time it is cut), so every name shares one.</summary>
    private static byte[]? Remember(string name, byte[]? data)
    {
        if (data is not null)
        {
            var key = (data.Length, SampledHash(data));
            if (_programsByContent.TryGetValue(key, out var same) && same.AsSpan().SequenceEqual(data)) data = same;
            else
            {
                if (_resolvedBytes + data.Length > MaxResolvedBytes)
                {
                    _cache.Clear();
                    _programsByContent.Clear();
                    _resolvedBytes = 0;
                }
                _programsByContent[key] = data;
                _resolvedBytes += data.Length;
            }
        }
        _cache[name] = data;
        return data;
    }

    // Every so many bytes of a program go into the hash that finds its twin.
    private const int HashStride = 251;
    private const ulong FnvOffset = 14695981039346656037;
    private const ulong FnvPrime = 1099511628211;

    private static ulong SampledHash(byte[] data)
    {
        var hash = FnvOffset;
        for (var i = 0; i < data.Length; i += HashStride) hash = (hash ^ data[i]) * FnvPrime;
        return hash;
    }

    /// <summary>
    /// Try to load TrueType font data for a PDF base font name.
    /// Returns null if the font cannot be found on the system.
    /// </summary>
    public static byte[]? Resolve(string baseFontName)
    {
        baseFontName = NormalizeBaseFontName(baseFontName);
        // No horizontal scaling needed when the correct narrow font is available

        // With the system source taken out of the repository's sources the host's fonts
        // are out of reach here as they are for FindFont: a face comes from a source that
        // is still registered, else the text is drawn in the stand-in of the Standard-14
        // sans, which keeps resolving as the Standard-14 names do there.
        if (!FontRepository.HostFontsRegistered && !Standard14Fonts.IsCoreName(baseFontName))
            return FontRepository.FindSourceFaceProgram(baseFontName, includeInstalled: true) ?? Resolve(SubstituteWithoutHostFonts);

        lock (_lock)
        {
            if (_cache.TryGetValue(baseFontName, out var cached))
                return cached;
        }

        var data = FindFont(baseFontName);
        // A hyphen that is part of the family ("MS-UIGothic" for MS UI Gothic) rather than
        // the family-style separator: the name read without it.
        if (data is null && baseFontName.Contains('-'))
            data = FindFont(baseFontName.Replace("-", ""));

        lock (_lock)
        {
            return Remember(baseFontName, data);
        }
    }

    /// <summary>
    /// Choose a Standard-14 substitute face for a simple font that has no embedded program
    /// and whose /BaseFont name matched no installed family (obfuscated names, a
    /// Multiple-Master Type1, etc.). The family comes from the FontDescriptor: serif → Times,
    /// monospace → Courier, otherwise Helvetica; bold/italic from the flags, the name and the
    /// italic angle. The FixedPitch flag is frequently set incorrectly, so it is only honoured
    /// when the /Widths array confirms near-uniform advances. Returns null if nothing resolves.
    /// </summary>
    internal static (byte[]? result, double horizontalScale) ResolveDescriptorSubstitute(PdfDictionary fontDict, PdfDictionary descriptor, PdfReader reader)
    {
        double horizontalScale = default;
        horizontalScale = 1.0;
        long flags = descriptor.GetInt("Flags");
        var name = fontDict.GetName("BaseFont") ?? descriptor.GetName("FontName") ?? string.Empty;

        // Only substitute non-symbolic (Latin-text) fonts: a symbolic font's codes map to
        // custom pictographs, so a Helvetica/Times substitute would draw wrong glyphs. Such
        // fonts keep their previous behaviour (render nothing) rather than render garbage.
        bool symbolic = (flags & 0x4) != 0 && (flags & 0x20) == 0;
        if (symbolic) return (null, horizontalScale);

        bool serif = (flags & 0x2) != 0;
        bool italic = (flags & 0x40) != 0
            || System.Math.Abs(AsDouble(reader.Resolve(descriptor.Get("ItalicAngle")))) > 0.01
            || name.Contains("Italic", System.StringComparison.OrdinalIgnoreCase)
            || name.Contains("Oblique", System.StringComparison.OrdinalIgnoreCase);
        // Standard StemV: regular ≈ 80–110, bold ≈ 140+. Use a midpoint threshold plus the
        // name to pick the weight (the descriptor's ForceBold flag is unreliable in the wild).
        bool bold = name.Contains("Bold", System.StringComparison.OrdinalIgnoreCase)
            || descriptor.GetInt("StemV") >= 120;
        bool mono = (flags & 0x1) != 0 && WidthsAreUniform(fontDict, reader);

        string family = "Helvetica";
        if (mono) family = "Courier";
        else if (serif) family = "Times";
        string style = (bold, italic) switch
        {
            (true, true) => "-BoldItalic",
            (true, false) => "-Bold",
            (false, true) => "-Italic",
            _ => string.Empty,
        };
        return (Resolve(family + style), horizontalScale);
    }

    private static double AsDouble(PdfObject? obj) => obj switch
    {
        PdfInteger i => i.Value,
        PdfReal r => r.Value,
        _ => 0.0,
    };

    /// <summary>True when a simple font's /Widths advances are (mostly) uniform — the
    /// hallmark of a monospace font. Zero/absent widths are ignored.</summary>
    private static bool WidthsAreUniform(PdfDictionary fontDict, PdfReader reader)
    {
        if (reader.Resolve(fontDict.Get("Widths")) is not PdfArray widths) return false;
        double? first = null;
        int sampled = 0;
        foreach (var item in widths)
        {
            var w = AsDouble(item);
            if (w <= 0) continue;
            first ??= w;
            if (System.Math.Abs(w - first.Value) > 1.0) return false; // a clearly different advance
            if (++sampled >= 8) break;
        }
        return sampled >= 2;
    }

    /// <summary>
    /// Clean a PDF /BaseFont name into a plain family-and-style string suitable for
    /// looking up a host font. Handles several embedding conventions seen in the wild:
    ///   * "ABCDEF+Family" — six-letter subset prefix (PDF 32000 §9.6.4)
    ///   * "*Family" — leading asterisk marking a modified/subsetted copy
    ///   * "Family-12345" — trailing numeric subset id
    ///   * "Family-Identity-H" / "-Identity-V" / "-UCS2" — CID-encoding suffix that
    ///     isn't part of the font family name
    /// </summary>
    internal static string NormalizeBaseFontName(string name)
    {
        // 6-letter subset prefix: "ABCDEF+Helvetica"
        var plus = name.IndexOf('+');
        if (plus >= 0 && plus <= 6)
            name = name[(plus + 1)..];

        // Asterisk prefix: "*Comic Sans MS-Bold-27586-Identity-H"
        while (name.Length > 0 && name[0] == '*')
            name = name[1..];

        // CID encoding suffix — cid fonts tack on the encoding for identification
        var suffix = new[] { "-Identity-H", "-Identity-V", "-UCS2", "-UniJIS-UTF16-H" }
            .FirstOrDefault(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (suffix is not null)
            name = name[..^suffix.Length];

        // Trailing "-<digits>" is typically a subset ID (e.g. "-27586"); strip it.
        var dash = name.LastIndexOf('-');
        if (dash > 0 && dash < name.Length - 1)
        {
            var tail = name.AsSpan(dash + 1);
            var allDigits = true;
            foreach (var c in tail) { if (c < '0' || c > '9') { allDigits = false; break; } }
            if (allDigits) name = name[..dash];
        }

        return name;
    }

    private static byte[]? FindFont(string name)
    {
        // Map PDF Standard 14 names to common system font names/files
        var (fileName, familyName, isBold, isItalic) = MapFontName(name);

        var dirs = FontDirectories().SelectMany(WithSubdirectories).Where(Directory.Exists).ToList();

        // Try exact file name match
        if (fileName is not null)
            foreach (var dir in dirs)
                if (FindCandidateInDir(dir, fileName) is { } mapped)
                    return LoadFont(mapped, familyName, isBold, isItalic);

        // Try common variations, best candidate first in whichever directory holds it: a stand-in
        // must not win because its directory is searched earlier. Arial Narrow installed for the
        // user lives in the per-user font directory, and Arial - its last-resort stand-in - in
        // the system one, which is searched first; the reference drew the user's Arial Narrow.
        foreach (var candidate in GetCandidateFiles(familyName, isBold, isItalic))
            foreach (var dir in dirs)
                if (FindCandidateInDir(dir, candidate) is { } path)
                    return LoadFont(path, familyName, isBold, isItalic);

        return null;
    }

    /// <summary>A candidate file in <paramref name="dir"/>, matched exactly and then
    /// case-insensitively. Windows resolved every candidate case-blind for free (NTFS),
    /// so names like "SegoeUI.ttf" found segoeui.ttf there and returned NULL on a
    /// case-sensitive file system - probed: "SegoeUI-Bold" resolved the regular Segoe
    /// face on Windows and nothing on Linux, with the same font files installed. The
    /// sibling FindFontFile has carried this exact retry all along.</summary>
    private static string? FindCandidateInDir(string dir, string fileName)
    {
        if (!CanNameAFile(fileName)) return null;
        var path = Path.Combine(dir, fileName);
        if (File.Exists(path)) return path;
        if (Compat.IsWindows()) return null; // NTFS already matched case-blind
        string[] entries;
        try { entries = Directory.GetFiles(dir); }
        catch { return null; }
        return entries.FirstOrDefault(e => string.Equals(Path.GetFileName(e), fileName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether <paramref name="fileName"/> could name a file on this platform at
    /// all. Every candidate here is built from a font name the DOCUMENT chose, so it can
    /// carry a character no file name may hold. The two runtimes disagree about what
    /// happens next: .NET Framework's <see cref="Path.Combine(string, string)"/> throws
    /// ArgumentException ("Illegal characters in path"), while .NET Core builds the
    /// impossible path and lets <see cref="File.Exists(string)"/> answer false - so the
    /// same PDF converted on one target and died inside the font lookup on the other.
    /// Answering it here makes both say the only sensible thing: no such file.</summary>
    private static bool CanNameAFile(string fileName) =>
        fileName.IndexOfAny(InvalidFileNameChars) < 0;

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    /// <summary>The face that stands in for a font with no embedded program, as a web page names it:
    /// the standard families under the names of the installed faces metrically matching them, any
    /// other under its own family, with the weight and slant read from the name.</summary>
    internal static (string Family, bool Bold, bool Italic) SubstituteFaceName(string baseFont)
    {
        var (_, family, bold, italic) = MapFontName(NormalizeBaseFontName(baseFont));
        var webFamily = family switch
        {
            "Helvetica" => "Arial",
            "Times" => "Times New Roman",
            "Courier" => "Courier New",
            _ => family,
        };
        return (webFamily, bold, italic);
    }

    internal static (string? fileName, string familyName, bool isBold, bool isItalic) MapFontName(string name)
    {
        // Detect style from suffix
        var lower = name.ToLowerInvariant();
        var bold = lower.Contains("bold");
        var italic = lower.Contains("italic") || lower.Contains("oblique");
        // Oblique is a style only the standard faces are named with. Anywhere else the reference
        // finds no style in it at all: Verdana-Oblique, Verdana-BoldOblique, Arial-BoldOblique,
        // Tahoma-BoldOblique and a form's Helvetica-Narrow-BoldOblique all print upright and
        // regular, where -Bold, -Italic and -BoldItalic keep their styles.
        if (lower.Contains("oblique") && !Standard14Fonts.IsStandard14(name))
        {
            bold = false;
            italic = false;
        }

        // Extract base family by removing style suffixes and common noise
        var family = name;
        foreach (var suffix in new[] { "-BoldOblique", "-BoldItalic", "-Bold", "-Oblique",
            "-Italic", "-Roman", "-Narrow", ",Bold", ",Italic", "MT", "PS", "PSMat" })
        {
            family = family.Replace(suffix, "", StringComparison.OrdinalIgnoreCase);
        }
        // …including the space-joined and bare TRAILING spellings a WinAnsi
        // resource writes ("Tahoma Bold", "TahomaBold") — anchored at the end
        // so a family whose real name merely contains the word survives.
        family = SafeRegex.Replace(family,
            @"[ ]?(Bold|Italic|Oblique)+$", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        // Strip trailing hyphens/commas
        family = family.TrimEnd('-', ',', ' ');

        // Detect narrow/condensed variants
        var isNarrow = lower.Contains("narrow") || lower.Contains("condensed");

        // Map known PDF families to system font files
        string? fileName = null;
        // ArialBlack must be checked before the generic Arial branch — otherwise
        // "Arial-Black" (heavy weight) gets aliased to plain Arial.
        if (family.Equals("ArialBlack", StringComparison.OrdinalIgnoreCase) ||
            family.StartsWith("Arial-Black", StringComparison.OrdinalIgnoreCase) ||
            family.StartsWith("Arial Black", StringComparison.OrdinalIgnoreCase))
        {
            family = "Arial Black";
        }
        else if (StandardFamily(family, isNarrow) is { } standard)
        {
            (fileName, family) = standard;
        }
        else if (family.Equals("Symbol", StringComparison.OrdinalIgnoreCase))
        {
            return ("Symbol.ttf", "Symbol", false, false);
        }
        else if (family.Equals("ZapfDingbats", StringComparison.OrdinalIgnoreCase))
        {
            return ("ZapfDingbats.ttf", "ZapfDingbats", false, false);
        }
        else if (family.Replace(" ", "").Equals(MicrosoftSansSerifFamily, StringComparison.OrdinalIgnoreCase)
                 && FindFontFile(MicrosoftSansSerifFile) is not null)
        {
            // Where the host has it, Microsoft Sans Serif is its own single face for every style:
            // the reference printed a title in "Microsoft Sans Serif,Bold" in micross.ttf's regular
            // outlines, not in a bold stand-in. Without the file the family is aliased below.
            return (MicrosoftSansSerifFile, "Microsoft Sans Serif", false, false);
        }
        else
        {
            (fileName, family) = AliasVendorFamily(name, family, fileName);
        }

        return (fileName, family, bold, italic);
    }

    /// <summary>The family name of Windows' Microsoft Sans Serif, spaces removed.</summary>
    private const string MicrosoftSansSerifFamily = "MicrosoftSansSerif";

    /// <summary>Microsoft Sans Serif's one font file: the family ships in a regular face only.</summary>
    private const string MicrosoftSansSerifFile = "micross.ttf";

    private static IEnumerable<string> GetCandidateFiles(string family, bool bold, bool italic)
    {
        var style = (bold, italic) switch
        {
            (true, true) => "Bold Italic",
            (true, false) => "Bold",
            (false, true) => "Italic",
            _ => "",
        };

        // TrueType Collections. Like the bare family file below, a collection must NOT
        // preempt the styled candidates when a style was requested: a collection holds
        // whichever faces the vendor chose to bundle, and ExtractFromTtc falls back to
        // the FIRST face when the requested style isn't among them. Windows ships
        // cambria.ttc with Cambria and Cambria Math only — Bold lives in its own
        // cambriab.ttf — so an early cambria.ttc silently answered "Cambria Bold" with
        // the regular face, measuring ~3% narrow on every bold Cambria run.
        if (style.Length == 0)
            yield return $"{family}.ttc";

        // Individual TTF files
        if (style.Length > 0)
        {
            yield return $"{family} {style}.ttf";
            yield return $"{family}-{style.Replace(" ", "")}.ttf";
            yield return $"{family}{style.Replace(" ", "")}.ttf";
        }
        else
        {
            // Without a requested style the bare family file is the right match; try it
            // early. When a style IS requested the bare file (often the regular face) must
            // NOT preempt the styled short-name candidates below — on case-insensitive
            // filesystems "Times.ttf" resolves to the regular times.ttf and would mask
            // timesbd.ttf/timesi.ttf — so it is deferred to the end of this method.
            yield return $"{family}.ttf";
            yield return $"{family}.otf";
        }

        var winShort = WindowsShortFileName(family, bold, italic);
        if (winShort is not null) yield return winShort;

        foreach (var alias in StandardFamilyAliases(family, bold, italic, style)) yield return alias;

        foreach (var linux in LinuxEquivalents(family, bold, italic)) yield return linux;

        // Last-resort bare-family fallbacks (deferred from above when a style was
        // requested) so a regular face renders rather than nothing when no styled file
        // exists. The collection is tried here too: a collection that DOES carry the
        // requested style still answers correctly, it just no longer outranks a
        // dedicated styled file.
        if (style.Length > 0)
        {
            yield return $"{family}.ttc";
            yield return $"{family}.ttf";
            yield return $"{family}.otf";
        }
    }

    /// <summary>The file Windows ships for a well-known family and style: the names in
    /// C:\Windows\Fonts do not follow the family-name convention, so the generic
    /// candidates miss them. Null when the family is not one of the mapped ones.</summary>
    private static string? WindowsShortFileName(string family, bool bold, bool italic) =>
        (family, bold, italic) switch
        {
            // CJK system faces (collection files with non-family file names).
            ("MS Gothic", _, _) or ("MS-Gothic", _, _) or ("MSGothic", _, _) => "msgothic.ttc",
            // msgothic.ttc is a COLLECTION: MS Gothic, MS PGothic and MS UI Gothic ride
            // in one file, and only the first is fixed-width. A PDF that names the
            // PROPORTIONAL face had no mapping at all, so the resolve failed outright and
            // the caller substituted MS Gothic - measuring every Latin advance at the
            // fixed half-em and the ideographic space at 1.000 instead of 0.664.
            // ExtractFromTtc matches the exact face from the family name carried below.
            ("MS PGothic", _, _) or ("MS-PGothic", _, _) or ("MSPGothic", _, _) => "msgothic.ttc",
            ("MS UI Gothic", _, _) or ("MS-UI-Gothic", _, _) or ("MSUIGothic", _, _) => "msgothic.ttc",
            ("MS PMincho", _, _) or ("MS-PMincho", _, _) or ("MSPMincho", _, _) => "msmincho.ttc",
            ("MS Mincho", _, _) or ("MS-Mincho", _, _) or ("MSMincho", _, _) => "msmincho.ttc",
            ("Yu Gothic", _, _) or ("YuGothic", _, _) => "YuGothR.ttc",
            ("Meiryo", _, _) => "meiryo.ttc",
            ("SimSun", _, _) => "simsun.ttc",
            // NSimSun is the second face of the SimSun collection.
            ("NSimSun", _, _) or ("NSim Sun", _, _) => "simsun.ttc",
            ("SimHei", _, _) or ("Sim Hei", _, _) => "simhei.ttf",
            ("Microsoft YaHei", _, _) or ("MicrosoftYaHei", _, _) or ("Microsoft-YaHei", _, _) => "msyh.ttc",
            ("Malgun Gothic", _, _) => "malgun.ttf",
            // Symbol faces ship under clipped 8.3-era names.
            ("Wingdings", _, _) => "wingding.ttf",
            ("Webdings", _, _) => "webdings.ttf",
            ("Arial Narrow", false, false) => "ARIALN.TTF",
            ("Arial Narrow", true, false) => "ARIALNB.TTF",
            ("Arial Narrow", false, true) => "ARIALNI.TTF",
            ("Arial Narrow", true, true) => "ARIALNBI.TTF",
            ("Arial Black", _, _) => "ariblk.ttf",
            ("Trebuchet MS", false, false) => "trebuc.ttf",
            ("Trebuchet MS", true, false) => "trebucbd.ttf",
            ("Trebuchet MS", false, true) => "trebucit.ttf",
            ("Trebuchet MS", true, true) => "trebucbi.ttf",
            ("Tahoma", false, _) => "tahoma.ttf",
            ("Tahoma", true, _) => "tahomabd.ttf",
            ("Verdana", false, false) => "verdana.ttf",
            ("Verdana", true, false) => "verdanab.ttf",
            ("Verdana", false, true) => "verdanai.ttf",
            ("Verdana", true, true) => "verdanaz.ttf",
            ("Calibri", false, false) => "calibri.ttf",
            ("Calibri", true, false) => "calibrib.ttf",
            ("Calibri", false, true) => "calibrii.ttf",
            ("Calibri", true, true) => "calibriz.ttf",
            ("Palatino Linotype", false, false) or ("PalatinoLinotype", false, false) => "pala.ttf",
            ("Palatino Linotype", true, false) or ("PalatinoLinotype", true, false) => "palab.ttf",
            ("Palatino Linotype", false, true) or ("PalatinoLinotype", false, true) => "palai.ttf",
            ("Palatino Linotype", true, true) or ("PalatinoLinotype", true, true) => "palabi.ttf",
            ("Georgia", false, false) => "georgia.ttf",
            ("Georgia", true, false) => "georgiab.ttf",
            ("Georgia", false, true) => "georgiai.ttf",
            ("Georgia", true, true) => "georgiaz.ttf",
            ("Comic Sans MS", false, false) => "comic.ttf",
            ("Comic Sans MS", true, false) => "comicbd.ttf",
            ("Comic Sans MS", false, true) => "comici.ttf",
            ("Comic Sans MS", true, true) => "comicz.ttf",
            ("Cambria", false, false) => "cambria.ttc",
            ("Cambria", true, _) => "cambriab.ttf",
            ("Segoe UI Emoji", _, _) or ("SegoeUIEmoji", _, _) => "seguiemj.ttf",
            ("Segoe UI Symbol", _, _) or ("SegoeUISymbol", _, _) => "seguisym.ttf",
            ("Segoe UI Historic", _, _) or ("SegoeUIHistoric", _, _) => "seguihis.ttf",
            ("SimSun-ExtB", _, _) or ("SimSunExtB", _, _) or ("SimSun ExtB", _, _) => "simsunb.ttf",
            ("SimSun-ExtG", _, _) or ("SimSunExtG", _, _) or ("SimSun ExtG", _, _) => "SimsunExtG.ttf",
            ("Segoe UI", false, false) => "segoeui.ttf",
            ("Segoe UI", true, false) => "segoeuib.ttf",
            ("Segoe UI", false, true) => "segoeuii.ttf",
            ("Segoe UI", true, true) => "segoeuiz.ttf",
            _ => null,
        };

    /// <summary>The metric-compatible aliases of the standard families: Arial for
    /// Helvetica and Arial Narrow, Times New Roman for Times, Courier New for Courier,
    /// each in the requested style - and the Windows file names of those three families
    /// themselves.</summary>
    private static IEnumerable<string> StandardFamilyAliases(string family, bool bold, bool italic, string style)
    {
        // Arial Narrow is shipped in Office (ARIALN*.TTF) but not always in the
        // base Windows fonts directory. When ARIALN.TTF isn't there, fall back
        // to regular arial.ttf — the line spacing / hinting will be off (Arial
        // is wider than Arial Narrow) but at least the text renders. Without
        // this fallback PDFs that name /Helvetica-Narrow on machines without
        // Office produce blank pages (their `Tj` operators draw nothing because
        // the glyph parser is null).
        if (family is "Arial Narrow")
        {
            var arialStyle = (bold, italic) switch
            {
                (true, true) => "bi",
                (true, false) => "bd",
                (false, true) => "i",
                _ => "",
            };
            yield return $"arial{arialStyle}.ttf";
        }

        // On Windows there's no Helvetica.ttf — fall through to Arial which is
        // metric-compatible. Mirrors the family/Arial branch in MapFontName so a
        // /BaseFont /Helvetica request resolves to arial.ttf when Helvetica is absent;
        // Arial itself is installed there under these short names too.
        if (family is "Helvetica" or "Arial")
        {
            var arialStyle = (bold, italic) switch
            {
                (true, true) => "bi",
                (true, false) => "bd",
                (false, true) => "i",
                _ => "",
            };
            yield return $"arial{arialStyle}.ttf";
            yield return $"Arial{(arialStyle.Length > 0 ? " " + style : "")}.ttf";
        }
        // Times and Times New Roman both live in times*.ttf. The full name matched
        // nothing here and has no short-name mapping either, so a request for it skipped
        // the real face and fell through to whatever generic the host offered.
        else if (family is "Times" or "Times New Roman" or "TimesNewRoman")
        {
            var timesStyle = (bold, italic) switch
            {
                (true, true) => "bi",
                (true, false) => "bd",
                (false, true) => "i",
                _ => "",
            };
            yield return $"times{timesStyle}.ttf";
            yield return $"Times New Roman{(timesStyle.Length > 0 ? " " + style : "")}.ttf";
        }
        // Same for Courier → Courier New on Windows, and Courier New itself.
        else if (family is "Courier" or "Courier New")
        {
            var courierStyle = (bold, italic) switch
            {
                (true, true) => "bi",
                (true, false) => "bd",
                (false, true) => "i",
                _ => "",
            };
            yield return $"cour{courierStyle}.ttf";
            yield return $"Courier New{(courierStyle.Length > 0 ? " " + style : "")}.ttf";
        }
    }

    /// <summary>A configured font root plus every directory beneath it. Distributions nest
    /// their faces (ttf-mscorefonts-installer lands in /usr/share/fonts/truetype/msttcorefonts,
    /// a user drop is often one folder deep) and fontconfig recurses, so a flat scan of the
    /// roots alone reports fonts as missing that every other tool on the box can see.</summary>
    internal static IEnumerable<string> WithSubdirectories(string root)
    {
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            yield break;
        yield return root;
        string[] nested;
        try { nested = Directory.GetDirectories(root, "*", SearchOption.AllDirectories); }
        catch { yield break; }
        foreach (var dir in nested)
            yield return dir;
    }

    /// <summary>
    /// Where a font shipped under a known Windows FILE NAME actually lives on this box.
    /// Several fallback chains name their faces by file - simsun.ttc, times.ttf,
    /// segoeui.ttf - because that is how the Windows platform stores them, and they were
    /// read straight from a literal C:\Windows\Fonts path. Off Windows that path does not
    /// exist, so the chain resolved to nothing and the text it was meant to carry (CJK runs
    /// especially) was dropped from the document altogether - even on a machine where the
    /// very same face is installed where fontconfig can see it. Search the platform's own
    /// font directories for the file name instead, case-insensitively, since a face copied
    /// off Windows often lands as SIMSUN.TTC.
    /// </summary>
    internal static string? FindFontFile(string fileName)
    {
        if (string.IsNullOrEmpty(fileName) || !CanNameAFile(fileName)) return null;
        if (_fontFilePaths.TryGetValue(fileName, out var cached)) return cached;
        string? found = null;
        foreach (var root in FontDirectories())
        {
            foreach (var dir in WithSubdirectories(root))
            {
                var direct = Path.Combine(dir, fileName);
                if (File.Exists(direct)) { found = direct; break; }
                // Case-insensitive retry only when the exact name missed: on a
                // case-sensitive file system SIMSUN.TTC and simsun.ttc are different names.
                string[] entries;
                try { entries = Directory.GetFiles(dir); }
                catch { continue; }
                var e = entries.FirstOrDefault(e => string.Equals(Path.GetFileName(e), fileName, StringComparison.OrdinalIgnoreCase));
                if (e is not null)
                { found = e; }
                if (found is not null) break;
            }
            if (found is not null) break;
        }
        _fontFilePaths[fileName] = found;
        return found;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?>
        _fontFilePaths = new(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> FontDirectories()
    {
        // macOS
        yield return "/System/Library/Fonts";
        yield return "/System/Library/Fonts/Supplemental";
        yield return "/Library/Fonts";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 0)
            yield return Path.Combine(home, "Library/Fonts");

        // Linux. fontconfig honours both user locations - the XDG one is where fc-cache
        // and every current desktop put per-user fonts, and ~/.fonts is its long-lived
        // predecessor. Missing them made a font that `fc-match` resolves invisible here.
        var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrEmpty(xdgData))
            yield return Path.Combine(xdgData, "fonts");
        else if (home.Length > 0)
            yield return Path.Combine(home, ".local", "share", "fonts");
        if (home.Length > 0)
            yield return Path.Combine(home, ".fonts");
        yield return "/usr/share/fonts";
        yield return "/usr/share/fonts/truetype";
        yield return "/usr/share/fonts/truetype/liberation";
        yield return "/usr/share/fonts/truetype/dejavu";
        yield return "/usr/share/fonts/TTF";
        yield return "/usr/local/share/fonts";

        // Windows
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (winDir.Length > 0)
            yield return Path.Combine(winDir, "Fonts");
        // ★ …and the PER-USER font store. Since Windows 10 1803 a font installed by a
        // user without administrator rights ("Install for me only", which is what the
        // installer defaults to when it cannot elevate) goes to
        // %LOCALAPPDATA%\Microsoft\Windows\Fonts, not the machine directory above.
        // Looking only at the machine directory makes every such face invisible, so a
        // document naming it silently falls back to a substitute — or FindFont throws.
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (localApp.Length > 0)
            yield return Path.Combine(localApp, "Microsoft", "Windows", "Fonts");
    }

    /// <summary>
    /// Load a TrueType font from a file. Handles .ttc (TrueType Collection) files
    /// by extracting the font matching the desired style.
    /// </summary>
    private static byte[]? LoadFont(string path, string familyName, bool bold, bool italic)
    {
        try
        {
            var data = ReadFontFile(path);
            if (data.Length < 12) return null;

            // Check if it's a TTC (TrueType Collection)
            var tag = Encoding.ASCII.GetString(data, 0, 4);
            if (tag == "ttcf")
                return ExtractFromTtc(data, familyName, bold, italic);

            // Regular TTF/OTF — return as-is
            return data;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Extract a single font from a TrueType Collection (.ttc) file: the first face of the
    /// requested name and style, else the first of the name, else the first of the style,
    /// else the collection's first face.
    /// </summary>
    internal static byte[]? ExtractFromTtc(byte[] data, string familyName, bool bold, bool italic)
    {
        if (data.Length < 12) return null;
        var numFonts = ReadUInt32BE(data, 8);
        if (numFonts == 0 || 12 + numFonts * 4 > data.Length) return null;

        // Try each font in the collection. An exact face-NAME match wins over a
        // style match: collections such as YuGoth*.ttc pack faces that share a glyph
        // count but not a glyph order (Yu Gothic vs Yu Gothic UI), so a Type0/Identity
        // CID only renders correctly against the exact authoring face. Among the faces
        // of the name the style decides: every face of a one-family collection (macOS
        // Helvetica.ttc, Times.ttc) carries the family's name, and the first of them -
        // the regular face - answered every style.
        int namedAndStyledOffset = -1;
        int nameOffset = -1;
        int styleOffset = -1;
        int firstOffset = -1;
        var wantName = (familyName ?? string.Empty).Replace(" ", "");

        for (var i = 0; i < numFonts && namedAndStyledOffset < 0; i++)
        {
            var fontOffset = (int)ReadUInt32BE(data, 12 + i * 4);
            if (fontOffset + 12 > data.Length) continue;
            if (firstOffset < 0) firstOffset = fontOffset;

            var named = wantName.Length > 0 && TtcFaceNameMatches(data, fontOffset, wantName);
            var styled = MatchesTtcFont(data, fontOffset, bold, italic);
            if (named && styled) namedAndStyledOffset = fontOffset;
            if (named && nameOffset < 0) nameOffset = fontOffset;
            if (styled && styleOffset < 0) styleOffset = fontOffset;
        }

        int offset;
        if (namedAndStyledOffset >= 0) offset = namedAndStyledOffset;
        else if (nameOffset >= 0) offset = nameOffset;
        else offset = styleOffset >= 0 ? styleOffset : firstOffset;
        if (offset < 0) return null;

        // Return the full TTC data but with the offset information
        // The GlyphOutlineParser needs to read from this offset
        // Simplest approach: create a synthetic standalone TTF from the TTC offset
        return CreateStandaloneTtf(data, offset);
    }

    /// <summary>True when a TTC sub-font's name table carries a family (id 1), full
    /// (id 4) or PostScript (id 6) name that, with spaces removed, equals
    /// <paramref name="wantNoSpace"/> (case-insensitive).</summary>
    private static bool TtcFaceNameMatches(byte[] data, int fontOffset, string wantNoSpace)
    {
        if (fontOffset + 12 > data.Length) return false;
        var numTables = ReadUInt16BE(data, fontOffset + 4);
        var nameTableOff = -1;
        for (var i = 0; i < numTables; i++)
        {
            var entryOff = fontOffset + 12 + i * 16;
            if (entryOff + 16 > data.Length) break;
            if (Encoding.ASCII.GetString(data, entryOff, 4) == "name")
            {
                nameTableOff = (int)ReadUInt32BE(data, entryOff + 8);
                break;
            }
        }
        if (nameTableOff < 0 || nameTableOff + 6 > data.Length) return false;

        var count = ReadUInt16BE(data, nameTableOff + 2);
        var storage = nameTableOff + ReadUInt16BE(data, nameTableOff + 4);
        for (var r = 0; r < count; r++)
        {
            var rec = nameTableOff + 6 + r * 12;
            if (rec + 12 > data.Length) break;
            var platform = ReadUInt16BE(data, rec);
            var nameId = ReadUInt16BE(data, rec + 6);
            if (nameId != 1 && nameId != 4 && nameId != 6) continue;
            var len = ReadUInt16BE(data, rec + 8);
            var off = storage + ReadUInt16BE(data, rec + 10);
            if (len <= 0 || off + len > data.Length) continue;

            string s;
            if (platform == 3 || platform == 0) // Windows / Unicode: UTF-16BE
            {
                var sb = new StringBuilder(len / 2);
                for (var k = 0; k + 1 < len; k += 2)
                    sb.Append((char)((data[off + k] << 8) | data[off + k + 1]));
                s = sb.ToString();
            }
            else // Macintosh: single-byte
            {
                s = Encoding.ASCII.GetString(data, off, len);
            }
            if (s.Replace(" ", "").Equals(wantNoSpace, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Whether a collection face is of the requested style, as its head.macStyle or its
    /// OS/2 fsSelection says: macOS's own collections say it in macStyle alone - the bold Times
    /// face's fsSelection carries the regular bit only, and the Courier faces have no OS/2
    /// table at all.</summary>
    private static bool MatchesTtcFont(byte[] data, int fontOffset, bool wantBold, bool wantItalic)
    {
        if (fontOffset + 12 > data.Length) return false;
        var numTables = ReadUInt16BE(data, fontOffset + 4);

        bool isBold = false, isItalic = false, styleRead = false;
        for (var i = 0; i < numTables; i++)
        {
            var entryOff = fontOffset + 12 + i * 16;
            if (entryOff + 16 > data.Length) break;
            var tag = Encoding.ASCII.GetString(data, entryOff, 4);
            var tableOff = (int)ReadUInt32BE(data, entryOff + 8);

            if (tag == "head" && tableOff + MacStyleOffset + 2 <= data.Length)
            {
                var macStyle = ReadUInt16BE(data, tableOff + MacStyleOffset);
                isBold |= (macStyle & MacStyleBold) != 0;
                isItalic |= (macStyle & MacStyleItalic) != 0;
                styleRead = true;
            }
            else if (tag == "OS/2" && tableOff + FsSelectionOffset + 2 <= data.Length)
            {
                var fsSelection = ReadUInt16BE(data, tableOff + FsSelectionOffset);
                isBold |= (fsSelection & FsSelectionBold) != 0;
                isItalic |= (fsSelection & FsSelectionItalic) != 0;
                styleRead = true;
            }
        }
        return styleRead && isBold == wantBold && isItalic == wantItalic;
    }

    /// <summary>Where the head table keeps macStyle, and its bold and italic bits.</summary>
    private const int MacStyleOffset = 44;
    private const int MacStyleBold = 0x01;
    private const int MacStyleItalic = 0x02;

    /// <summary>Where the OS/2 table keeps fsSelection, and its bold and italic bits.</summary>
    private const int FsSelectionOffset = 62;
    private const int FsSelectionBold = 0x20;
    private const int FsSelectionItalic = 0x01;

    /// <summary>
    /// Create a standalone TTF from a font within a TTC.
    /// Copies the table directory and adjusts offsets so it reads as a regular TTF.
    /// </summary>
    private static byte[]? CreateStandaloneTtf(byte[] ttcData, int fontOffset)
    {
        if (fontOffset + 12 > ttcData.Length) return null;
        var numTables = ReadUInt16BE(ttcData, fontOffset + 4);

        // Calculate total size needed
        var headerSize = 12 + numTables * 16;
        var totalSize = headerSize;
        var tables = new List<(string tag, int origOffset, int length)>();

        for (var i = 0; i < numTables; i++)
        {
            var entryOff = fontOffset + 12 + i * 16;
            if (entryOff + 16 > ttcData.Length) break;
            var tag = Encoding.ASCII.GetString(ttcData, entryOff, 4);
            var offset = (int)ReadUInt32BE(ttcData, entryOff + 8);
            var length = (int)ReadUInt32BE(ttcData, entryOff + 12);
            tables.Add((tag, offset, length));
            totalSize += (length + 3) & ~3; // pad to 4 bytes
        }

        var result = new byte[totalSize];

        // Copy the font header (sfVersion, numTables, searchRange, entrySelector, rangeShift)
        Array.Copy(ttcData, fontOffset, result, 0, 12);

        // Write table directory with new offsets and copy table data
        var dataOffset = headerSize;
        for (var i = 0; i < tables.Count; i++)
        {
            var (_, origOffset, length) = tables[i];
            var entryOff = 12 + i * 16;

            // Copy tag and checksum from original entry
            var origEntry = fontOffset + 12 + i * 16;
            Array.Copy(ttcData, origEntry, result, entryOff, 8); // tag + checksum

            // Write new offset
            result[entryOff + 8] = (byte)(dataOffset >> 24);
            result[entryOff + 9] = (byte)(dataOffset >> 16);
            result[entryOff + 10] = (byte)(dataOffset >> 8);
            result[entryOff + 11] = (byte)(dataOffset);

            // Copy length
            Array.Copy(ttcData, origEntry + 12, result, entryOff + 12, 4);

            // Copy table data
            if (origOffset + length <= ttcData.Length)
                Array.Copy(ttcData, origOffset, result, dataOffset, length);

            dataOffset += (length + 3) & ~3;
        }

        return result;
    }

    private static uint ReadUInt32BE(byte[] data, int offset) =>
        ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) |
        ((uint)data[offset + 2] << 8) | data[offset + 3];

    private static int ReadUInt16BE(byte[] data, int offset) =>
        (data[offset] << 8) | data[offset + 1];
}
