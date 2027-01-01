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
    private const string QrCodeType = "QRCode", DataMatrixType = "dataMatrix";
    private const int MaxQrLevel = 3;
    private const string Pdf417Type = "pdf417";
    private const int MaxPdf417Level = 8, MaxPdf417Columns = 30;
    /// <summary>A PDF417 symbol's pixel: the 300 dpi grid a viewer sets it on, in points; and its quiet zone, in modules.</summary>
    private const double Pdf417Pixel = 72.0 / 300;
    private const int Pdf417QuietModules = 2;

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
        if (barcode is not null && type is QrCodeType or DataMatrixType) return PaintMatrixBarcode(pf, barcode!, type);
        if (barcode is not null && type == Pdf417Type) return PaintPdf417Barcode(pf, barcode);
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

    /// <summary>Paints a QR Code or Data Matrix field as its symbol: the smallest symbol that holds the field's
    /// value (a QR Code at the error-correction level the barcode declares), square modules of the declared
    /// module width - narrowed when the field cannot hold the symbol at it - centred in the field.
    /// The value is encoded as the field holds it, its tabs and line ends included; an empty value, or one no
    /// symbol holds, draws nothing.</summary>
    private static bool PaintMatrixBarcode(PaintFieldState pf, XmlElement barcode, string type)
    {
        var data = pf.val ?? "";
        if (data.Trim().Length == 0) return true;
        var level = int.TryParse(barcode.GetAttribute("errorCorrectionLevel"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)
            ? Math.Min(Math.Max(l, 0), MaxQrLevel) : 0;
        var symbol = type == QrCodeType ? QrEncoder.Encode(data, level) : DataMatrixEncoder.Encode(data);
        if (symbol is null) return true;
        int side = symbol.Length;
        double fitting = Math.Min(pf.w, pf.h) / side;
        double module = Math.Min(LenN(barcode.GetAttribute("moduleWidth")) ?? DefaultBarcodeModule, fitting);
        // (the symbol stands in the middle of its field - probed in a viewer of the form: equal margins left and right, above and below)
        double left = pf.x + (pf.w - side * module) / 2, top = pf.y + (pf.h - side * module) / 2;
        double[] black = { 0, 0, 0 };
        for (int row = 0; row < side; row++)
        {
            // One fill for each run of dark modules in the row.
            for (int col = 0; col < symbol[row].Length; col++)
            {
                if (!symbol[row][col]) continue;
                int start = col;
                while (col + 1 < symbol[row].Length && symbol[row][col + 1]) col++;
                pf.ctx.Items.Add(new Item
                {
                    Kind = "fill", X = left + start * module, Y = pf.ctx.PageH - (top + (row + 1) * module),
                    W = (col - start + 1) * module, H = module, Color = black,
                });
            }
        }
        return true;
    }

    /// <summary>Paints a PDF417 field as its symbol, as a viewer of the form draws it (probed on a form with the
    /// barcode's attributes varied): on a 300 dpi grid, modules of the declared width in whole pixels, as many data
    /// columns as fit the field's width inside a two-module quiet zone, the rows the value needs at the declared
    /// error-correction level stretched to the height inside the same zone, the symbol centred in the field. The
    /// declared module height and the declared counts of rows and columns change nothing. An empty value, or one
    /// no symbol in the field holds, draws nothing.</summary>
    private static bool PaintPdf417Barcode(PaintFieldState pf, XmlElement barcode)
    {
        var data = pf.val ?? "";
        if (data.Trim().Length == 0) return true;
        var level = int.TryParse(barcode.GetAttribute("errorCorrectionLevel"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)
            ? Math.Min(Math.Max(l, 0), MaxPdf417Level) : 0;
        int module = Math.Max(1, (int)Math.Round((LenN(barcode.GetAttribute("moduleWidth")) ?? DefaultBarcodeModule) / Pdf417Pixel));
        int quiet = Pdf417QuietModules * module;
        int widthPx = (int)(pf.w / Pdf417Pixel), heightPx = (int)(pf.h / Pdf417Pixel);
        int columns = 1;
        while (columns < MaxPdf417Columns && Pdf417Encoder.ModulesAcross(columns + 1) * module <= widthPx - 2 * quiet) columns++;
        var symbol = Pdf417Encoder.Encode(data, columns, level);
        if (symbol is null) return true;
        int rowPx = (heightPx - 2 * quiet) / symbol.Length;
        if (rowPx < 1 || Pdf417Encoder.ModulesAcross(columns) * module > widthPx) return true;
        double moduleW = module * Pdf417Pixel, rowH = rowPx * Pdf417Pixel;
        double left = pf.x + (pf.w - Pdf417Encoder.ModulesAcross(columns) * moduleW) / 2;
        double top = pf.y + (pf.h - symbol.Length * rowH) / 2;
        double[] black = { 0, 0, 0 };
        for (int row = 0; row < symbol.Length; row++)
            for (int col = 0; col < symbol[row].Length; col++)
            {
                if (!symbol[row][col]) continue;
                int start = col;
                while (col + 1 < symbol[row].Length && symbol[row][col + 1]) col++;
                pf.ctx.Items.Add(new Item
                {
                    Kind = "fill", X = left + start * moduleW, Y = pf.ctx.PageH - (top + (row + 1) * rowH),
                    W = (col - start + 1) * moduleW, H = rowH, Color = black,
                });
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
