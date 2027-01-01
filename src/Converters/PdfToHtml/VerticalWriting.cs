using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    private const double GlyphUnitsPerEm = 1000.0;
    private const double DefaultVerticalOrigin = 880;       // DW2's default: the glyph origin sits 0.88 em below the pen
    private const double DefaultVerticalAdvance = -1000;    // and the pen moves one em down
    private const int VerticalMode = 1;
    private const int CidCodeBytes = 2;

    /// <summary>The metrics of a font that writes top to bottom (a composite font whose CMap is of
    /// writing mode 1): how far below the pen a glyph's origin lies and how far the pen moves after
    /// it, in ems.</summary>
    internal readonly record struct VerticalMetrics(double OriginEm, double AdvanceEm);

    /// <summary>The vertical metrics of a font dictionary, or null when it writes left to right:
    /// a Type0 font whose encoding is a predefined vertical CMap (a name ending in -V) or an
    /// embedded CMap of /WMode 1; the origin and advance come from the descendant's /DW2.</summary>
    internal static VerticalMetrics? VerticalWritingOf(PdfDictionary font, PdfReader reader)
    {
        if (font.GetName("Subtype") != "Type0") return null;
        var vertical = reader.Resolve(font.Get("Encoding")) switch
        {
            PdfName name => name.Value.EndsWith("-V", StringComparison.Ordinal),
            _ => reader.ResolveStream(font.Get("Encoding")) is { } cmap && cmap.Dict.GetInt("WMode") == VerticalMode,
        };
        if (!vertical) return null;
        var origin = DefaultVerticalOrigin;
        var advance = DefaultVerticalAdvance;
        if (reader.ResolveArray(font.Get("DescendantFonts")) is { Count: > 0 } descendants
            && reader.ResolveDict(descendants[0]) is { } descendant
            && reader.ResolveArray(descendant.Get("DW2")) is { Count: >= 2 } dw2)
        {
            origin = Number(reader.Resolve(dw2[0]), origin);
            advance = Number(reader.Resolve(dw2[1]), advance);
        }
        return new VerticalMetrics(origin / GlyphUnitsPerEm, advance / GlyphUnitsPerEm);

        static double Number(PdfObject? value, double fallback) => value switch
        {
            PdfInteger n => n.Value,
            PdfReal r => r.Value,
            _ => fallback,
        };
    }

    private static VerticalMetrics? VerticalFontOf(ContentRenderState ct) =>
        ct.currentFontKey is not null && ct.fonts.TryGetValue(ct.currentFontKey, out var font) ? font.Vertical : null;

    /// <summary>Show the strings of a font that writes top to bottom. Each glyph is set upright at
    /// its own place - its origin half its width left of the pen and the font's origin distance
    /// below it - and the pen moves down by the font's advance; a number of a show array moves it
    /// along the column too. Read as a horizontal run, a column came out as one line of glyphs
    /// piled on each other.</summary>
    private static void ShowVerticalText(ContentRenderState ct, VerticalMetrics metrics, IEnumerable<PdfObject> items)
    {
        ct.pendingTjNum = 0;
        var font = ct.fonts[ct.currentFontKey!];
        foreach (var item in items)
        {
            switch (item)
            {
                case PdfInteger kern:
                    ct.tm.Concat(1, 0, 0, 1, 0, -kern.Value / GlyphUnitsPerEm * ct.fontSize);
                    break;
                case PdfReal kern:
                    ct.tm.Concat(1, 0, 0, 1, 0, -kern.Value / GlyphUnitsPerEm * ct.fontSize);
                    break;
                case PdfString codes:
                    for (var i = 0; i + CidCodeBytes <= codes.Value.Length; i += CidCodeBytes)
                        ShowVerticalGlyph(ct, metrics, font, codes.Value[i], codes.Value[i + 1]);
                    break;
            }
        }
    }

    private static void ShowVerticalGlyph(ContentRenderState ct, VerticalMetrics metrics, HtmlFontRecord font, byte high, byte low)
    {
        var code = (high << 8) | low;
        var text = DecodeString(new PdfString(new[] { high, low }), ct.currentFontKey, ct.fonts);
        var widthEm = font.AdvanceOf?.Invoke(code) ?? 1.0;
        if (double.IsNaN(widthEm) || widthEm <= 0) widthEm = 1.0;
        var width = widthEm * ct.fontSize * ct.horizScale;
        if (!string.IsNullOrEmpty(text))
        {
            var dx = -width / 2;
            var dy = -metrics.OriginEm * ct.fontSize;
            ct.tm.Concat(1, 0, 0, 1, dx, dy);
            var pens = text.Length == 1 ? new List<(double pen, double glyph)> { (width, width) } : null;
            ShowRun(ct, ct.fonts, ct.sb, ct.pageHeight, ct.pageWidth, ct.saveTransparentTexts, ct.emCompensation, ct.textOnly,
                ct.styleReg, ct.classNamer, ct.linkTargets, ct.rotReg, ct.pageLLX, ct.yTopRef, ct.zCounter, ct.pageTurnedOver,
                text, width, width, pens, pens is null ? null : new List<int> { code });
            ct.tm.Concat(1, 0, 0, 1, -dx, -dy);
        }
        ct.tm.Concat(1, 0, 0, 1, 0, metrics.AdvanceEm * ct.fontSize + ct.charSpacing);
    }
}
