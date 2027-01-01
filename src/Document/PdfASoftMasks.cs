using Aspose.Pdf.Core;

namespace Aspose.Pdf;

public sealed partial class Document
{
    private const int EightBitSamples = 8;
    private const int OneBitSamples = 1;
    private const int FullAlpha = 255;

    /// <summary>The least alpha a stencil mask paints, of 255: alphas 0 to 29 are
    /// masked out, 30 and up paint.</summary>
    private const int StencilLeastAlpha = 30;

    /// <summary>
    /// ISO 19005-1 clause 6.4: an image carries no /SMask. A soft mask that is all or nothing
    /// says the same as a hard one, so it is restated exactly: one fully opaque throughout
    /// goes, and one of only opaque and clear samples becomes a one-bit /Mask (a set bit masks
    /// the sample out), which part 1 admits; a decode of [1 0] reads each sample's alpha the other way. A mask
    /// with partial alpha is left as it is: no restatement would draw it the same, unless
    /// <paramref name="cutPartialAlpha"/> (the conversion strips what part 1 cannot keep), when the image
    /// <paramref name="imageStream"/> is drawn over white - the page it stands on - each sample by its alpha, and a
    /// clear sample masked out; an image whose samples are not read so is cut instead, a sample at least half opaque
    /// drawn and any other masked out. A sample of an alpha under <paramref name="leastPaintedAlpha"/> is masked out
    /// with the clear ones. Returns whether a partial alpha was settled.
    /// </summary>
    private bool ReplacePartOneSoftMask(PdfDictionary image, bool cutPartialAlpha = false, PdfStream? imageStream = null,
        int leastPaintedAlpha = 1)
    {
        if (_reader.ResolveStream(image.Get("SMask")) is not { } mask) return false;
        if (MaskDecodeInverts(mask.Dict) is not { } inverts) return false;
        var matte = _reader.Resolve(mask.Dict.Get("Matte")) as PdfArray;
        int width = (int)mask.Dict.GetInt("Width"), height = (int)mask.Dict.GetInt("Height");
        var bpc = (int)mask.Dict.GetInt("BitsPerComponent");
        if (width <= 0 || height <= 0 || bpc is not (EightBitSamples or OneBitSamples)) return false;
        if (SampleBytes(mask, width, height, 1) is not { } samples) return false;

        var rowBytes = StencilRowBytes(width);
        var alphas = new byte[width * height];
        var partial = false;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var at = bpc == EightBitSamples ? y * width + x : y * rowBytes + x / 8;
                if (at >= samples.Length) return false;
                var alpha = bpc == EightBitSamples ? samples[at] : (samples[at] >> (7 - x % 8) & 1) == 1 ? FullAlpha : 0;
                if (inverts) alpha = FullAlpha - alpha;
                alphas[y * width + x] = (byte)alpha;
                partial |= alpha is not (0 or FullAlpha);
            }
        if (partial && !cutPartialAlpha) return false;
        // What is masked out is not drawn: its samples keep the image's own colours.
        if (partial)
            for (var i = 0; i < alphas.Length; i++)
                if (alphas[i] < leastPaintedAlpha) alphas[i] = 0;
        if (partial && !(imageStream is not null && DrawOverWhite(imageStream, alphas, width, height, matte)))
            for (var i = 0; i < alphas.Length; i++)
                alphas[i] = alphas[i] * 2 >= FullAlpha ? (byte)FullAlpha : (byte)0;

