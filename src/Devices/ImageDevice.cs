namespace Aspose.Pdf.Devices;

/// <summary>
/// Abstract base class for image rendering devices (PNG, JPEG, BMP, TIFF).
/// Requires an <see cref="IPageRenderer"/> implementation to render PDF pages to pixels.
/// </summary>
public abstract class ImageDevice
{
    private readonly IPageRenderer _renderer;

    /// <summary>
    /// Underlying page renderer. Exposed to subclasses so they can drive
    /// it at non-default resolutions (e.g. supersampling for 1bpp output).
    /// </summary>
    protected IPageRenderer Renderer => _renderer;

    /// <summary>
    /// Output resolution in DPI.
    /// </summary>
    public Resolution Resolution { get; }

    /// <summary>Explicit output pixel width, or 0 when the output follows the page's natural size at <see cref="Resolution"/>.</summary>
    protected int TargetWidth { get; }

    /// <summary>Explicit output pixel height, or 0 when the output follows the page's natural size at <see cref="Resolution"/>.</summary>
    protected int TargetHeight { get; }

    /// <summary>Rendering options for advanced control of page-to-image rendering.</summary>
    public Aspose.Pdf.RenderingOptions RenderingOptions { get; set; } = new Aspose.Pdf.RenderingOptions();

    /// <summary>Which page box drives the rendered image extents. Stored for
    /// API compatibility; current renderer always uses the CropBox (which equals
    /// the MediaBox when no explicit CropBox is set).</summary>
    public PageCoordinateType CoordinateType { get; set; } = PageCoordinateType.CropBox;

    /// <summary>
    /// Initializes a new ImageDevice with the specified renderer and resolution.
    /// </summary>
    protected ImageDevice(IPageRenderer renderer, Resolution resolution)
    {
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        Resolution = resolution ?? new Resolution(150);
    }

    /// <summary>
    /// Initializes a new ImageDevice with the specified renderer and default resolution (150 DPI).
    /// </summary>
    protected ImageDevice(IPageRenderer renderer)
        : this(renderer, new Resolution(150))
    {
    }

#pragma warning disable S3442 // public API: the published constructor of an abstract base
    /// <summary>
    /// Initializes a new ImageDevice with a Resolution using the built-in SoftwarePageRenderer.
    /// </summary>
    public ImageDevice(Resolution resolution)
#pragma warning restore S3442
        : this(DefaultRenderer(), resolution)
    {
    }

#pragma warning disable S3442 // public API: the published constructor of an abstract base
    /// <summary>
    /// Initializes a new ImageDevice with default resolution and built-in SoftwarePageRenderer.
    /// </summary>
    public ImageDevice()
#pragma warning restore S3442
        : this(DefaultRenderer(), new Resolution(150))
    {
    }

#pragma warning disable S3442 // public API: the published constructor of an abstract base
    /// <summary>
    /// Initializes a new ImageDevice with explicit output pixel dimensions using the built-in SoftwarePageRenderer
    /// at default resolution (150 DPI). The rendered page is bilinearly resampled to <paramref name="width"/>×<paramref name="height"/>.
    /// </summary>
    public ImageDevice(int width, int height)
#pragma warning restore S3442
        : this(DefaultRenderer(), new Resolution(150))
    {
        TargetWidth = width;
        TargetHeight = height;
    }

#pragma warning disable S3442 // public API: the published constructor of an abstract base
    /// <summary>
    /// Initializes a new ImageDevice with explicit output pixel dimensions and rendering resolution using the built-in SoftwarePageRenderer.
    /// The page is rendered at <paramref name="resolution"/> DPI for glyph/vector quality, then bilinearly resampled to <paramref name="width"/>×<paramref name="height"/>.
    /// </summary>
    public ImageDevice(int width, int height, Resolution resolution)
#pragma warning restore S3442
        : this(DefaultRenderer(), resolution)
    {
        TargetWidth = width;
        TargetHeight = height;
    }

#pragma warning disable S3442 // public API: the published constructor of an abstract base
    /// <summary>Initialize from a PageSize (in points; converted to integer pixel dimensions at the default 150 DPI).</summary>
    public ImageDevice(Aspose.Pdf.PageSize pageSize)
#pragma warning restore S3442
        : this(PointsToPixels(pageSize?.Width  ?? 0, 150),
               PointsToPixels(pageSize?.Height ?? 0, 150))
    {
    }

#pragma warning disable S3442 // public API: the published constructor of an abstract base
    /// <summary>Initialize from a PageSize and rendering Resolution.</summary>
    public ImageDevice(Aspose.Pdf.PageSize pageSize, Resolution resolution)
#pragma warning restore S3442
        : this(PointsToPixels(pageSize?.Width  ?? 0, resolution?.X ?? 150),
               PointsToPixels(pageSize?.Height ?? 0, resolution?.Y ?? 150),
               resolution!)
    {
    }

