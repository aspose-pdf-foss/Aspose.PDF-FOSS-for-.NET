using System.Globalization;
using System.Xml;

namespace Aspose.Pdf.Forms.Xfa;

internal static partial class XfaRenderer
{
    /// <summary>The module a barcode is drawn with when it declares none (the form language's default).</summary>
    private const double DefaultBarcodeModule = 0.25 * Mm;
    private const double DefaultCode39Ratio = 3.0;
    // Code 39 sized to its field (the form language's reader does the same): the symbols the declared data length
    // needs, ten elements each, at least the encoded elements and one; a wide element counts its ratio and three in
    // ten are wide; the module is the width over those units, held between 0.191 and 1.25 mm.
    private const int Code39ElementsPerSymbol = 10, Code39FrameSymbols = 2;
    private const double Code39WideShare = 0.3, Code39NarrowShare = 0.7, Code39MinModule = 0.191 * Mm, Code39MaxModule = 1.25 * Mm;
    // With its text shown, a Code 39 keeps 64% of the field for the bars; the text band takes the rest, its glyphs
    // 67% of the band and the third below them a margin.
    private const double Code39BarsShare = 0.64, Code39TextFontShare = 0.67, Code39TextMarginShare = 0.33;
    private const string Code128TypePrefix = "code128";
    /// <summary>The most of a barcode field's height its readable text line may take.</summary>
    private const double BarcodeTextShare = 0.3;
    private const double BarcodeTextLineEm = 1.15;

    /// <summary>Paints a barcode field as its bars: Code 128 in the set its type names, Code 39, or EAN-13, EAN-8 or UPC-A.
    /// The symbol starts at the field's left edge with the module the barcode declares, narrowed
    /// when the field is not wide enough, and its value is written under (or over) the bars unless
    /// the barcode asks for no text. False for a type the renderer has no bars for - the caller
    /// paints the field as before.</summary>
    private static bool PaintBarcodeField(PaintFieldState pf)
    {
        var barcode = FirstChild(pf.e, "ui")?.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == "barcode");
        var type = barcode?.GetAttribute("type") ?? "";
        List<(double left, double width)> bars;
        double total;
        double? code39Module = null;
        var data = pf.val?.Trim() ?? "";
        if (barcode is not null && type.StartsWith(Code128TypePrefix, StringComparison.Ordinal))
        {
            var values = Code128Symbol.Encode(data, type.Length > Code128TypePrefix.Length ? type[Code128TypePrefix.Length] : ' ');
            bars = Code128Symbol.Bars(values);
            total = Code128Symbol.TotalModules(values);
        }
        else if (barcode is not null && type == "code3Of9")
        {
            double ratio = double.TryParse(barcode.GetAttribute("wideNarrowRatio"), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) && r > 0
                ? r : DefaultCode39Ratio;
            var framed = Code39Symbol.Frame(data);
            bars = Code39Symbol.Bars(framed, ratio);
            total = Code39Symbol.TotalModules(framed, ratio) - 1;       // the gap after the stop character is not part of the symbol
            code39Module = Code39ModuleFor(barcode, pf.w, framed.Length, ratio);
        }
        else if (barcode is not null && type is "ean13" or "ean8" or "upcA")
        {
            // Data that is no symbol of the type draws no bars, as a viewer draws none.
            var modules = EanSymbol.Modules(type, data) ?? "";
            bars = EanSymbol.Bars(modules);
            total = modules.Length;
        }
        else return false;
        if (data.Length == 0 || total <= 0) return true;                // nothing to encode: an empty symbol is no bars
        var declared = LenN(barcode.GetAttribute("moduleWidth"));
        double module = declared is { } m ? Math.Min(m, pf.w / total)
            : code39Module ?? Math.Min(DefaultBarcodeModule, pf.w / total);
        var textAt = barcode.GetAttribute("textLocation");
        bool text = textAt != "none";
        bool textAbove = textAt.StartsWith("above", StringComparison.Ordinal);
        double fs, textH, textMargin;
        if (code39Module is not null)
        {
            textH = text ? pf.h * (1 - Code39BarsShare) : 0;
            fs = textH * Code39TextFontShare;
            textMargin = textH * Code39TextMarginShare;
        }
        else
        {
            fs = text ? Math.Min(pf.fs, pf.h * BarcodeTextShare / BarcodeTextLineEm) : 0;
            textH = fs * BarcodeTextLineEm;
            textMargin = 0;
        }
        double barTop = pf.y + (textAbove ? textH : 0), barH = pf.h - textH;
        double[] black = { 0, 0, 0 };
        foreach (var (left, width) in bars)
            pf.ctx.Items.Add(new Item { Kind = "fill", X = pf.x + left * module, Y = pf.ctx.PageH - (barTop + barH), W = width * module, H = barH, Color = black });
        if (text)
        {
            // A Code 39's text is centred on the field; the other symbols centre theirs on the bars.
            double textTop = textAbove ? pf.y : barTop + barH;
            double over = code39Module is not null ? pf.w : total * module;
            double textX = pf.x + Math.Max(0, (over - TextWidth(data, fs, false)) / 2);
            double baseline = code39Module is not null ? textTop + textH - textMargin : textTop + fs;
            pf.ctx.Items.Add(new Item { Kind = "text", X = textX, Y = pf.ctx.PageH - baseline, W = over, Text = data, FontSize = fs });
        }
        return true;
    }

    /// <summary>The module a Code 39 that declares none is drawn with: its field's width over the units the
    /// declared data length reserves (or the encoded elements, when more), each wide element its ratio, three
    /// elements in ten wide; between 0.191 and 1.25 mm.</summary>
    private static double Code39ModuleFor(XmlElement barcode, double width, int framedSymbols, double ratio)
    {
        var declaredLength = int.TryParse(barcode.GetAttribute("dataLength"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dl) ? dl : 0;
        var symbols = declaredLength > 0 ? declaredLength + Code39FrameSymbols : Code39FrameSymbols;
        var elements = framedSymbols * Code39ElementsPerSymbol - 1;
        var reserved = Math.Max(symbols * Code39ElementsPerSymbol, elements + 1);
        var units = reserved * (Code39WideShare * ratio + Code39NarrowShare);
        return Math.Min(Math.Max(width / units, Code39MinModule), Code39MaxModule);
    }
}
