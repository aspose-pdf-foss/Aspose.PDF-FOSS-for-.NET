using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;

namespace Aspose.Pdf;

public sealed partial class Document
{
    /// <summary>The density the flattened parts of a page are drawn at, in pixels per inch.</summary>
    private const int FlattenDpi = 300;

    /// <summary>How many pixels a flattened part reaches past the pixels transparency changed.</summary>
    private const int FlattenMargin = 2;

    private const int RgbChannels = 3;
    private const int OpaqueSample = 255;

    /// <summary>One entry of a dictionary as transparency wrote it and as an opaque page has it
    /// (null = the entry is absent).</summary>
    private sealed record TransparencyEdit(PdfDictionary Dict, string Key, PdfObject? Before, PdfObject? After);

    /// <summary>The content of a form as it was and as it is with its paints through transparency taken out.</summary>
    private sealed record FormRewrite(PdfStream Form, byte[] Before, byte[] After);

    /// <summary>What the flattening withdraws: entries of dictionaries and the content of forms. Pages share
    /// both, so all of it is withdrawn and restored together while the pages are drawn one by one.</summary>
    private sealed class TransparencyJournal
    {
        private readonly List<TransparencyEdit> _edits = new();
        private readonly HashSet<(PdfDictionary Dict, string Key)> _known = new();

        public Dictionary<PdfStream, FormRewrite> Forms { get; } = new(ReferenceEqualityComparer.Instance);

        public void Add(PdfDictionary dict, string key, PdfObject? after)
        {
            if (_known.Add((dict, key))) _edits.Add(new TransparencyEdit(dict, key, dict.Get(key), after));
        }

        public void Apply(bool withdraw)
        {
            foreach (var edit in _edits)
            {
                var value = withdraw ? edit.After : edit.Before;
                if (value is null) edit.Dict.Remove(edit.Key);
                else edit.Dict.Set(edit.Key, value);
            }
            foreach (var form in Forms.Values) form.Form.ReplaceData(withdraw ? form.After : form.Before);
        }
    }

    /// <summary>
    /// Restate the transparency of every page in opaque graphics, the page looking as it did:
    /// what is painted through constant alpha, a blend mode or a soft mask leaves the content -
    /// paths and pictures are dropped, text is kept in the invisible mode, so it is still found
    /// and extracted - the graphics states, images, forms and pages state no transparency any
    /// more, and wherever the page would now look different, the look it had is drawn over it as
    /// an opaque picture at 300 pixels per inch, cut by a stencil to the pixels that changed.
    /// Text and drawings transparency did not touch stay as they are. Annotations keep their
    /// appearances - <see cref="Flatten()"/> first draws them into the pages.
    /// </summary>
    public void FlattenTransparency()
    {
        // Paint under an alpha of 0 shows nothing: it is taken out of the content while the
        // alpha is still stated, so that it cannot show once the alpha is gone.
        var hidden = new HashSet<(PdfDictionary Form, PdfDictionary Resources)>();
        var journal = new TransparencyJournal();
        var transparentPages = new List<(Page Page, byte[]? Content)>();
        foreach (var page in Pages)
        {
            try { SuppressAlphaZeroPaint(page, hidden); }
            catch (Exception) { /* content that cannot be read stays as it is */ }
            var resources = SoftwarePageRenderer.ResolveInheritedPageResources(page.Dict, _reader);
            if (!CollectTransparencyEdits(resources, journal, new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance))) continue;
            byte[]? content = null;
            try { content = ContentWithoutTransparentPaints(page, resources!, journal); }
            catch (Exception) { /* content that cannot be read stays; the picture covers what it paints */ }
            transparentPages.Add((page, content));
        }

        // The states and forms are shared between pages, so each page is drawn as it was while
        // they all still stand, and as it is without them while they are all withdrawn.
        foreach (var (page, content) in transparentPages)
        {
            RgbaBuffer before, after;
            try
            {
                before = RenderWithoutAnnotations(page);
                if (content is not null) page.SetContentStream(content);
                journal.Apply(withdraw: true);
                try { after = RenderWithoutAnnotations(page); }
                finally { journal.Apply(withdraw: false); }
            }
            catch (Exception)
            {
                // A page that cannot be drawn gets no picture: its transparency is withdrawn all the same.
                continue;
            }
            DrawFlattenedPart(page, before, after);
        }