    /// <summary>
    /// The built-in renderer used when callers don't supply one. On Windows this is the
    /// GDI+ renderer (matches the platform's native rasterizer); elsewhere it is the
    /// portable software renderer, since GDI+ drawing is unavailable off Windows.
    /// </summary>
    private static IPageRenderer DefaultRenderer() =>
        Compat.IsWindows() && !ForceSoftwareRenderer
            ? new GdiPlusPageRenderer()
            : new SoftwarePageRenderer();

    /// <summary>Diagnostic: <c>ASPOSE_PDF_FORCE_SOFTWARE_RENDERER=1</c> takes the
    /// non-Windows path on Windows too. The two rasterisers do not agree pixel for
    /// pixel, so a page that renders wrongly only off Windows is otherwise reproducible
    /// only on a non-Windows host - a slow loop for what is usually an ordinary bug in
    /// the software renderer. Read once: the renderer is chosen per device instance and
    /// a mid-run flip would make one run disagree with itself.</summary>
    private static readonly bool ForceSoftwareRenderer =
        Environment.GetEnvironmentVariable("ASPOSE_PDF_FORCE_SOFTWARE_RENDERER") == "1";

    /// <summary>Convert a points dimension to pixels at the given DPI for the
    /// EXPLICIT page-size device ctors (e.g. <c>JpegDevice(PageSize.A4)</c>),
    /// which round to the nearest pixel — A4 594.96 pt at 150 dpi = 1239.5 → 1240.
    /// The DPI-follows-page RENDER path uses a float32-narrow +
    /// truncate rule instead (see <see cref="SoftwarePageRenderer.PagePixels"/>);
    /// the two ctor families genuinely differ.</summary>
    private static int PointsToPixels(double points, double dpi) =>
        (int)Math.Round(points * dpi / 72.0);

    /// <summary>Configured target pixel width (0 = follow the page's natural size at <see cref="Resolution"/>).</summary>
    public int Width => TargetWidth;

    /// <summary>Configured target pixel height (0 = follow the page's natural size at <see cref="Resolution"/>).</summary>
    public int Height => TargetHeight;

    /// <summary>How form fields render (Production vs Editor). Stored only — FOSS renderer
    /// always emits the production appearance regardless of this flag.</summary>
    public FormPresentationMode FormPresentationMode { get; set; } = FormPresentationMode.Production;

