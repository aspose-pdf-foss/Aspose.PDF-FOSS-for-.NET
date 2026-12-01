using System.Collections;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Forms;

public partial class Field
{
    /// <summary>Drop the cached DefaultAppearance so the next read re-parses the
    /// (possibly rewritten) /DA string. Used by facades that edit /DA directly.</summary>
    internal void ResetDefaultAppearanceCache() => _defaultAppearance = null;

    /// <summary>Build the DefaultAppearance from the field's stored /DA string
    /// (inherited through /Parent up to the AcroForm default). The FontName is the
    /// /DA RESOURCE name (e.g. "TiBI", "Helv") — callers resolve it against
    /// <see cref="Form.DefaultResources"/>. Falls back to Helvetica 12 when no /DA
    /// parses.</summary>
    private Aspose.Pdf.Annotations.DefaultAppearance ParseDefaultAppearance()
    {
        var da = FindInheritedDaString(_dict, 0);
        if (da is not null)
        {
            var m = SafeRegex.Match(da,
                @"/(\S+)\s+([\d.]+)\s+Tf");
            if (m.Success && double.TryParse(m.Groups[2].Value,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var size))
            {
                var color = System.Drawing.Color.Black;
                var cm = SafeRegex.Match(da,
                    @"([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+rg");
                // A component rounds to the nearest byte: truncating read 0.349 as 88, and every
                // rewrite of the /DA from the colour lost another step.
                static int Byte(string v) => Math.Max(0, Math.Min(255,
                    (int)Math.Round(double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) * 255)));
                if (cm.Success)
                    color = System.Drawing.Color.FromArgb(
                        Byte(cm.Groups[1].Value), Byte(cm.Groups[2].Value), Byte(cm.Groups[3].Value));
                // A "0 Tf" size means auto-size; keep the raw 0.
                return new Aspose.Pdf.Annotations.DefaultAppearance(m.Groups[1].Value, size, color);
            }
        }
        return new Aspose.Pdf.Annotations.DefaultAppearance();
    }

    /// <summary>The field's /DA, else the nearest parent's; null when neither has one.</summary>
    internal string? InheritedAppearanceString => FindInheritedDaString(_dict, 0);

    private string? FindInheritedDaString(PdfDictionary dict, int depth)
    {
        if (depth > 8) return null;
        if (_reader.Resolve(dict.Get("DA")) is PdfString ps)
            return Compat.Latin1.GetString(ps.Value);
        if (_reader.ResolveDict(dict.Get("Parent")) is { } parent)
            return FindInheritedDaString(parent, depth + 1);
        return null;
    }

    /// <summary>
    /// Generate a default <c>/AP /N</c> appearance stream for this field's widget
    /// so it renders without relying on a viewer's NeedAppearances pass. Overridden
    /// per field type; the base implementation is a no-op (fields with no visible
    /// representation, or types that build their appearance elsewhere).
    /// </summary>
    internal virtual void GenerateAppearance() { }

    /// <summary>Build an /AP dictionary (with /N) rendering this field's current value
    /// for an extra widget of the given size — used by multi-widget construction
    /// (<see cref="Form.AddFieldAppearance"/>). The base implementation returns null
    /// (no value appearance); value-bearing field types override it.</summary>
    internal virtual PdfDictionary? BuildWidgetApDict(double w, double h) => null;

    /// <summary>Format a coordinate for a content stream, invariant culture.</summary>
    private protected static string FmtNum(double v) =>
        v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Escape a string for use as a PDF literal-string operand.</summary>
    private protected static string EscapePdfText(string s) =>
        s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    /// <summary>Bind the widget to the rectangle the generator laid it out at:
    /// size the /Rect, (re)build the appearance for that size and list the widget
    /// on the page once.</summary>
    internal void PlaceGeneratorWidget(Page page, Rectangle rect)
    {
#pragma warning disable S3060 // the type test is the rule itself; moving it into the subclasses would scatter it
        if (this is TextBoxField tb) tb.ApplyGeneratorDefaultAppearance();
#pragma warning restore S3060
        Rect = rect;
        _dict.Remove("AP");
        GenerateAppearance();
        // A widget the flow carried on to a later page leaves the page it was added to: kept
        // there too, it drew on both pages and reported the first one as its page.
        if (_reader.ResolveDict(_dict.Get("P")) is { } previous && !ReferenceEquals(previous, page.Dict)
            && _reader.Resolve(previous.Get("Annots")) is PdfArray previousAnnots)
            for (var i = previousAnnots.Count - 1; i >= 0; i--)
                if (ReferenceEquals(_reader.Resolve(previousAnnots[i]), _dict)) previousAnnots.RemoveAt(i);
        _dict.Set("P", page.Dict);
        var annots = _reader.Resolve(page.Dict.Get("Annots")) as PdfArray;
        if (annots is null) { annots = new PdfArray(); page.Dict.Set("Annots", annots); }
        if (annots.Any(a => ReferenceEquals(_reader.Resolve(a), _dict))) return;
        annots.Add(_dict);
    }

    /// <summary>Bind the widget of a control laid out in a table cell to the page the cell
    /// landed on: a checkbox keeps the appearance its size already has, any other field
    /// is rebuilt for the rectangle.</summary>
    internal void PlaceCellWidget(Page page, Rectangle rect)
    {
#pragma warning disable S3060 // the type test is the rule itself; moving it into the subclasses would scatter it
        if (this is CheckboxField checkbox) checkbox.PlaceWidget(page, rect);
#pragma warning restore S3060
        else PlaceGeneratorWidget(page, rect);
    }

    /// <summary>Resolve the widget rectangle's width/height. Null when
    /// there is no usable (positive-area) rectangle.</summary>
    private protected (double w, double h)? TryWidgetSize()
    {
        if (Reader.Resolve(Dict.Get("Rect")) is not PdfArray rectArr || rectArr.Count < 4)
            return null;
        var r = Rectangle.FromPdfArray(rectArr, Reader);
        return r.Width > 0 && r.Height > 0 ? (r.Width, r.Height) : null;
    }

    /// <summary>Parse the field's <c>/DA</c> default-appearance string for a font
    /// resource name and size, defaulting to Helvetica 12. A size of 0 in /DA
    /// means auto-size — the caller decides what size to substitute.</summary>
    /// <summary>The font resource name the field's /DA selects (Helv when it names none).</summary>
    internal string DefaultAppearanceFontName => ParseDefaultAppearanceFont().fontName;

    private protected (string fontName, double fontSize) ParseDefaultAppearanceFont(double defaultSize = 12)
    {
        var fontName = "Helv";
        var fontSize = defaultSize;
        if (Reader.Resolve(Dict.Get("DA")) is not PdfString daStr) return (fontName, fontSize);
        var parts = daStr.ToText().Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i] != "Tf" || i < 2) continue;
            fontName = parts[i - 2].TrimStart('/');
            double.TryParse(parts[i - 1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var s);
            if (s > 0) fontSize = s;
        }
        return (fontName, fontSize);
    }

    /// <summary>Extract the fill-colour operator (g/rg/k) from a /DA string,
    /// or <paramref name="fallback"/> when none is present.</summary>
    private protected static string ExtractDaColor(string da, string fallback = "0 g")
    {
        if (string.IsNullOrEmpty(da)) return fallback;
        var p = da.Split(new[] { ' ', '\n', '\t', '\r' }, System.StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < p.Length; i++)
        {
            if (p[i] == "g" && i >= 1) return $"{p[i - 1]} g";
            if (p[i] == "rg" && i >= 3) return $"{p[i - 3]} {p[i - 2]} {p[i - 1]} rg";
            if (p[i] == "k" && i >= 4) return $"{p[i - 4]} {p[i - 3]} {p[i - 2]} {p[i - 1]} k";
        }
        return fallback;
    }

    /// <summary>Wrap a content string in a Form XObject appearance stream sized
    /// to the supplied bounding box.</summary>
    private protected static PdfStream MakeApXObject(string content, double w, double h,
        PdfDictionary? resources = null)
    {
        var stream = new PdfStream(new PdfDictionary(), Compat.Latin1.GetBytes(content));
        stream.Dict.Set("Type", new PdfName("XObject"));
        stream.Dict.Set("Subtype", new PdfName("Form"));
        var bbox = new PdfArray();
        bbox.Add(new PdfReal(0)); bbox.Add(new PdfReal(0));
        bbox.Add(new PdfReal(w)); bbox.Add(new PdfReal(h));
        stream.Dict.Set("BBox", bbox);
        stream.Dict.Set("Resources", (PdfObject?)resources ?? new PdfDictionary());
        return stream;
    }

    /// <summary>Build a <c>/Font</c> resource dictionary mapping the given resource
    /// name to a Standard-14 base font, so an appearance stream that references it
    /// renders text (the renderer resolves a font only from declared resources).
    /// The /DR aliases written by Acrobat ("Helv" / "HeBo" / "ZaDb" / "TiRo" / ...)
    /// are translated to their PostScript base-font names; an unknown alias falls
    /// back to Helvetica.</summary>
    private protected static PdfDictionary MakeStandardFontResources(string fontName)
    {
        var alias = string.IsNullOrEmpty(fontName) ? "Helv" : fontName;
        var font = new PdfDictionary();
        font.Set("Type", new PdfName("Font"));
        font.Set("Subtype", new PdfName("Type1"));
        font.Set("BaseFont", new PdfName(StandardBaseFont(alias)));
        var fonts = new PdfDictionary();
        fonts.Set(alias, font);
        var res = new PdfDictionary();
        res.Set("Font", fonts);
        return res;
    }

    /// <summary>The Acrobat /DR font aliases that name a Standard-14 face.</summary>
    private static readonly HashSet<string> StandardFontAliases = new(StringComparer.Ordinal)
    {
        "Helv", "HeBo", "HeOb", "HeBO", "TiRo", "TiBo", "TiIt", "TiBI",
        "Cour", "CoBo", "CoOb", "CoBO", "ZaDb", "Symb",
    };

    /// <summary>Build the <c>/Resources</c> dictionary for a regenerated text-field
    /// appearance so the <c>/{fontName} Tf</c> operator in the content stream
    /// resolves. Sibling fonts and non-font resources from
    /// <paramref name="existingRes"/> are carried over unchanged; when the
    /// <c>/DA</c> font name isn't already declared there, a Standard-14 entry under
    /// that name is synthesised. The AcroForm <c>/DR</c> face is deliberately not
    /// pulled in: a /DR font is often an embedded subset that only carries the
    /// field's original glyphs, so rendering a freshly-set value through it would
    /// drop characters the subset never included.</summary>
    private protected PdfDictionary BuildTextAppearanceResources(string fontName, PdfDictionary? existingRes,
        PdfDictionary? compositeFont = null)
    {
        var existingFonts = existingRes is null ? null : Reader.ResolveDict(existingRes.Get("Font"));

        var fonts = new PdfDictionary();
        if (existingFonts is not null)
            foreach (var key in existingFonts.Keys)
                fonts.Set(key, existingFonts.Get(key)!);

        if (compositeFont is not null)
            fonts.Set(fontName, compositeFont);
        else if (!fonts.ContainsKey(fontName))
            fonts.Set(fontName, MakeAppearanceFont(fontName));

        var res = new PdfDictionary();
        res.Set("Font", fonts);
        if (existingRes is not null)
            foreach (var key in existingRes.Keys.Where(key => key != "Font"))
                res.Set(key, existingRes.Get(key)!);
        return res;
    }

    /// <summary>Synthesise a <c>/Font</c> dictionary for an appearance resource.
    /// A known Acrobat alias (Helv, TiRo, ...) maps to its Standard-14 PostScript
    /// base font. Any other name that resolves to an installed face is kept verbatim
    /// as the <c>/BaseFont</c> so a <c>/DA</c> naming a real font (e.g. "Arial")
    /// round-trips that name; a name that resolves to nothing — typically a bare
    /// subset tag whose <c>/DA</c> font isn't a usable family — falls back to
    /// Helvetica so the value still renders instead of vanishing.</summary>
    internal static PdfDictionary MakeAppearanceFont(string fontName)
    {
        string baseFont;
        if (StandardFontAliases.Contains(fontName))
            baseFont = StandardBaseFont(fontName);
        else if (Aspose.Pdf.Text.SystemFontResolver.Resolve(fontName) is not null)
            baseFont = fontName;
        else
            baseFont = "Helvetica";
        var font = new PdfDictionary();
        font.Set("Type", new PdfName("Font"));
        font.Set("Subtype", new PdfName("Type1"));
        font.Set("BaseFont", new PdfName(baseFont));
        // Tag the encoding so the WinAnsi-encoded appearance text (see the appearance
        // content build) maps its 0x80-0x9F bytes to the right glyphs on both render and
        // text-extraction, rather than the font's default StandardEncoding.
        font.Set("Encoding", new PdfName("WinAnsiEncoding"));
        // A face that is NOT one of the Standard 14 has no metrics a consumer can look
        // up by name, so a bare dictionary leaves every reader guessing: the extractor
        // seats such a run ON its baseline for want of a descent, so the appearance
        // ships the face's real metrics instead (a Tahoma appearance carries /Ascent
        // 1000 /Descent -206). Describe it properly - /TrueType, its widths and a
        // descriptor - while leaving the program itself unembedded.
        if (!StandardFontAliases.Contains(fontName) && !IsStandardBaseFontName(baseFont)
            && Aspose.Pdf.Text.SystemFontResolver.Resolve(fontName) is { } face)
            DescribeSimpleTrueType(font, baseFont, face);
        else
            DescribeStandard14(font, baseFont);
        return font;
    }

    /// <summary>Attach the AFM descriptor of a Standard-14 face. One is shipped
    /// even though nothing is embedded - a Helvetica appearance carries /Ascent 718
    /// /Descent -207 and a Courier one 629 / -157 - and without it a consumer reading the
    /// appearance back has no descent to seat the run by.</summary>
    private static void DescribeStandard14(PdfDictionary font, string baseFont)
    {
        var ascent = Aspose.Pdf.Text.Standard14Fonts.GetAscent(baseFont);
        var descent = Aspose.Pdf.Text.Standard14Fonts.GetDescent(baseFont);
        var box = Aspose.Pdf.Text.Standard14Fonts.GetFontBBox(baseFont);
        if (ascent <= 0 || box is null) return;
        var bbox = new PdfArray();
        foreach (var v in box) bbox.Add(new PdfInteger(v));
        var fd = new PdfDictionary();
        fd.Set("Type", new PdfName("FontDescriptor"));
        fd.Set("FontName", new PdfName(baseFont));
        // Symbolic (bit 3) for the two pi faces, nonsymbolic otherwise.
        var symbolic = baseFont is "Symbol" or "ZapfDingbats";
        fd.Set("Flags", new PdfInteger(symbolic ? 4 : 32));
        fd.Set("FontBBox", bbox);
        fd.Set("ItalicAngle", new PdfInteger(0));
        fd.Set("Ascent", new PdfInteger(ascent));
        fd.Set("Descent", new PdfInteger(descent > 0 ? -descent : descent));
        fd.Set("CapHeight", new PdfInteger(ascent));
        fd.Set("StemV", new PdfInteger(80));
        font.Set("FontDescriptor", fd);
    }

    /// <summary>True for one of the fourteen CANONICAL Standard-14 PostScript names,
    /// whose metrics every consumer already knows and which have no file to describe.
    /// Deliberately NOT Standard14Fonts.IsStandard14, which also answers true for an
    /// ALIAS of a real installed family (Arial, Times New Roman): those do have a face
    /// behind them and it gets described.</summary>
    private static readonly HashSet<string> Standard14BaseNames = new(StringComparer.Ordinal)
    {
        "Helvetica", "Helvetica-Bold", "Helvetica-Oblique", "Helvetica-BoldOblique",
        "Times-Roman", "Times-Bold", "Times-Italic", "Times-BoldItalic",
        "Courier", "Courier-Bold", "Courier-Oblique", "Courier-BoldOblique",
        "Symbol", "ZapfDingbats",
    };

    private static bool IsStandardBaseFontName(string baseFont) =>
        Standard14BaseNames.Contains(baseFont);

    /// <summary>Turn a bare appearance font dictionary into a described (but still
    /// unembedded) simple TrueType font: /Widths over the WinAnsi range plus a
    /// /FontDescriptor carrying the face's own metrics. The ascent and descent are
    /// quantised the way a PDF writer quantises them - scaled to 1000 units and
    /// FLOORED per value, which is what the appearance emits.</summary>
    private static void DescribeSimpleTrueType(PdfDictionary font, string baseFont, byte[] face)
    {
        // The numbers come from the face alone, and the resolver hands the same program
        // for the same name: a form of many fields describes each face once, not per field.
        var metrics = DescribedFaces.GetValue(face, static f =>
        {
            try { return ReadSimpleFaceMetrics(f); }
            catch { return null; }
        });
        if (metrics is null) return; // a face that does not parse keeps the standard font dictionary

        var widths = new PdfArray();
        foreach (var w in metrics.Widths) widths.Add(new PdfInteger(w));
        var bbox = new PdfArray();
        foreach (var v in metrics.BBox) bbox.Add(new PdfInteger(v));

        var fd = new PdfDictionary();
        fd.Set("Type", new PdfName("FontDescriptor"));
        fd.Set("FontName", new PdfName(baseFont));
        fd.Set("Flags", new PdfInteger(metrics.Flags));
        fd.Set("FontBBox", bbox);
        fd.Set("ItalicAngle", new PdfInteger(0));
        fd.Set("Ascent", new PdfInteger(metrics.Ascent));
        fd.Set("Descent", new PdfInteger(metrics.Descent));
        fd.Set("CapHeight", new PdfInteger(metrics.CapHeight));
        fd.Set("StemV", new PdfInteger(metrics.StemV));

        font.Set("Subtype", new PdfName("TrueType"));
        font.Set("FirstChar", new PdfInteger(DescribedFirstChar));
        font.Set("LastChar", new PdfInteger(DescribedLastChar));
        font.Set("Widths", widths);
        font.Set("FontDescriptor", fd);
    }

    private const int DescribedFirstChar = 32;
    private const int DescribedLastChar = 255;

    /// <summary>What a described face's dictionary says about it: WinAnsi widths and the descriptor's metrics.</summary>
    private sealed record SimpleFaceMetrics(long[] Widths, long[] BBox, int Flags, long Ascent, long Descent, long CapHeight, int StemV);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], SimpleFaceMetrics?> DescribedFaces = new();

    /// <summary>The metrics of <paramref name="face"/>, or null when it has none to describe.</summary>
    private static SimpleFaceMetrics? ReadSimpleFaceMetrics(byte[] face)
    {
        var ttf = new Aspose.Pdf.Text.TrueTypeParser(face);
        ttf.Parse();
        if (ttf.UnitsPerEm <= 0 || ttf.GlyphWidths.Length == 0) return null;
        double scale = 1000.0 / ttf.UnitsPerEm;

        var widths = new long[DescribedLastChar - DescribedFirstChar + 1];
        for (var code = DescribedFirstChar; code <= DescribedLastChar; code++)
        {
            var ch = Aspose.Pdf.Text.Cp1252.GetString(new[] { (byte)code });
            var w = 0.0;
            if (ch.Length == 1 && ttf.CMap.TryGetValue(ch[0], out var gid)
                && gid > 0 && gid < ttf.GlyphWidths.Length)
                w = System.Math.Round(ttf.GlyphWidths[gid] * scale);
            widths[code - DescribedFirstChar] = (long)w;
        }

        var bbox = new long[ttf.BBox.Length];
        for (var i = 0; i < bbox.Length; i++) bbox[i] = (long)System.Math.Floor(ttf.BBox[i] * scale);

        // Nonsymbolic (bit 3); italic (bit 7) from the head macStyle.
        var flags = 32 | ((ttf.MacStyle & 2) != 0 ? 64 : 0);
        return new SimpleFaceMetrics(widths, bbox, flags,
            (long)System.Math.Floor(ttf.Ascent * scale),
            -(long)System.Math.Floor(System.Math.Abs(ttf.Descent) * scale),
            (long)System.Math.Floor((ttf.CapHeight > 0 ? ttf.CapHeight : ttf.Ascent) * scale),
            (ttf.MacStyle & 1) != 0 ? 160 : 80);
    }

    /// <summary>Resolve a /DA font name against the AcroForm /DR /Font dictionary.
    /// Referencing the actual /DR font (instead of synthesising a Type1 stand-in)
    /// keeps embedded composite faces working in regenerated appearances.</summary>
    private protected PdfDictionary? ResolveDrFontDict(string fontName)
    {
        var fontDict = ResolveDrFonts();
        return fontDict is null ? null : Reader.ResolveDict(fontDict.Get(fontName));
    }

    /// <summary>The AcroForm /DR /Font dictionary, or null when the form has none.</summary>
    private protected PdfDictionary? ResolveDrFonts()
    {
        try
        {
            var acro = Reader.ResolveDict(Reader.Catalog.Get("AcroForm"));
            var dr = acro is null ? null : Reader.ResolveDict(acro.Get("DR"));
            return dr is null ? null : Reader.ResolveDict(dr.Get("Font"));
        }
        catch { return null; }
    }

    /// <summary>The simple /DR font a regenerated appearance can reference as it stands, or null. A TrueType
    /// font carries its own metrics; a Type 1 font that embeds no program and is WinAnsi-encoded draws the
    /// Cp1252 appearance text as written, and names a face a viewer must find or substitute by its descriptor,
    /// which a synthesized Helvetica stand-in would hide. Standard-14 faces and aliases keep the synthesized
    /// dictionary, and so does an embedded Type 1 subset that may lack the value's glyphs.</summary>
    private protected PdfDictionary? SimpleDrFontAsWritten(string fontName)
    {
        var dr = ResolveDrFontDict(fontName);
        switch (dr?.GetName("Subtype"))
        {
            case "TrueType":
                return dr;
            case "Type1" when dr.GetName("Encoding") == "WinAnsiEncoding"
                              && !StandardFontAliases.Contains(fontName)
                              && dr.GetName("BaseFont") is { } baseFont && !IsStandardBaseFontName(baseFont)
                              && Reader.ResolveDict(dr.Get("FontDescriptor")) is { } fd
                              && !fd.ContainsKey("FontFile") && !fd.ContainsKey("FontFile3"):
                return dr;
            default:
                return null;
        }
    }

    /// <summary>For a composite (/Type0, Identity-H, CIDToGIDMap Identity) /DA font,
    /// load the embedded face's char→glyph cmap so a regenerated appearance can encode
    /// the value as 2-byte glyph ids. Null when the font isn't composite/embedded.</summary>
    private protected System.Collections.Generic.Dictionary<int, int>? LoadCompositeCmap(PdfDictionary? type0)
        => LoadCompositeParser(type0)?.CMap;

    private protected Aspose.Pdf.Text.TrueTypeParser? LoadCompositeParser(PdfDictionary? type0)
    {
        try
        {
            if (type0?.GetName("Subtype") != "Type0") return null;
            var desc = Reader.Resolve(type0.Get("DescendantFonts")) as PdfArray;
            var cid = desc is { Count: > 0 } ? Reader.ResolveDict(desc[0]) : null;
            var fd = cid is null ? null : Reader.ResolveDict(cid.Get("FontDescriptor"));
            var ff = fd is null ? null : Reader.ResolveStream(fd.Get("FontFile2"))
                ?? (Reader.ResolveStream(fd.Get("FontFile3")) is { } ff3 && ff3.Dict.GetName("Subtype") == "OpenType" ? ff3 : null);
            if (ff is null) return null;
            var ttf = Reader.DecodeStream(ff);
            var parser = new Aspose.Pdf.Text.TrueTypeParser(ttf);
            parser.Parse();
            return parser;
        }
        catch { return null; }
    }

    /// <summary>The /DR font adapted for use in a regenerated value appearance. A
    /// composite face is referenced through a shallow clone whose /BaseFont is the
    /// FAMILY name ("BitstreamCyberCJK") — the fill-time subset embeds
    /// under the family name, while the /DR default keeps the PostScript name.</summary>
    private protected PdfDictionary? AppearanceFontFromDr(string fontName)
    {
        var dr = ResolveDrFontDict(fontName);
        // Simple fonts keep the synthesized WinAnsi Type1 stand-in (the appearance
        // text is Cp1252-encoded); only a composite face must be carried verbatim.
        if (dr is null || dr.GetName("Subtype") != "Type0") return null;
        var family = LoadCompositeParser(dr)?.FamilyName;
        if (string.IsNullOrEmpty(family) || family == "Unknown") return dr;
        var clone = new PdfDictionary();
        foreach (var k in dr.Keys) clone.Set(k, dr.Get(k)!);
        clone.Set("BaseFont", new PdfName(family.Replace(" ", "")));
        return clone;
    }

    /// <summary>Map an Acrobat /DR alias to its Standard-14 PostScript base-font name.</summary>
    private protected static string StandardBaseFont(string alias) => alias switch
    {
        "Helv" => "Helvetica",
        "HeBo" => "Helvetica-Bold",
        "HeOb" => "Helvetica-Oblique",
        "HeBO" => "Helvetica-BoldOblique",
        "TiRo" => "Times-Roman",
        "TiBo" => "Times-Bold",
        "TiIt" => "Times-Italic",
        "TiBI" => "Times-BoldItalic",
        "Cour" => "Courier",
        "CoBo" => "Courier-Bold",
        "CoOb" => "Courier-Oblique",
        "CoBO" => "Courier-BoldOblique",
        "ZaDb" => "ZapfDingbats",
        "Symb" => "Symbol",
        _ => "Helvetica",
    };

    /// <summary>Coerce a resolved numeric PDF object (integer or real) to a double.</summary>
    private protected static double? AsNumber(PdfObject? obj) => obj switch
    {
        PdfReal r => r.Value,
        PdfInteger i => i.Value,
        _ => null,
    };

    /// <summary>Emit background-fill and/or border-stroke operators from the
    /// widget's <c>/MK</c> appearance-characteristics dictionary (<c>/BG</c>,
    /// <c>/BC</c>). Empty when neither colour is present.</summary>
    private protected string BuildMkBackgroundAndBorder(double w, double h)
    {
        var mk = Reader.ResolveDict(Dict.Get("MK"));
        if (mk is null) return string.Empty;
        var sb = new System.Text.StringBuilder();
        if (MkColorOperator(mk.Get("BG"), fill: true) is { } bg)
            sb.Append($"{bg} 0 0 {FmtNum(w)} {FmtNum(h)} re f ");
        // A border the /BS styles, widens or dashes is drawn as it asks; the plain one-point box stays as it was.
        if (MkColorOperator(mk.Get("BC"), fill: false) is { } bc)
            sb.Append(HasStyledBorder(Dict)
                ? BuildBsBorder(Dict, w, h, bc, Reader.Resolve(mk.Get("BG")) is PdfArray face && face.Count > 0 ? MkColor(face) : System.Drawing.Color.Gray)
                : $"{bc} 1 w 0.5 0.5 {FmtNum(w - 1)} {FmtNum(h - 1)} re S ");
        return sb.ToString();
    }

    private protected string? MkColorOperator(PdfObject? entry, bool fill)
    {
        if (Reader.Resolve(entry) is not PdfArray arr) return null;
        var vals = new System.Collections.Generic.List<double>();
        foreach (var it in arr)
            if (AsNumber(Reader.Resolve(it)) is { } d) vals.Add(d);
        if (vals.Count == 0) return null; // empty array = transparent / no paint
        var nums = string.Join(" ", vals.ConvertAll(FmtNum));
        return vals.Count switch
        {
            1 => $"{nums} {(fill ? "g" : "G")}",
            3 => $"{nums} {(fill ? "rg" : "RG")}",
            4 => $"{nums} {(fill ? "k" : "K")}",
            _ => null,
        };
    }

    /// <summary>Move the field's first widget rectangle to the supplied point (top-left corner).</summary>
    public void SetPosition(Aspose.Pdf.Point point)
    {
        if (point is null) return;
        var rect = Rect;
        if (rect is null) return;
        var width = rect.URX - rect.LLX;
        var height = rect.URY - rect.LLY;
        // The point is the widget's LOWER-LEFT corner, not its upper-left: a field
        // 72 high moved to (225, 355) reports /Rect [225 355 525 427] from the
        // reference, so the box grows UPWARD from the point.
        var newRect = new PdfArray();
        newRect.Add(new PdfReal(point.X));
        newRect.Add(new PdfReal(point.Y));
        newRect.Add(new PdfReal(point.X + width));
        newRect.Add(new PdfReal(point.Y + height));
        Dict.Set("Rect", newRect);
    }
}
