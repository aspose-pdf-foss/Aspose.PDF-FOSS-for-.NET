using Aspose.Pdf.Core;

namespace Aspose.Pdf.Forms;

public sealed partial class BarcodeField
{
    private const int DefaultResolution = 300, DefaultModulePixels = 4, DefaultLevel = 5, MaxLevel = 8;
    private const int QuietZoneModules = 2, IndicatorAndGuardModules = 69, ModulesPerColumn = 17, MaxColumns = 30;
    private const int MaxQrLevel = 3, PointsPerInch = 72;
    private const string ImageResourceName = "PmdIm", CaptionFont = "Helv";

    // The caption band under the symbol (probed on forms the form application saved, QR, Data Matrix and PDF417
    // fields alike): 6 points high, the caption in Helvetica at 4.2736 points, one line of Helvetica's bounding
    // box height (1.156 em) set on the band's top, centred across the box.
    private const double CaptionBand = 6, CaptionFontSize = 4.2736, HelveticaBoxHeight = 1.156;

    /// <summary>A barcode field's value drawn as its symbol, as the form's own appearance holds it: a 1-bit image
    /// of the /PMD Width x Height at the /PMD resolution, drawn over a box of the image's size - above a 6-point
    /// band holding the caption when the field has one - the symbol centred in it. PDF417 (probed on a form
    /// Acrobat filled: 978 x 356 px at 300 dpi, 4 px modules, 10 columns, 13 rows of 26 px, 11 px margins): the
    /// field's module width, as many data columns as fit the width inside a two-module quiet zone, the rows the
    /// data needs stretched to the height. QR Code and Data Matrix (probed on three saved forms: 21, 77 and 10,
    /// 20 modules): square modules of the field's module width, the smallest symbol that holds the value, the
    /// margins split evenly with the odd pixel on the far side. A value the symbol cannot hold keeps the text
    /// appearance.</summary>
    private protected override bool TryWriteSymbolAppearance(string text)
    {
        if (Reader.Resolve(Dict.Get("Rect")) is not PdfArray rectArr || rectArr.Count < 4) return false;
        var rect = Rectangle.FromPdfArray(rectArr, Reader);
        if (rect.Width <= 0 || rect.Height <= 0) return false;
        var dpi = Resolution > 0 ? Resolution : DefaultResolution;
        var module = XSymWidth > 0 ? XSymWidth : DefaultModulePixels;
        var pxW = PixelsOf(GetPmdDouble("Width"), rect.Width, dpi);
        var pxH = PixelsOf(GetPmdDouble("Height"), rect.Height, dpi);
        var packed = Symbology == Symbology.PDF417
            ? Pdf417Image(text, pxW, pxH, module)
            : MatrixImage(text, pxW, pxH, module);
        if (packed is null) return false;
        WriteImageAppearance(BilevelImage(packed, pxW, pxH), PointsOf(pxW, dpi), PointsOf(pxH, dpi));
        return true;
    }

    private byte[]? Pdf417Image(string text, int pxW, int pxH, int module)
    {
        var level = Math.Min(Math.Max(ECC, 0), MaxLevel);
        var quiet = QuietZoneModules * module;
        var declaredColumns = (int)GetPmdDouble("nCodeWordCol");
        var fitting = ((pxW - 2 * quiet) / module - IndicatorAndGuardModules) / ModulesPerColumn;
        var columns = declaredColumns > 0 ? declaredColumns : Math.Min(Math.Max(fitting, 1), MaxColumns);
        var symbol = Pdf417Encoder.Encode(text, columns, level);
        if (symbol is null) return null;
        var symbolW = Pdf417Encoder.ModulesAcross(columns) * module;
        var rowH = (pxH - 2 * quiet) / symbol.Length;
        if (rowH < 1 || symbolW > pxW) return null;
        return PackBilevel(symbol, pxW, pxH, module, rowH, (pxW - symbolW) / 2, (pxH - rowH * symbol.Length) / 2);
    }

    /// <summary>A QR Code or Data Matrix symbol's image; a symbol wider or taller than the image at the field's
    /// module width is drawn at the largest module that fits.</summary>
    private byte[]? MatrixImage(string text, int pxW, int pxH, int module)
    {
        var symbol = Symbology == Symbology.QRCode
            ? QrEncoder.Encode(text, Math.Min(Math.Max(ECC, 0), MaxQrLevel))
            : DataMatrixEncoder.Encode(text);
        if (symbol is null) return null;
        var side = symbol.Length;
        module = Math.Min(module, Math.Min(pxW, pxH) / side);
        if (module < 1) return null;
        return PackBilevel(symbol, pxW, pxH, module, module, (pxW - side * module) / 2, (pxH - side * module) / 2);
    }

    private static int PixelsOf(double inches, double points, int dpi) =>
        Math.Max(1, (int)Math.Round((inches > 0 ? inches : points / PointsPerInch) * dpi));

