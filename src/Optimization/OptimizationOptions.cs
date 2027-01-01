namespace Aspose.Pdf.Optimization;

/// <summary>
/// Class which describes document optimization algorithm. Instance of this class may be
/// used as parameter of <c>OptimizeResources()</c> method.
/// </summary>
public class OptimizationOptions
{
    /// <summary>Creates optimization options with their default values.</summary>
    public OptimizationOptions() { }

    /// <summary>Eliminate unreferenced document objects.</summary>
    public bool RemoveUnusedObjects { get; set; } = true;

    /// <summary>Delete unused resources from the document.</summary>
    public bool RemoveUnusedStreams { get; set; } = true;

    /// <summary>Consolidate duplicate resource streams into single objects.</summary>
    public bool LinkDuplicateStreams { get; set; } = true;

    /// <summary>Pack PDF objects into Object Streams (PDF 1.5+ /ObjStm) with compression: the
    /// next save writes its small objects into compressed object streams and a cross-reference
    /// stream, even when the source had none.</summary>
    public bool CompressObjects { get; set; }

    /// <summary>Compress every content stream with Flate. Every stream the document writes without a filter is
    /// Flate-compressed when it is saved (when that makes it smaller), whatever this says; set, it also has an
    /// optimization deflate again the content streams another program deflated more weakly, as linking the
    /// duplicate streams does.</summary>
    public bool CompressAllContentStreams { get; set; }

    /// <summary>Maximum image resolution; higher resolution images are scaled down.
    /// Note: the public API spells this 'MaxResoultion' (a typo retained
    /// for source compatibility). Forwards to
    /// <see cref="ImageCompressionOptions.MaxResolution"/>.</summary>
    public int MaxResoultion
    {
        get => ImageCompressionOptions.MaxResolution;
        set => ImageCompressionOptions.MaxResolution = value;
    }

    /// <summary>Allow reusing page content streams across identical pages.
    /// Stored only; page-content deduplication is not currently implemented.</summary>
    public bool AllowReusePageContent { get; set; }

    /// <summary>Remove font embedding from Standard-14 fonts (built into PDF viewers).</summary>
    public bool UnembedFonts { get; set; }

    /// <summary>Convert fonts into subsets (remove unused glyphs).</summary>
    public bool SubsetFonts { get; set; }

    /// <summary>Strip page-piece information and other private (application-specific)
    /// information from the document: the /PieceInfo of pages, forms and the other objects
    /// below the catalog.</summary>
    public bool RemovePrivateInfo { get; set; }

    /// <summary>Image-compression sub-options.</summary>
    public ImageCompressionOptions ImageCompressionOptions { get; } = new();

    /// <summary>Resize images that exceed <see cref="MaxResoultion"/>. Forwards to
    /// <see cref="ImageCompressionOptions.ResizeImages"/>.</summary>
    public bool ResizeImages
    {
        get => ImageCompressionOptions.ResizeImages;
        set => ImageCompressionOptions.ResizeImages = value;
    }

    /// <summary>Specifies the encoder used for image processing. Forwards to
    /// <see cref="ImageCompressionOptions.Encoding"/>.</summary>
    public ImageEncoding ImageEncoding
    {
        get => ImageCompressionOptions.Encoding;
        set => ImageCompressionOptions.Encoding = value;
    }

    // ---- Internal optimization knobs ----
    // Read by Document.OptimizeResources() and the in-tree tests
    // (which see internals via [InternalsVisibleTo]).

    internal bool CompressImages
    {
        get => ImageCompressionOptions.CompressImages;
        set => ImageCompressionOptions.CompressImages = value;
    }

    internal int ImageQuality
    {
        get => ImageCompressionOptions.ImageQuality;
        set => ImageCompressionOptions.ImageQuality = value;
    }

    // The resolution images are downsampled to; 0 unless compression and resizing are both on.
    internal int MaxImageDpi => ImageCompressionOptions.ResizeResolution;

    internal bool ConvertImagesToGrayscale { get; set; }

    internal bool RemoveDuplicateImages { get; set; }

    internal bool SubsetEmbeddedFonts { get; set; }

    internal bool RemoveMetadata { get; set; }

    // The no-arg OptimizeResources() collapses content-identical images (same decoded
    // pixels and soft mask): duplicate streams that differ only in their compressed
    // bytes must still merge to one object.
    internal static OptimizationOptions Default => new() { RemoveDuplicateImages = true };

    /// <summary>Factory returning an optimization strategy with all non-destructive
    /// options enabled.</summary>
    public static OptimizationOptions All() => new()
    {
        RemoveUnusedObjects = true,
        RemoveUnusedStreams = true,
        LinkDuplicateStreams = true,
        CompressImages = true,
        ImageQuality = 50,
        ResizeImages = true,
        MaxResoultion = 150,
        ConvertImagesToGrayscale = true,
        RemoveDuplicateImages = true,
        UnembedFonts = true,
        SubsetFonts = true,
        SubsetEmbeddedFonts = true,
        RemoveMetadata = true,
    };
}

/// <summary>Strategy version for image compression. All values are treated
/// the same; the property is stored for API compatibility.</summary>
public enum ImageCompressionVersion
{
    /// <summary>Standard algorithm. Default value.</summary>
    Standard = 0,
    /// <summary>Improved algorithm faster then standard but applicable not for all cases.</summary>
    Fast = 2,
    /// <summary>Use fast algorithm when possible and standard for other cases. May be
    /// slower then "Fast" but may produce better compression.</summary>
    Mixed = 3,
}

/// <summary>How image streams are re-encoded during optimization.
/// Stored only; images are not currently re-encoded.</summary>
public enum ImageEncoding
{
    /// <summary>Don't change encoding.</summary>
    Unchanged = 0,
    /// <summary>JPEG (DCT) encoding.</summary>
    Jpeg = 1,
    /// <summary>Flate encoding.</summary>
    Flate = 2,
    /// <summary>JPEG2000 (JPX) encoding.</summary>
    Jpeg2000 = 3,
}
