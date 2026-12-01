using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;

namespace Aspose.Pdf;

public sealed partial class Document
{
    private const int LeastBakeDpi = 72;
    private const int MostBakeDpi = 300;
    private const int PointsPerInch = 72;
    private const int RgbaChannels = 4;

    /// <summary>
    /// PDF/X-1a and PDF/X-3 admit no transparency, and an image whose soft mask is partly
    /// clear is transparency. Such an image is made opaque in place: where the mask is full
    /// the picture keeps its own samples, and everywhere else it takes what the page shows
    /// there - the picture over whatever lies beneath it, as the page is drawn. The page
    /// looks the same and holds no mask. An image drawn in more than one place can carry the
    /// backdrop of one only: it takes the first's.
    /// </summary>
    private void BakeSoftMaskedImages(Page page)
    {
        if (page.RotateDegrees % 360 != 0) return;
        var absorber = new ImagePlacementAbsorber();
        try { absorber.Visit(page); }
        catch { return; }
        var masked = new List<ImagePlacement>();
        var seen = new HashSet<PdfStream>(ReferenceEqualityComparer.Instance);
        double dpi = LeastBakeDpi;
        foreach (var placement in absorber.ImagePlacements)
        {
            if (placement.Image is not { HasSoftMask: true } image || placement.XObjectName is null || !seen.Add(image.Stream)) continue;
            masked.Add(placement);
            var widthInPoints = Math.Sqrt(placement.Matrix.A * placement.Matrix.A + placement.Matrix.B * placement.Matrix.B);
            if (widthInPoints > 0) dpi = Math.Max(dpi, image.Width * PointsPerInch / widthInPoints);
        }
        if (masked.Count == 0) return;

        RgbaBuffer shown;
        try { shown = new SoftwarePageRenderer().RenderPage(page, (int)Math.Min(MostBakeDpi, Math.Ceiling(dpi))); }
        catch { return; }
        var box = SoftwarePageRenderer.EffectiveCropRect(page);
        foreach (var placement in masked) BakeSoftMaskedImage(placement, shown, box);
    }

    private void BakeSoftMaskedImage(ImagePlacement placement, RgbaBuffer shown, Rectangle box)
    {
        var image = placement.Image!;
        var dict = image.Stream.Dict;
        if (_reader.ResolveStream(dict.Get("SMask")) is not { } mask) return;
        int w = image.Width, h = image.Height;
        int maskW = (int)mask.Dict.GetInt("Width"), maskH = (int)mask.Dict.GetInt("Height");
        if (w <= 0 || h <= 0 || maskW <= 0 || maskH <= 0 || mask.Dict.GetInt("BitsPerComponent") != EightBitSamples) return;
        byte[] alpha;
        try { alpha = _reader.DecodeStream(mask); }
        catch { return; }
        if (alpha.Length < (long)maskW * maskH || image.RgbSamples(w, h) is not { } rgb) return;

        var m = placement.Matrix;
        double scaleX = shown.Width / box.Width, scaleY = shown.Height / box.Height;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (alpha[y * maskH / h * maskW + x * maskW / w] == FullAlpha) continue;
                // The sample's centre in the image's unit square (its first row at the top),
                // through the placement, onto the page as it is shown.
                double u = (x + 0.5) / w, v = 1 - (y + 0.5) / h;
                var px = (int)((m.A * u + m.C * v + m.E - box.LLX) * scaleX);
                var py = (int)((box.URY - (m.B * u + m.D * v + m.F)) * scaleY);
                if (px < 0 || py < 0 || px >= shown.Width || py >= shown.Height) continue;
                int from = (py * shown.Width + px) * RgbaChannels, to = (y * w + x) * 3;
                rgb[to] = shown.Data[from]; rgb[to + 1] = shown.Data[from + 1]; rgb[to + 2] = shown.Data[from + 2];
            }

        var data = IO.Filters.ManagedDeflater.DeflateSamples(rgb);
        dict.Remove("SMask");
        dict.Remove("Mask");
        dict.Remove("Decode");
        dict.Remove("DecodeParms");
        dict.Set("Filter", new PdfName("FlateDecode"));
        dict.Set("ColorSpace", new PdfName("DeviceRGB"));
        dict.Set("BitsPerComponent", new PdfInteger(EightBitSamples));
        dict.Set("Length", new PdfInteger(data.Length));
        image.Stream.ReplaceData(data);
    }
}