    /// <summary>The box the image is drawn in: its pixels at the resolution, in points (the form application's
    /// own appearances measure their box so, 1070 px at 300 dpi = 256.8 points).</summary>
    private static double PointsOf(int pixels, int dpi) => (double)pixels * PointsPerInch / dpi;

    /// <summary>The image's rows, one bit per pixel, a set bit white: every module of the symbol a block of
    /// <paramref name="module"/> by <paramref name="rowH"/> pixels from the origin (x0, y0), the top row first.</summary>
    private static byte[] PackBilevel(bool[][] symbol, int pxW, int pxH, int module, int rowH, int x0, int y0)
    {
        var stride = (pxW + 7) / 8;
        var packed = new byte[stride * pxH];
        for (var i = 0; i < packed.Length; i++) packed[i] = 0xFF;
        for (var row = 0; row < symbol.Length; row++)
            for (var dy = 0; dy < rowH; dy++)
            {
                var y = y0 + row * rowH + dy;
                if (y < 0 || y >= pxH) continue;
                var line = symbol[row];
                for (var m = 0; m < line.Length; m++)
                {
                    if (!line[m]) continue;
                    for (var dx = 0; dx < module; dx++)
                    {
                        var x = x0 + m * module + dx;
                        if (x >= 0 && x < pxW) packed[y * stride + (x >> 3)] &= (byte)~(0x80 >> (x & 7));
                    }
                }
            }
        return packed;
    }

    private static PdfStream BilevelImage(byte[] packed, int pxW, int pxH)
    {
        var dict = new PdfDictionary();
        dict.Set("Type", new PdfName("XObject"));
        dict.Set("Subtype", new PdfName("Image"));
        dict.Set("Width", new PdfInteger(pxW));
        dict.Set("Height", new PdfInteger(pxH));
        dict.Set("BitsPerComponent", new PdfInteger(1));
        dict.Set("ColorSpace", new PdfName("DeviceGray"));
        dict.Set("Filter", new PdfName("FlateDecode"));
        return new PdfStream(dict, IO.Filters.ManagedDeflater.DeflateSamples(packed));
    }

    /// <summary>The widget's normal appearance: the image drawn over the whole box (over the box above the
    /// caption band when the field has a caption, the caption centred in the band), on the field's own widget
    /// and on every bare widget kid.</summary>
    private void WriteImageAppearance(PdfStream image, double w, double h)
    {
        var caption = Caption;
        var band = caption.Length > 0 && h > CaptionBand ? CaptionBand : 0;
        var content = $"q {FmtNum(w)} 0 0 {FmtNum(h - band)} 0 {FmtNum(band)} cm /{ImageResourceName} Do Q";
        var resources = band > 0 ? BuildTextAppearanceResources(CaptionFont, null) : new PdfDictionary();
        if (band > 0) content += CaptionContent(caption, w);
        var xobjects = new PdfDictionary();
        xobjects.Set(ImageResourceName, image);
        resources.Set("XObject", xobjects);
        var form = new PdfDictionary();
        form.Set("Type", new PdfName("XObject"));
        form.Set("Subtype", new PdfName("Form"));
        form.Set("FormType", new PdfInteger(1));
        var bbox = new PdfArray();
        bbox.Add(new PdfReal(0)); bbox.Add(new PdfReal(0)); bbox.Add(new PdfReal(w)); bbox.Add(new PdfReal(h));
        form.Set("BBox", bbox);
        form.Set("Resources", resources);
        var apStream = new PdfStream(form, Compat.Latin1.GetBytes(content));
        SetNormalAppearance(Dict, apStream);
        foreach (var kid in AllKids())
        {
            if (kid.ContainsKey("T") || kid.ContainsKey("FT")) continue;
            SetNormalAppearance(kid, apStream);
            MarkKidDirty(kid);
        }
        _apAutoGenerated = true;
    }

    /// <summary>The caption's text object: one line in the band, its baseline a line's height under the band's
    /// top, centred across the box by the face's widths.</summary>
    private string CaptionContent(string caption, double w)
    {
        var leading = CaptionFontSize * HelveticaBoxHeight;
        var x = (w - MeasureRunEm(caption, CaptionFont) * CaptionFontSize) / 2;
        return $"\nBT\n0 0 Td\n/{CaptionFont} {FmtNum(CaptionFontSize)} Tf\n0 {FmtNum(CaptionBand - leading)} Td\n"
            + $"{FmtNum(leading)} TL\n{FmtNum(x)} 0 Td\n({EscapePdfText(caption)}) Tj\nET\n";
    }

    private void SetNormalAppearance(PdfDictionary widget, PdfStream apStream)
    {
        var ap = Reader.ResolveDict(widget.Get("AP")) ?? new PdfDictionary();
        ap.Set("N", apStream);
        widget.Set("AP", ap);
    }
}