        MaskClearSamples(image, alphas, width, height);
        return partial;
    }

    private static int StencilRowBytes(int width) => (width + 7) / 8;

    /// <summary>Gives an image, in place of its soft mask, the one-bit /Mask that masks its clear samples out - none
    /// when no sample is clear.</summary>
    private static void MaskClearSamples(PdfDictionary image, byte[] alphas, int width, int height)
    {
        var rowBytes = StencilRowBytes(width);
        var bits = new byte[rowBytes * height];
        var opaque = true;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (alphas[y * width + x] != 0) continue;
                opaque = false;
                bits[y * rowBytes + x / 8] |= (byte)(0x80 >> (x % 8));
            }

        image.Remove("SMask");
        image.Remove("Mask"); // a soft mask overrides it
        if (opaque) return;
        var stencil = new PdfDictionary();
        stencil.Set("Type", new PdfName("XObject"));
        stencil.Set("Subtype", new PdfName("Image"));
        stencil.Set("Width", new PdfInteger(width));
        stencil.Set("Height", new PdfInteger(height));
        stencil.Set("ImageMask", PdfBoolean.True);
        stencil.Set("BitsPerComponent", new PdfInteger(OneBitSamples));
        image.Set("Mask", new PdfStream(stencil, bits));
    }

    /// <summary>Whether a mask's /Decode reads its samples the other way: false for none or [0 1], true for
    /// [1 0], null for any other.</summary>
    private bool? MaskDecodeInverts(PdfDictionary mask)
    {
        if (mask.Get("Decode") is null) return false;
        if (_reader.Resolve(mask.Get("Decode")) is not PdfArray { Count: 2 } decode) return null;
        return (MaskNumber(decode[0]), MaskNumber(decode[1])) switch
        {
            (0, 1) => false,
            (1, 0) => true,
            _ => null,
        };
    }

    /// <summary>The samples of an image or a mask: its data through its filters, a JPEG or a JPEG 2000 its last one
    /// leaves decoded - null when it is not of <paramref name="width"/> by <paramref name="height"/> samples of
    /// <paramref name="components"/> components, or the data does not decode.</summary>
    private byte[]? SampleBytes(PdfStream stream, int width, int height, int components)
    {
        try
        {
            var data = _reader.DecodeStream(stream);
            var filter = _reader.Resolve(stream.Dict.Get("Filter"));
            var last = filter is PdfArray { Count: > 0 } chain ? _reader.Resolve(chain[chain.Count - 1]) : filter;
            if (last is PdfName { Value: "JPXDecode" })
                return IO.Filters.JpxDecoder.TryDecode(data) is (var jpx, var jpxWidth, var jpxHeight, var jpxComponents)
                    && jpxWidth == width && jpxHeight == height && jpxComponents == components ? jpx : null;
            if (last is not PdfName { Value: "DCTDecode" or "DCT" }) return data;
            var (pixels, jpegWidth, jpegHeight, jpegComponents) = IO.Filters.JpegDecoder.Decode(data);
            return jpegWidth == width && jpegHeight == height && jpegComponents == components ? pixels : null;
        }
        catch { return null; }
    }

    /// <summary>The components of a grey or RGB image, calibrated or not, an ICC profile's by its count; 0 for
    /// another colour space.</summary>
    private int ColourComponents(PdfDictionary image) => _reader.Resolve(image.Get("ColorSpace")) switch
    {
        PdfName { Value: "DeviceGray" } => 1,
        PdfName { Value: "DeviceRGB" } => 3,
        PdfArray { Count: 2 } grey when grey[0] is PdfName { Value: "CalGray" } => 1,
        PdfArray { Count: 2 } rgb when rgb[0] is PdfName { Value: "CalRGB" } => 3,
        PdfArray { Count: 2 } icc when icc[0] is PdfName { Value: "ICCBased" }
            => (int)(_reader.ResolveStream(icc[1])?.Dict.GetInt("N", 0) ?? 0),
        _ => 0,
    };

    private static double? MaskNumber(PdfObject? value) => value switch
    {
        PdfInteger integer => integer.Value,
        PdfReal real => real.Value,
        _ => null,
    };

    /// <summary>Draws an eight-bit grey or RGB image of the mask's size over white by the alpha of each sample,
    /// a colour premultiplied by <paramref name="matte"/> first freed of it, and stores the samples. False, the
    /// image as it was, when its samples are not read so.</summary>
    private bool DrawOverWhite(PdfStream image, byte[] alphas, int width, int height, PdfArray? matte)
    {
        var dict = image.Dict;
        if (dict.GetInt("Width") != width || dict.GetInt("Height") != height
            || dict.GetInt("BitsPerComponent", EightBitSamples) != EightBitSamples || dict.Get("Decode") is not null) return false;
        var components = ColourComponents(dict);
        if (components is not (1 or 3)) return false;
        if (matte is not null && matte.Count != components) return false;
        if (SampleBytes(image, width, height, components) is not { } samples || samples.Length < width * height * components)
            return false;

        var drawn = new byte[width * height * components];
        for (var pixel = 0; pixel < width * height; pixel++)
        {
            int alpha = alphas[pixel];
            for (int k = 0, at = pixel * components; k < components; k++, at++)
            {
                int colour = samples[at];
                if (alpha is 0 or FullAlpha) { drawn[at] = (byte)colour; continue; }
                if (MaskNumber(matte?[k]) is { } m)
                {
                    var ground = m * FullAlpha;
                    colour = (int)Compat.Clamp(Math.Round(ground + (colour - ground) * FullAlpha / alpha), 0, FullAlpha);
                }
                drawn[at] = (byte)((colour * alpha + FullAlpha * (FullAlpha - alpha) + FullAlpha / 2) / FullAlpha);
            }
        }
        var data = IO.Filters.ManagedDeflater.DeflateSamples(drawn);
        dict.Set("Filter", new PdfName("FlateDecode"));
        dict.Remove("DecodeParms");
        dict.Set("Length", new PdfInteger(data.Length));
        image.ReplaceData(data);
        return true;
    }

    // The resource categories whose entries may paint an image: XObjects (an image, or a form holding one) and
    // tiling patterns (a cell holding one).
    private static readonly string[] ImagePaintingCategories = ["XObject", "Pattern"];

    /// <summary>
    /// ISO 19005-1 clause 6.4 over every image a page can draw, the ones inside forms and pattern cells included: a
    /// soft mask that says the same as a hard one is restated (see <see cref="ReplacePartOneSoftMask"/>); when the
    /// conversion strips what part 1 cannot keep, an image a page draws takes the page's colours into its samples of
    /// partial alpha, and one of partial alpha the page drawing gives no colours for is restated too; a resource no content of its page
    /// names, holding an image that keeps its soft mask, goes, which draws nothing differently; and an image that
    /// keeps a soft mask where it is drawn is a problem the conversion does not repair. A caller that asks for
    /// stencil masks (<see cref="ConvertSoftMaskAction.ConvertToStencilMask"/>) gets one for every soft mask, whatever
    /// the conversion strips: the image drawn over white by its alpha and its faintest samples masked out, as the
    /// reference writes it, and no image redrawn from the page.
    /// </summary>
    private void SettlePartOneSoftMasks(PdfAConvertState pa)
    {
        // Pages may hold resource dictionaries of their own that share one category dictionary, so the names the
        // pages draw are gathered per category dictionary: an entry goes only when no page sharing it names it.
        // Stripping, an image a page draws through a mask of partial alpha is drawn over what lies beneath it, as a
        // PDF/X conversion does, its clear samples masked out; a grey or an indexed one becomes RGB. One a
        // hard mask says the same for is restated first and keeps its data.
        // A pattern's cell is drawn once a tile, so only the images the page and its forms draw are baked.
        var toStencil = pa.options.ConvertSoftMaskAction == ConvertSoftMaskAction.ConvertToStencilMask;
        if (pa.strip && !toStencil && PdfAOutputIntentIsRgb())
            foreach (var page in Pages)
                try
                {
                    var drawn = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
                    if (ResolveInheritedResources(page.Dict) is { } pageResources) CollectXObjectImages(pageResources, drawn, []);
                    foreach (var image in drawn) ReplacePartOneSoftMask(image);
                    if (drawn.Count > 0) BakeSoftMaskedImages(page, drawn);
                }
                catch { /* a page that does not render: its images are settled below */ }

        var used = new Dictionary<PdfDictionary, HashSet<string>?>(ReferenceEqualityComparer.Instance);
        foreach (var page in Pages)
        {
            if (ResolveInheritedResources(page.Dict) is not { } resources) continue;
            var content = page.GetContentStreamBytes();
            HashSet<string>? names = null; // nothing to read the uses from: every entry stays
            if (content is { Length: > 0 })
            {
                names = new HashSet<string>(StringComparer.Ordinal);
                CollectContentResourceNames(content, resources, names, new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance));
            }
            foreach (var category in ImagePaintingCategories)
            {
                if (_reader.ResolveDict(resources.Get(category)) is not { } entries) continue;
                if (names is null) used[entries] = null;
                else if (!used.TryGetValue(entries, out var union)) used[entries] = new HashSet<string>(names, StringComparer.Ordinal);
                else union?.UnionWith(names);
            }
        }

        var reported = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var cut = new List<PdfDictionary>();
        foreach (var (entries, names) in used)
            foreach (var key in entries.Keys.ToList())
            {
                var masked = SoftMaskedImages(_reader.Resolve(entries.Get(key)), pa.strip || toStencil, cut,
                    new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance), toStencil ? StencilLeastAlpha : 1);
                if (masked.Count == 0) continue;
                if (names is not null && !names.Contains(key))
                {
                    entries.Remove(key);
                    continue;
                }
                foreach (var image in masked.Where(reported.Add))
                    pa.options.ConversionLog.Add(new Optimization.PdfAViolation
                    {
                        Rule = "SoftMask",
                        Clause = "6.4",
                        Description = "An XObject dictionary shall not contain the SMask key",
                        Convertable = false,
                    });
            }
        if (cut.Count > 0)
            pa.options.ConversionLog.Add(new Optimization.PdfAViolation
            {
                Rule = "SoftMask",
                Clause = "6.4",
                Description = "An XObject dictionary shall not contain the SMask key",
                Convertable = true,
            });
    }

    /// <summary>Adds the images of <paramref name="resources"/>' XObjects and of the forms among them to
    /// <paramref name="images"/>.</summary>
    private void CollectXObjectImages(PdfDictionary resources, HashSet<PdfDictionary> images, HashSet<PdfDictionary> visited)
    {
        if (!visited.Add(resources) || _reader.ResolveDict(resources.Get("XObject")) is not { } xobjects) return;
        foreach (var key in xobjects.Keys)
        {
            if (_reader.Resolve(xobjects.Get(key)) is not PdfStream xobject) continue;
            if (xobject.Dict.GetName("Subtype") == "Image") images.Add(xobject.Dict);
            else if (_reader.ResolveDict(xobject.Dict.Get("Resources")) is { } formResources)
                CollectXObjectImages(formResources, images, visited);
        }
    }

    /// <summary>The images <paramref name="entry"/> draws that keep a soft mask once the ones a hard mask restates
    /// are restated: the image itself, or those of the forms and pattern cells it holds. An image whose partial
    /// alpha <paramref name="cutPartialAlpha"/> cuts joins <paramref name="cut"/>.</summary>
    private List<PdfDictionary> SoftMaskedImages(PdfObject? entry, bool cutPartialAlpha, List<PdfDictionary> cut,
        HashSet<PdfDictionary> visited, int leastPaintedAlpha)
    {
        var found = new List<PdfDictionary>();
        if (entry is not PdfStream stream || !visited.Add(stream.Dict)) return found;
        if (stream.Dict.GetName("Subtype") == "Image")
        {
            if (ReplacePartOneSoftMask(stream.Dict, cutPartialAlpha, stream, leastPaintedAlpha)) cut.Add(stream.Dict);
            if (_reader.Resolve(stream.Dict.Get("SMask")) is PdfStream) found.Add(stream.Dict);
            return found;
        }
        if (_reader.ResolveDict(stream.Dict.Get("Resources")) is not { } resources) return found;
        foreach (var category in ImagePaintingCategories)
            if (_reader.ResolveDict(resources.Get(category)) is { } entries)
                foreach (var key in entries.Keys)
                    found.AddRange(SoftMaskedImages(_reader.Resolve(entries.Get(key)), cutPartialAlpha, cut, visited, leastPaintedAlpha));
        return found;
    }
}
