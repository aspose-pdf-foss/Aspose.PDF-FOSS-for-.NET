using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;

namespace Aspose.Pdf;

public sealed partial class Document
{
    private const int LeastBakeDpi = 72;
    private const int MostBakeDpi = 300;
    private const int PointsPerInch = 72;
    private const double MostBakePixels = 16_000_000; // a letter page at the most resolution is half of it
    private const int RgbaChannels = 4;

    /// <summary>
    /// PDF/X-1a and PDF/X-3 admit no transparency, and an image whose soft mask is partly
    /// clear is transparency. Such an image is made opaque in place: each sample is drawn by its alpha over what
    /// lies on the page as the image is drawn - what is drawn over it later stays out. The page
    /// looks the same and holds no mask. An image drawn in more than one place can carry the
    /// backdrop of one only: it takes the first's. With <paramref name="only"/>, the images outside it are left, a clear sample is masked
    /// out by a one-bit /Mask, so what lies beneath it is drawn by the page itself, and an image of three components
    /// keeps the calibrated space or the profile its colours are in.
    /// </summary>
    private void BakeSoftMaskedImages(Page page, ISet<PdfDictionary>? only = null)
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
            if (placement.Image is not { HasSoftMask: true } image || placement.XObjectName is null
                || (only is not null && !only.Contains(image.Stream.Dict)) || !seen.Add(image.Stream)) continue;
            masked.Add(placement);
            var widthInPoints = Math.Sqrt(placement.Matrix.A * placement.Matrix.A + placement.Matrix.B * placement.Matrix.B);
            if (widthInPoints > 0) dpi = Math.Max(dpi, image.Width * PointsPerInch / widthInPoints);
        }
        if (masked.Count == 0) return;

        var box = SoftwarePageRenderer.EffectiveCropRect(page);
        dpi = Math.Min(MostBakeDpi, Math.Min(Math.Ceiling(dpi), PointsPerInch * Math.Sqrt(MostBakePixels / (box.Width * box.Height))));

        var renderer = new SoftwarePageRenderer
        {
            ImageGrounds = new Dictionary<PdfDictionary, SoftwarePageRenderer.ImageGround?>(ReferenceEqualityComparer.Instance),
        };
        foreach (var placement in masked) renderer.ImageGrounds[placement.Image!.Stream.Dict] = null;
        RgbaBuffer shown;
        try { shown = renderer.RenderPage(page, Math.Max(1, (int)dpi)); }
        catch { return; }
        foreach (var placement in masked)
        {
            var ground = renderer.ImageGrounds[placement.Image!.Stream.Dict];
            // Drawn by a pattern's cell: only the finished page tells what shows there.
            if (ground is not null || only is null) BakeSoftMaskedImage(placement, ground, shown, box, conformance: only is not null);
        }
    }

    private void BakeSoftMaskedImage(ImagePlacement placement, SoftwarePageRenderer.ImageGround? ground, RgbaBuffer shown,
        Rectangle box, bool conformance)
    {
        var image = placement.Image!;
        var dict = image.Stream.Dict;
        if (_reader.ResolveStream(dict.Get("SMask")) is not { } mask) return;
        int w = image.Width, h = image.Height;
        int maskW = (int)mask.Dict.GetInt("Width"), maskH = (int)mask.Dict.GetInt("Height");
        if (w <= 0 || h <= 0 || maskW <= 0 || maskH <= 0 || mask.Dict.GetInt("BitsPerComponent") != EightBitSamples) return;
        if (MaskDecodeInverts(mask.Dict) is not { } inverts || SampleBytes(mask, maskW, maskH, 1) is not { } alpha) return;
        if (alpha.Length < (long)maskW * maskH || image.RgbSamples(w, h) is not { } rgb) return;
        // The samples as they are stored, where they stay in the image's own space.
        var own = conformance && ColourComponents(dict) == RgbComponentCount && dict.Get("Decode") is null
            && dict.GetInt("BitsPerComponent", EightBitSamples) == EightBitSamples ? SampleBytes(image.Stream, w, h, RgbComponentCount) : null;
        var keepsSpace = own is not null && own.Length >= rgb.Length;
        if (keepsSpace) Array.Copy(own!, rgb, rgb.Length);
        if (inverts) alpha = Array.ConvertAll(alpha, a => (byte)(FullAlpha - a));

        int AlphaAt(int x, int y) => alpha[y * maskH / h * maskW + x * maskW / w];
        if (ground is null) TakeColoursShown(rgb, w, h, AlphaAt, placement.Matrix, shown, box);
        else if (ground.HasImage) Array.Copy(ground.Rgb, rgb, rgb.Length);
        else DrawOverGround(rgb, w, h, AlphaAt, image.SoftMaskMatte(), ground);

        var data = IO.Filters.ManagedDeflater.DeflateSamples(rgb);
        dict.Remove("SMask");
        dict.Remove("Mask");
        if (conformance) MaskClearSamples(dict, alpha, maskW, maskH);
        dict.Remove("Decode");
        dict.Remove("DecodeParms");
        dict.Set("Filter", new PdfName("FlateDecode"));
        if (!keepsSpace) dict.Set("ColorSpace", new PdfName("DeviceRGB"));
        dict.Set("BitsPerComponent", new PdfInteger(EightBitSamples));
        dict.Set("Length", new PdfInteger(data.Length));
        image.Stream.ReplaceData(data);
    }

    /// <summary>Draws the samples by their alpha over the colours of <paramref name="ground"/>, a colour premultiplied
    /// by <paramref name="matte"/> first freed of it.</summary>
    private static void DrawOverGround(byte[] rgb, int width, int height, Func<int, int, int> alphaAt, double[]? matte,
        SoftwarePageRenderer.ImageGround ground)
    {
        for (int y = 0, at = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var maskAlpha = alphaAt(x, y);
                var alpha = maskAlpha * ground.Alpha / FullAlpha;
                for (var c = 0; c < RgbComponentCount; c++, at++)
                {
                    double colour = rgb[at];
                    if (matte is not null && maskAlpha > 0)
                        colour = Compat.Clamp(matte[c] + (colour - matte[c]) * FullAlpha / maskAlpha, 0, FullAlpha);
                    rgb[at] = (byte)Math.Round(colour * alpha + ground.Rgb[at] * (1 - alpha));
                }
            }
    }

    /// <summary>Gives every sample the mask does not show in full the colour of the finished page at its place.</summary>
    private static void TakeColoursShown(byte[] rgb, int width, int height, Func<int, int, int> alphaAt, Matrix m,
        RgbaBuffer shown, Rectangle box)
    {
        double scaleX = shown.Width / box.Width, scaleY = shown.Height / box.Height;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (alphaAt(x, y) == FullAlpha) continue;
                // The sample's centre in the image's unit square (its first row at the top),
                // through the placement, onto the page as it is shown.
                double u = (x + 0.5) / width, v = 1 - (y + 0.5) / height;
                var px = (int)((m.A * u + m.C * v + m.E - box.LLX) * scaleX);
                var py = (int)((box.URY - (m.B * u + m.D * v + m.F)) * scaleY);
                if (px < 0 || py < 0 || px >= shown.Width || py >= shown.Height) continue;
                int from = (py * shown.Width + px) * RgbaChannels, to = (y * width + x) * RgbComponentCount;
                rgb[to] = shown.Data[from]; rgb[to + 1] = shown.Data[from + 1]; rgb[to + 2] = shown.Data[from + 2];
            }
    }
}