        journal.Apply(withdraw: true);
        foreach (var page in Pages)
            if (_reader.ResolveDict(page.Dict.Get("Group")) is { } group && group.GetName("S") == "Transparency")
                page.Dict.Remove("Group");
    }

    /// <summary>The page's content with every paint through transparency taken out, or null when it
    /// holds none; the forms it draws are read the same way and their new content goes to the journal.</summary>
    private byte[]? ContentWithoutTransparentPaints(Page page, PdfDictionary resources, TransparencyJournal journal)
    {
        if (page.GetContentStreamBytes() is not { Length: > 0 } content) return null;
        var forms = new List<(PdfStream form, byte[] bytes)>();
        var rewritten = ScanTransparentPaints(content, resources, new List<double[]>(), forms, recolor: false, flatten: true);
        foreach (var (form, bytes) in forms)
        {
            if (journal.Forms.ContainsKey(form)) continue;
            // The form is kept decoded from here on: its filters leave its dictionary for good.
            var decoded = _reader.DecodeStream(form);
            form.ReplaceData(decoded);
            form.Dict.Remove("Filter");
            form.Dict.Remove("DecodeParms");
            form.Dict.Set("Length", new PdfInteger(decoded.Length));
            journal.Forms[form] = new FormRewrite(form, decoded, bytes);
        }
        return rewritten;
    }

    /// <summary>Whether the text about to be shown paints through transparency: under a blend mode or a soft
    /// mask, or with its fill or stroke - whichever its rendering mode paints - under a fractional alpha.</summary>
    private static bool TextPaintsThroughTransparency(TransparentScanState tp)
        => (tp.blend != "Normal" && tp.blend != "Compatible") || tp.softMask
           || (PaintsFill(tp.textRender) && tp.fillA is > 0 and < 1)
           || (PaintsStroke(tp.textRender) && tp.strokeA is > 0 and < 1);

    /// <summary>Text painted through transparency is shown in the invisible mode instead, the mode restored
    /// after it by the caller. The clipping modes are left alone: they add to the clip whatever they paint.</summary>
    private static bool HideFlattenedText(TransparentScanState tp)
    {
        if (tp.textRender > FillStrokeTextMode || !TextPaintsThroughTransparency(tp)) return false;
        tp.output.Insert(tp.operandStart, $" {InvisibleTextMode} Tr ");
        tp.changed = true;
        return true;
    }

    /// <summary>The operator being read is taken out of the content with its operands.</summary>
    private static string DropFlattenedOperator(TransparentScanState tp)
    {
        tp.output.Length = tp.operandStart;
        tp.changed = true;
        return string.Empty;
    }

    /// <summary>An XObject drawn while flattening: an image leaves the content when it is drawn through
    /// transparency or carries a soft mask; a form is read for its own paints under the state it is drawn
    /// in, and leaves the content whole when it is drawn under a soft mask.</summary>
    /// <returns>The operator's replacement text, or null when it is written through unchanged.</returns>
    private string? FlattenXObjectOperator(TransparentScanState tp, PdfDictionary resources, List<double[]> regions,
        List<(PdfStream form, byte[] bytes)> formRewrites, HashSet<PdfStream> visited, double fillScale, double strokeScale)
    {
        var xobjects = _reader.ResolveDict(resources.Get("XObject"));
        if (tp.lastName is null || xobjects is null || _reader.ResolveStream(xobjects.Get(tp.lastName)) is not { } xobject) return null;
        if (xobject.Dict.GetName("Subtype") != "Form")
        {
            var masked = xobject.Dict.ContainsKey("SMask") || _reader.Resolve(xobject.Dict.Get("SMaskInData")) is PdfInteger { Value: not 0 };
            return masked || Transparent(tp) ? DropFlattenedOperator(tp) : null;
        }
        if (tp.softMask) return DropFlattenedOperator(tp);
        if (!visited.Add(xobject)) return null;
        byte[] data;
        try { data = _reader.DecodeStream(xobject); }
        catch (Exception) { return null; }
        if (data.Length == 0) return null;

        var formResources = _reader.ResolveDict(xobject.Dict.Get("Resources")) ?? resources;
        var matrix = tp.ctm;
        if (_reader.Resolve(xobject.Dict.Get("Matrix")) is PdfArray { Count: 6 } m)
            matrix = tp.ctm.Concat(new SimMatrix(Num(m[0]), Num(m[1]), Num(m[2]), Num(m[3]), Num(m[4]), Num(m[5])));
        // A group form's result is drawn at the alpha in force here, so its own states scale by it.
        var isGroup = xobject.Dict.Get("Group") is not null;
        var inner = ScanTransparentPaintsCore(data, formResources, regions, formRewrites, matrix, tp.fillA, tp.strokeA, tp.blend, visited,
            isGroup ? tp.fillA : fillScale, isGroup ? tp.strokeA : strokeScale, recolor: false, flatten: true);
        if (inner is not null) formRewrites.Add((xobject, inner));
        return null;
    }

    /// <summary>The page's content as the built-in renderer draws it, its annotations left out:
    /// they stay annotations, and must not be drawn into the page a second time.</summary>
    private static RgbaBuffer RenderWithoutAnnotations(Page page)
    {
        var annotations = page.Dict.Get("Annots");
        if (annotations is not null) page.Dict.Remove("Annots");
        try { return new SoftwarePageRenderer().RenderPage(page, FlattenDpi); }
        finally { if (annotations is not null) page.Dict.Set("Annots", annotations); }
    }

    /// <summary>What transparency states in the graphics states, images, forms and patterns reachable
    /// from <paramref name="resources"/>, each with the opaque entry that takes its place.</summary>
    private bool CollectTransparencyEdits(PdfDictionary? resources, TransparencyJournal edits, HashSet<PdfDictionary> visited)
    {
        if (resources is null || !visited.Add(resources)) return false;
        var found = false;

        if (_reader.ResolveDict(resources.Get("ExtGState")) is { } states)
            foreach (var key in states.Keys)
                if (_reader.ResolveDict(states.Get(key)) is { } state && visited.Add(state))
                    found |= CollectGraphicsStateEdits(state, edits);

        if (_reader.ResolveDict(resources.Get("XObject")) is { } xobjects)
            foreach (var key in xobjects.Keys)
            {
                if (_reader.ResolveStream(xobjects.Get(key)) is not { } xobject || !visited.Add(xobject.Dict)) continue;
                var dict = xobject.Dict;
                if (dict.GetName("Subtype") == "Form")
                {
                    if (_reader.ResolveDict(dict.Get("Group")) is { } group && group.GetName("S") == "Transparency")
                    {
                        edits.Add(dict, "Group", null);
                        found = true;
                    }
                    found |= CollectTransparencyEdits(_reader.ResolveDict(dict.Get("Resources")), edits, visited);
                }
                else
                {
                    if (dict.ContainsKey("SMask"))
                    {
                        edits.Add(dict, "SMask", null);
                        found = true;
                    }
                    if (_reader.Resolve(dict.Get("SMaskInData")) is PdfInteger { Value: not 0 })
                    {
                        edits.Add(dict, "SMaskInData", new PdfInteger(0));
                        found = true;
                    }
                }
            }

        if (_reader.ResolveDict(resources.Get("Pattern")) is { } patterns)
            foreach (var key in patterns.Keys)
            {
                var pattern = _reader.Resolve(patterns.Get(key)) switch
                {
                    PdfStream tile => tile.Dict,
                    PdfDictionary shaded => shaded,
                    _ => null,
                };
                if (pattern is null || !visited.Add(pattern)) continue;
                if (_reader.ResolveDict(pattern.Get("ExtGState")) is { } patternState && visited.Add(patternState))
                    found |= CollectGraphicsStateEdits(patternState, edits);
                found |= CollectTransparencyEdits(_reader.ResolveDict(pattern.Get("Resources")), edits, visited);
            }
        return found;
    }

    private bool CollectGraphicsStateEdits(PdfDictionary state, TransparencyJournal edits)
    {
        var found = false;
        if (state.Get("SMask") is { } softMask && _reader.Resolve(softMask) is not PdfName { Value: "None" })
        {
            edits.Add(state, "SMask", new PdfName("None"));
            found = true;
        }
        foreach (var alphaKey in new[] { "ca", "CA" })
            if (state.Get(alphaKey) is { } alpha && IsAlphaBelowOne(_reader.Resolve(alpha)))
            {
                edits.Add(state, alphaKey, new PdfInteger(1));
                found = true;
            }
        if (state.Get("BM") is { } blend && _reader.Resolve(blend) is not PdfName { Value: "Normal" or "Compatible" })
        {
            edits.Add(state, "BM", new PdfName("Normal"));
            found = true;
        }
        return found;
    }

    /// <summary>Draw over the page the part of <paramref name="before"/> that <paramref name="after"/>
    /// no longer shows: one opaque picture over the box of the changed pixels, a stencil over it
    /// leaving out every pixel that did not change.</summary>
    private void DrawFlattenedPart(Page page, RgbaBuffer before, RgbaBuffer after)
    {
        if (before.Width != after.Width || before.Height != after.Height) return;
        int width = before.Width, height = before.Height;
        if (ChangedPixels(before, after) is not { } changed) return;
        // The box of the changed pixels, wider by the margin; only it is looked at from here on.
        var left = Math.Max(0, changed.Left - FlattenMargin);
        var top = Math.Max(0, changed.Top - FlattenMargin);
        int partWidth = Math.Min(width - 1, changed.Right + FlattenMargin) - left + 1;
        int partHeight = Math.Min(height - 1, changed.Bottom + FlattenMargin) - top + 1;
        var bottom = top + partHeight - 1;
        var part = GrownBy(changed.Pixels, width, left, top, partWidth, partHeight, FlattenMargin);

        // The picture: the page as it was, white where the stencil leaves it out. The stencil:
        // one bit a pixel, a row to a whole byte, 1 where the picture is not painted.
        var samples = new byte[partWidth * partHeight * RgbChannels];
        var stencilRow = (partWidth + BitsPerByte - 1) / BitsPerByte;
        var stencil = new byte[stencilRow * partHeight];
        for (var y = 0; y < partHeight; y++)
            for (var x = 0; x < partWidth; x++)
            {
                var pixel = (top + y) * width + left + x;
                var target = (y * partWidth + x) * RgbChannels;
                if (!part[y * partWidth + x])
                {
                    samples[target] = samples[target + 1] = samples[target + 2] = OpaqueSample;
                    stencil[y * stencilRow + x / BitsPerByte] |= (byte)(HighBit >> (x % BitsPerByte));
                    continue;
                }
                var source = pixel * RgbaChannels;
                var alpha = before.Data[source + RgbChannels];
                for (var channel = 0; channel < RgbChannels; channel++)
                    samples[target + channel] = (byte)((before.Data[source + channel] * alpha + OpaqueSample * (OpaqueSample - alpha)) / OpaqueSample);
            }

        var stencilDict = FlateImageDictionary(partWidth, partHeight);
        stencilDict.Set("ImageMask", PdfBoolean.True);
        stencilDict.Set("BitsPerComponent", new PdfInteger(1));
        var picture = FlateImageDictionary(partWidth, partHeight);
        picture.Set("ColorSpace", new PdfName("DeviceRGB"));
        picture.Set("BitsPerComponent", new PdfInteger(BitsPerByte));
        picture.Set("Mask", new PdfStream(stencilDict, IO.Filters.ManagedDeflater.DeflateSamples(stencil)));
        var name = RegisterFlattenedPart(page, new PdfStream(picture, IO.Filters.ManagedDeflater.DeflateSamples(samples)));

        // The content is closed in q/Q before the picture: a transform it leaves open would move the picture.
        var scale = (double)PointsPerInch / FlattenDpi;
        var shownHeight = page.RotationQuarter is 90 or 270 ? SoftwarePageRenderer.EffectiveCropRect(page).Width : SoftwarePageRenderer.EffectiveCropRect(page).Height;
        var place = FlattenedPartMatrix(page, left * scale, shownHeight - (bottom + 1) * scale, partWidth * scale, partHeight * scale);
        var draw = "\nQ\nq\n" + string.Join(" ", place.Select(v => v.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture))) + " cm\n/" + name + " Do\nQ\n";
        var content = page.GetContentStreamBytes() ?? Array.Empty<byte>();
        page.SetContentStream(Combine(Compat.Latin1.GetBytes("q\n"), Combine(content, Compat.Latin1.GetBytes(draw))));
    }

    private static PdfDictionary FlateImageDictionary(int width, int height)
    {
        var dict = new PdfDictionary();
        dict.Set("Type", new PdfName("XObject"));
        dict.Set("Subtype", new PdfName("Image"));
        dict.Set("Width", new PdfInteger(width));
        dict.Set("Height", new PdfInteger(height));
        dict.Set("Filter", new PdfName("FlateDecode"));
        return dict;
    }

    /// <summary>The pixels the two renders of a page disagree on, with their box, or null when they agree everywhere.</summary>
    private static (bool[] Pixels, int Left, int Top, int Right, int Bottom)? ChangedPixels(RgbaBuffer before, RgbaBuffer after)
    {
        bool[]? changed = null;
        int width = before.Width, left = width, top = before.Height, right = -1, bottom = -1;
        byte[] a = before.Data, b = after.Data;
        for (int pixel = 0, i = 0; i + RgbChannels < a.Length; pixel++, i += RgbaChannels)
        {
            if (a[i] == b[i] && a[i + 1] == b[i + 1] && a[i + 2] == b[i + 2] && a[i + RgbChannels] == b[i + RgbChannels]) continue;
            changed ??= new bool[width * before.Height];
            changed[pixel] = true;
            int x = pixel % width, y = pixel / width;
            if (x < left) left = x;
            if (x > right) right = x;
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }
        return changed is null ? null : (changed, left, top, right, bottom);
    }

    /// <summary>The pixels of a box of the page that lie within <paramref name="margin"/> pixels of a set
    /// one, across and down: grown along the rows, then along the columns. The result is the box's own, row by row.</summary>
    private static bool[] GrownBy(bool[] pixels, int pageWidth, int left, int top, int width, int height, int margin)
    {
        var rows = new bool[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (!pixels[(top + y) * pageWidth + left + x]) continue;
                for (var g = Math.Max(0, x - margin); g <= Math.Min(width - 1, x + margin); g++) rows[y * width + g] = true;
            }
        var grown = new bool[rows.Length];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (!rows[y * width + x]) continue;
                for (var g = Math.Max(0, y - margin); g <= Math.Min(height - 1, y + margin); g++) grown[g * width + x] = true;
            }
        return grown;
    }

    /// <summary>The matrix that sets a picture on the page where the render shows it: the box is given
    /// in points from the left and the bottom of the page as shown, the matrix in the page's own
    /// space - its crop box, turned back by its rotation.</summary>
    private static double[] FlattenedPartMatrix(Page page, double x, double y, double width, double height)
    {
        var crop = SoftwarePageRenderer.EffectiveCropRect(page);
        return page.RotationQuarter switch
        {
            90 => new[] { 0, width, -height, 0, crop.LLX + crop.Width - y, crop.LLY + x },
            180 => new[] { -width, 0, 0, -height, crop.LLX + crop.Width - x, crop.LLY + crop.Height - y },
            270 => new[] { 0, -width, height, 0, crop.LLX + y, crop.LLY + crop.Height - x },
            _ => new[] { width, 0, 0, height, crop.LLX + x, crop.LLY + y },
        };
    }

    /// <summary>Name the picture in the page's own resources: resources the page takes from the page
    /// tree are restated on the page first, so that the other pages do not get the name.</summary>
    private string RegisterFlattenedPart(Page page, PdfStream picture)
    {
        var resources = _reader.ResolveDict(page.Dict.Get("Resources"));
        if (resources is null)
        {
            resources = new PdfDictionary();
            if (SoftwarePageRenderer.ResolveInheritedPageResources(page.Dict, _reader) is { } inherited)
                foreach (var key in inherited.Keys) resources.Set(key, inherited.Get(key)!);
        }
        page.Dict.Set("Resources", resources);
        var xobjects = new PdfDictionary();
        if (_reader.ResolveDict(resources.Get("XObject")) is { } held)
            foreach (var key in held.Keys) xobjects.Set(key, held.Get(key)!);
        resources.Set("XObject", xobjects);
        var name = "Flat0";
        for (var counter = 1; xobjects.ContainsKey(name); counter++) name = $"Flat{counter}";
        xobjects.Set(name, picture);
        return name;
    }
}