    /// <summary>
    /// Render a page to a <see cref="System.Drawing.Bitmap"/>. The bitmap is built from the
    /// internal RGBA buffer; on non-Windows hosts <c>System.Drawing.Common</c> raises
    /// <see cref="System.PlatformNotSupportedException"/> at bitmap construction time
    /// — the expected cross-platform shape for this API.
    /// </summary>
    public System.Drawing.Bitmap GetBitmap(Page page)
    {
        var rendered = RenderPage(page);
#pragma warning disable CA1416
        var bmp = new System.Drawing.Bitmap(rendered.Width, rendered.Height,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var rect = new System.Drawing.Rectangle(0, 0, rendered.Width, rendered.Height);
        var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.WriteOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var bgra = new byte[rendered.Data.Length];
            for (int i = 0; i + 3 < rendered.Data.Length; i += 4)
            {
                bgra[i + 0] = rendered.Data[i + 2]; // B
                bgra[i + 1] = rendered.Data[i + 1]; // G
                bgra[i + 2] = rendered.Data[i + 0]; // R
                bgra[i + 3] = rendered.Data[i + 3]; // A
            }
            System.Runtime.InteropServices.Marshal.Copy(bgra, 0, data.Scan0, bgra.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
#pragma warning restore CA1416
    }

    /// <summary>
    /// Convert a page to image bytes and write to stream.
    /// </summary>
    public abstract void Process(Page page, Stream output);

    /// <summary>
    /// Convert a page to an image file.
    /// </summary>
    public void Process(Page page, string outputFileName)
    {
        using var fs = new FileStream(outputFileName, FileMode.Create, FileAccess.Write);
        Process(page, fs);
    }

    /// <summary>
    /// Convert a page to image bytes.
    /// </summary>
    public byte[] Process(Page page)
    {
        using var ms = new MemoryStream();
        Process(page, ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Render a page to an RGBA pixel buffer using the configured renderer and resolution.
    /// When <see cref="TargetWidth"/>/<see cref="TargetHeight"/> are set, the rendered buffer is
    /// bilinearly resampled to those pixel dimensions (the
    /// <c>PngDevice(int, int, Resolution)</c> contract: resolution controls render quality,
    /// the size pair pins the final pixel dimensions).
    /// </summary>
    /// <summary>The page rendered at this device's resolution, as the RGBA rows the renderer answers.</summary>
    internal RgbaBuffer Render(Page page) => RenderPage(page, transparentBackground: false);

    /// <summary>Like <see cref="Render(Page)"/>; with <paramref name="transparentBackground"/> the bare
    /// paper stays transparent.</summary>
    internal RgbaBuffer Render(Page page, bool transparentBackground) => RenderPage(page, transparentBackground);

    protected RgbaBuffer RenderPage(Page page) => RenderPage(page, transparentBackground: false);

    /// <summary>Paragraphs a save has not laid out yet are laid out before the page is drawn,
    /// once: the document's layout pass is gated per page. Every entry that draws a page - the
    /// image devices, the renderers a printer and the SVG device reach directly - goes through
    /// here; without it a page built in code and not yet saved printed and exported blank.</summary>
    internal static void LayOutPendingParagraphs(Page page)
    {
        // A stamp added before the layout waits for it too.
        if ((!page.LayoutApplied && page.Paragraphs is { Count: > 0 }) || page.HasDeferredStamps)
            page.ProcessParagraphs();
    }

    /// <summary>Like <see cref="RenderPage(Page)"/>; with <paramref name="transparentBackground"/>
    /// the bare paper stays transparent instead of being flattened onto white.</summary>
    protected RgbaBuffer RenderPage(Page page, bool transparentBackground)
    {
        // One page at a time for a document, and for a renderer: a document's reader keeps
        // one place in its file and one set of caches, and a renderer keeps the state of
        // the page it is drawing, so pages handed over from several threads at once - one
        // device shared by a parallel loop - are drawn in turn. The encoding of each
        // finished page stays with its own thread.
        lock (page.Reader.RenderGate)
        lock (_renderer)
            return RenderPageInTurn(page, transparentBackground);
    }

    private RgbaBuffer RenderPageInTurn(Page page, bool transparentBackground)
    {
        // A form a viewer has to build from XFA packets is laid out before its first page is drawn.
        page = Document.PageToRead(page);
        LayOutPendingParagraphs(page);
        if (Compat.IsWindows() && _renderer is GdiPlusPageRenderer gdiPaper)
            gdiPaper.TransparentBackground = transparentBackground;
        else if (_renderer is SoftwarePageRenderer swPaper)
            swPaper.TransparentBackground = transparentBackground;
        // When the caller pinned both pixel dimensions AND the target aspect matches
        // the page aspect, render straight at that size instead of
        // render-at-DPI-then-resample. Drawing straight on the final grid (e.g.
        // 850×1100) means any stroke-hinting rules (pixel-grid snap for ~1px
        // strokes) only take effect when we're actually drawing at 1.39-px line
        // widths — at 300-DPI intermediate resolution all lines are 4+ pixels wide
        // and the hinting path is skipped. For mismatched aspects (e.g. 500×700 on
        // a 612×792 Letter page) we fall through to render-uniformly-then-resample
        // so the content stretches to fill the target canvas.
        // Propagate the caller's default-font substitution name so runs whose own font
        // program can't be resolved render with it instead of vanishing.
        if (Compat.IsWindows() && _renderer is GdiPlusPageRenderer gdiOpt)
        {
            gdiOpt.DefaultFontName = RenderingOptions?.DefaultFontName;
            gdiOpt.AliasedVectorFills = RenderingOptions?.BarcodeOptimization ?? false;
            gdiOpt.ConvertFontsToUnicodeTtf = RenderingOptions?.ConvertFontsToUnicodeTTF ?? false;
        }
        else if (_renderer is SoftwarePageRenderer swOpt)
        {
            swOpt.ConvertFontsToUnicodeTtf = RenderingOptions?.ConvertFontsToUnicodeTTF ?? false;
        }

        if (TargetWidth > 0 && TargetHeight > 0)
        {
            var pageAspect = page.Width / page.Height;
            var targetAspect = (double)TargetWidth / TargetHeight;
            if (Math.Abs(pageAspect - targetAspect) < 1e-3)
            {
                if (_renderer is SoftwarePageRenderer swDirect)
                    return swDirect.RenderPageAtPixelSize(page, TargetWidth, TargetHeight);
                if (Compat.IsWindows() && _renderer is GdiPlusPageRenderer gdiDirect)
                    return gdiDirect.RenderPageAtPixelSize(page, TargetWidth, TargetHeight);
            }
        }

        var rendered = RenderAtResolution(page);

        if (TargetWidth <= 0 || TargetHeight <= 0) return rendered;
        if (rendered.Width == TargetWidth && rendered.Height == TargetHeight) return rendered;

        // A smaller target takes, for each of its pixels, the average of the rendered area
        // that pixel covers: four neighbouring samples skip most of a 3:1 reduction and
        // leave small text broken. An enlargement interpolates.
        return rendered.Width > TargetWidth || rendered.Height > TargetHeight
            ? ResampleByArea(rendered, TargetWidth, TargetHeight)
            : ResampleBilinear(rendered, TargetWidth, TargetHeight);
    }

    /// <summary>The source pixels one target pixel covers along an axis, each with the share
    /// of it that lies inside the target pixel.</summary>
    private static (int First, double[] Weights)[] AreaSpans(int srcLength, int dstLength)
    {
        var spans = new (int, double[])[dstLength];
        var scale = (double)srcLength / dstLength;
        for (var d = 0; d < dstLength; d++)
        {
            double from = d * scale, to = Math.Min(srcLength, (d + 1) * scale);
            var first = Math.Min(srcLength - 1, (int)from);
            var last = Math.Max(first, Math.Min(srcLength - 1, (int)Math.Ceiling(to) - 1));
            var weights = new double[last - first + 1];
            var total = 0.0;
            for (var i = first; i <= last; i++)
            {
                var share = Math.Max(0, Math.Min(to, i + 1) - Math.Max(from, i));
                weights[i - first] = share;
                total += share;
            }
            // A span of no measurable width (an enlarged axis at a pixel edge) is its first pixel.
            if (total <= 0) { weights[0] = 1; total = 1; }
            for (var i = 0; i < weights.Length; i++) weights[i] /= total;
            spans[d] = (first, weights);
        }
        return spans;
    }

    /// <summary>Resample an RGBA buffer to a smaller pixel size by area averaging: each target
    /// pixel is the mean of the source area it covers, columns first and then rows.</summary>
    private static RgbaBuffer ResampleByArea(RgbaBuffer src, int dstW, int dstH)
    {
        const int channels = 4;
        var columns = AreaSpans(src.Width, dstW);
        var rows = AreaSpans(src.Height, dstH);
        var narrowed = new double[dstW * src.Height * channels];
        for (var y = 0; y < src.Height; y++)
        {
            var rowAt = y * src.Width * channels;
            for (var x = 0; x < dstW; x++)
            {
                var (first, weights) = columns[x];
                var at = (y * dstW + x) * channels;
                for (var i = 0; i < weights.Length; i++)
                {
                    var from = rowAt + (first + i) * channels;
                    for (var c = 0; c < channels; c++) narrowed[at + c] += src.Data[from + c] * weights[i];
                }
            }
        }

        var dst = new byte[dstW * dstH * channels];
        for (var y = 0; y < dstH; y++)
        {
            var (first, weights) = rows[y];
            for (var x = 0; x < dstW; x++)
            {
                var at = (y * dstW + x) * channels;
                for (var c = 0; c < channels; c++)
                {
                    var sum = 0.0;
                    for (var i = 0; i < weights.Length; i++) sum += narrowed[((first + i) * dstW + x) * channels + c] * weights[i];
                    dst[at + c] = (byte)Math.Min(byte.MaxValue, Math.Round(sum));
                }
            }
        }
        return new RgbaBuffer(dst, dstW, dstH);
    }

    // The bytes one array holds, and so the most a page's picture takes at four bytes a pixel.
    private const long MaxPictureBytes = 0x7FFFFFC7;
    private const int BytesPerPixel = 4;

    /// <summary>The page drawn at the resolution asked for, whatever the size of its picture: a large
    /// sheet at a high resolution costs the memory of its pixels and is never drawn smaller instead. A
    /// picture of more bytes than one image holds is refused before anything is drawn, and one the
    /// process has no memory for stops with the same advice. The area is the crop box the renderers size
    /// their canvas to, turned as the page is.</summary>
    private RgbaBuffer RenderAtResolution(Page page)
    {
        var crop = SoftwarePageRenderer.EffectiveCropRect(page);
        var quarterTurn = page.RotationQuarter is 90 or 270;
        long width = SoftwarePageRenderer.PagePixels(quarterTurn ? crop.Height : crop.Width, Resolution.X);
        long height = SoftwarePageRenderer.PagePixels(quarterTurn ? crop.Width : crop.Height, Resolution.Y);
        // An encoder adds a byte to each row of the picture it is given.
        if (width * height * BytesPerPixel + height > MaxPictureBytes)
            throw new PdfException(PictureTooLarge(width, height, "more than one image holds"));
        try
        {
            if (_renderer is SoftwarePageRenderer sw)
                return sw.RenderPage(page, Resolution.X, Resolution.Y);
            if (Compat.IsWindows() && _renderer is GdiPlusPageRenderer gdi)
                return gdi.RenderPage(page, Resolution.X, Resolution.Y);
            return _renderer.RenderPage(page.Reader.RawData, page.Number, Resolution.X);
        }
        catch (OutOfMemoryException noMemory)
        {
            throw new PdfException(PictureTooLarge(width, height, "more than there is memory for"), noMemory);
        }
    }

    private string PictureTooLarge(long width, long height, string why) =>
        $"The page at {Resolution.X} x {Resolution.Y} dpi is a picture of {width} x {height} pixels, {why}: "
        + "render it at a lower resolution.";

    /// <summary>
    /// Bilinear-resample an RGBA buffer to a new pixel size. Samples at pixel centres
    /// (GDI+-compatible offset) so straight scales of clean integer-aspect pages land on
    /// a GDI+-identical pixel grid.
    /// </summary>
    private static RgbaBuffer ResampleBilinear(RgbaBuffer src, int dstW, int dstH)
    {
        var dst = new byte[dstW * dstH * 4];
        var xScale = (double)src.Width / dstW;
        var yScale = (double)src.Height / dstH;

        for (var y = 0; y < dstH; y++)
        {
            var sy = (y + 0.5) * yScale - 0.5;
            if (sy < 0) sy = 0;
            if (sy > src.Height - 1) sy = src.Height - 1;
            var iy = (int)sy;
            var fy = sy - iy;
            var iy2 = Math.Min(iy + 1, src.Height - 1);

            for (var x = 0; x < dstW; x++)
            {
                var sx = (x + 0.5) * xScale - 0.5;
                if (sx < 0) sx = 0;
                if (sx > src.Width - 1) sx = src.Width - 1;
                var ix = (int)sx;
                var fx = sx - ix;
                var ix2 = Math.Min(ix + 1, src.Width - 1);

                // Four RGBA corner samples.
                var p00 = (iy * src.Width + ix) * 4;
                var p10 = (iy * src.Width + ix2) * 4;
                var p01 = (iy2 * src.Width + ix) * 4;
                var p11 = (iy2 * src.Width + ix2) * 4;

                var w00 = (1 - fx) * (1 - fy);
                var w10 = fx * (1 - fy);
                var w01 = (1 - fx) * fy;
                var w11 = fx * fy;

                var di = (y * dstW + x) * 4;
                for (var c = 0; c < 4; c++)
                {
                    dst[di + c] = (byte)(src.Data[p00 + c] * w00 + src.Data[p10 + c] * w10 +
                                         src.Data[p01 + c] * w01 + src.Data[p11 + c] * w11);
                }
            }
        }

        return new RgbaBuffer(dst, dstW, dstH);
    }
}
