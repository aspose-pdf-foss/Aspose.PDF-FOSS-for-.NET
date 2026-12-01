using System.Linq;
using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Functions;
using Aspose.Pdf.IO;

namespace Aspose.Pdf;

/// <summary>
/// A document's colour restated in process inks, as a print standard that admits only cyan,
/// magenta, yellow, black, grey and spot colours asks: page content, forms, patterns, Type 3
/// glyphs and annotation appearances set their colours in inks; images of RGB samples carry
/// ink samples (a JPEG stays a JPEG, a palette image keeps its indices and gets an ink
/// palette); shadings and spot colours that fall back on RGB fall back on inks; and a
/// calibrated or profiled space of four components or one is named as the device space it is
/// printed in.
///
/// The work is in two rounds, because resources are shared: content is restated first, while
/// every colour-space resource still says what the content meant by it, and the resources -
/// images, colour spaces, shadings - are restated once all content is done.
/// </summary>
internal sealed class ProcessInkConverter
{
    private const int RgbComponents = 3;
    private const int InkComponents = 4;
    private const int LineSamples = 256;        // of a function of one input
    private const int PlaneSamples = 64;        // per input, of a function of two
    private const int SolidSamples = 17;        // per input, of a function of three
    private const int MaxSampledInputs = 3;

    private readonly PdfReader _reader;
    private readonly ProcessInks _inks;
    private readonly Func<PdfStream, PdfObject> _addObject;
    private readonly bool _probe;
    private readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);
    private readonly List<PdfDictionary> _resources = [];
    private readonly List<PdfStream> _images = [];
    private readonly List<PdfDictionary> _shadings = [];

    /// <param name="reader">The document's objects.</param>
    /// <param name="inks">The inks of a colour.</param>
    /// <param name="addObject">Gives a new stream an object of its own and returns the reference to it.</param>
    public ProcessInkConverter(PdfReader reader, ProcessInks inks, Func<PdfStream, PdfObject> addObject)
    {
        _reader = reader;
        _inks = inks;
        _addObject = addObject;
    }

    /// <summary>A reader that changes nothing: it walks the same rounds and only notes, in
    /// <see cref="Found"/>, what a conversion would have had to restate - the way a document
    /// is checked for colour a print standard does not admit.</summary>
    public ProcessInkConverter(PdfReader reader)
        : this(reader, ProcessInks.BuiltIn, stream => stream) => _probe = true;

    /// <summary>What the reader that changes nothing met in RGB (or with a soft mask), each kind once.</summary>
    public List<string> Found { get; } = [];

    /// <summary>What stayed in RGB, each kind once: forms of colour this converter does not restate.</summary>
    public List<string> Left { get; } = [];

    /// <summary>First round for one page: its content, the content its resources reach, and its annotations.</summary>
    public void Page(Page page, PdfDictionary? resources)
    {
        var content = page.GetContentStreamBytes();
        if (content is { Length: > 0 } && Restate(content, resources) is { } restated)
            page.SetContentStream(restated);
        if (resources is not null) Resources(resources);
        if (_reader.Resolve(page.Dict.Get("Annots")) is not PdfArray annots) return;
        foreach (var item in annots)
            if (_reader.ResolveDict(item) is { } annotation) Annotation(annotation, resources);
    }

    /// <summary>First round for the interactive form: its default appearance and default resources.</summary>
    public void Form(PdfDictionary acroForm)
    {
        AppearanceString(acroForm);
        if (_reader.ResolveDict(acroForm.Get("DR")) is { } resources) Resources(resources);
    }

    /// <summary>Second round: every image, colour space and shading the first round reached.</summary>
    public void Finish()
    {
        foreach (var image in _images) Image(image);
        foreach (var resources in _resources)
            if (_reader.ResolveDict(resources.Get("ColorSpace")) is { } spaces)
                foreach (var key in spaces.Keys.ToList())
                    SpaceEntry(spaces, key);
        foreach (var shading in _shadings) Shading(shading);
    }

    // ---- first round: content ----

    private byte[]? Restate(byte[] content, PdfDictionary? resources)
    {
        var spaces = resources is null ? null : _reader.ResolveDict(resources.Get("ColorSpace"));
        var rewriter = new ProcessInkContent(_inks,
            name => spaces is null ? InkSpace.Other : Meaning(spaces.Get(name)),
            (dict, data) => { try { return _reader.DecodeStream(new PdfStream(dict, data)); } catch { return null; } });
        var restated = rewriter.Rewrite(content);
        if (rewriter.LeftRgb) Leave("a colour or an inline image in content");
        if (!_probe) return restated;
        if (restated is not null) Note("a colour or an inline image set in RGB in content");
        return null;
    }

    private void ContentStream(PdfStream stream, PdfDictionary? inherited)
    {
        if (!_seen.Add(stream)) return;
        var resources = _reader.ResolveDict(stream.Dict.Get("Resources")) ?? inherited;
        byte[] content;
        try { content = _reader.DecodeStream(stream); }
        catch { Leave("a content stream that does not decode"); return; }
        if (Restate(content, resources) is { } restated)
        {
            stream.Dict.Remove("Filter");
            stream.Dict.Remove("DecodeParms");
            stream.Dict.Set("Length", new PdfInteger(restated.Length));
            stream.ReplaceData(restated);
        }
        if (resources is not null) Resources(resources);
    }

    private void Resources(PdfDictionary resources)
    {
        if (!_seen.Add(resources)) return;
        _resources.Add(resources);
        if (_reader.ResolveDict(resources.Get("XObject")) is { } xobjects)
            foreach (var key in xobjects.Keys.ToList())
            {
                if (_reader.ResolveStream(xobjects.Get(key)) is not { } xobject) continue;
                if (xobject.Dict.GetName("Subtype") == "Image") { if (_seen.Add(xobject)) _images.Add(xobject); }
                else ContentStream(xobject, resources);
            }
        if (_reader.ResolveDict(resources.Get("Pattern")) is { } patterns)
            foreach (var key in patterns.Keys.ToList())
            {
                var pattern = _reader.Resolve(patterns.Get(key));
                if (pattern is PdfStream tiling) ContentStream(tiling, resources);
                else if (pattern is PdfDictionary shaded) NoteShading(shaded.Get("Shading"));
            }
        if (_reader.ResolveDict(resources.Get("Shading")) is { } shadings)
            foreach (var key in shadings.Keys.ToList()) NoteShading(shadings.Get(key));
        if (_reader.ResolveDict(resources.Get("Font")) is { } fonts)
            foreach (var key in fonts.Keys.ToList())
                if (_reader.ResolveDict(fonts.Get(key)) is { } font && font.GetName("Subtype") == "Type3") Type3(font, resources);
        if (_reader.ResolveDict(resources.Get("ExtGState")) is { } states)
            foreach (var key in states.Keys.ToList())
                if (_reader.ResolveDict(states.Get(key)) is { } state && _reader.ResolveDict(state.Get("SMask")) is { } mask
                    && _reader.ResolveStream(mask.Get("G")) is { } group)
                    ContentStream(group, resources);
    }

    private void Type3(PdfDictionary font, PdfDictionary inherited)
    {
        if (!_seen.Add(font)) return;
        var resources = _reader.ResolveDict(font.Get("Resources")) ?? inherited;
        if (_reader.ResolveDict(font.Get("CharProcs")) is not { } glyphs) return;
        foreach (var key in glyphs.Keys.ToList())
            if (_reader.ResolveStream(glyphs.Get(key)) is { } glyph)
            {
                // A glyph procedure has no /Resources of its own: the font's stand for it.
                if (!glyph.Dict.ContainsKey("Resources")) { GlyphStream(glyph, resources); continue; }
                ContentStream(glyph, resources);
            }
        Resources(resources);
    }

    private void GlyphStream(PdfStream glyph, PdfDictionary resources)
    {
        if (!_seen.Add(glyph)) return;
        byte[] content;
        try { content = _reader.DecodeStream(glyph); }
        catch { return; }
        if (Restate(content, resources) is not { } restated) return;
        glyph.Dict.Remove("Filter");
        glyph.Dict.Remove("DecodeParms");
        glyph.Dict.Set("Length", new PdfInteger(restated.Length));
        glyph.ReplaceData(restated);
    }

    private void NoteShading(PdfObject? shading)
    {
        var dict = _reader.Resolve(shading) switch { PdfStream s => s.Dict, PdfDictionary d => d, _ => null };
        if (dict is not null && _seen.Add(dict)) _shadings.Add(dict);
    }

    private void Annotation(PdfDictionary annotation, PdfDictionary? pageResources)
    {
        if (!_seen.Add(annotation)) return;
        if (_reader.ResolveDict(annotation.Get("AP")) is { } appearances)
            foreach (var key in appearances.Keys.ToList())
            {
                var entry = _reader.Resolve(appearances.Get(key));
                if (entry is PdfStream one) ContentStream(one, pageResources);
                else if (entry is PdfDictionary states)
                    foreach (var state in states.Keys.ToList())
                        if (_reader.ResolveStream(states.Get(state)) is { } stream) ContentStream(stream, pageResources);
            }
        ColourArray(annotation, "C");
        ColourArray(annotation, "IC");
        if (_reader.ResolveDict(annotation.Get("MK")) is { } look)
        {
            ColourArray(look, "BC");
            ColourArray(look, "BG");
        }
        AppearanceString(annotation);
    }

    /// <summary>An annotation colour of three numbers (RGB) becomes one of four (CMYK).</summary>
    private void ColourArray(PdfDictionary owner, string key)
    {
        if (_reader.Resolve(owner.Get(key)) is not PdfArray { Count: RgbComponents } colour) return;
        if (_probe) { Note("an annotation colour in RGB"); return; }
        var (c, m, y, k) = _inks.Convert(PdfArrayHelper.GetDouble(colour, 0), PdfArrayHelper.GetDouble(colour, 1), PdfArrayHelper.GetDouble(colour, 2));
        owner.Set(key, new PdfArray([new PdfReal(c), new PdfReal(m), new PdfReal(y), new PdfReal(k)]));
    }

    /// <summary>A default appearance string (<c>/DA</c>) is a piece of content: its colour is restated too.</summary>
    private void AppearanceString(PdfDictionary owner)
    {
        if (_reader.Resolve(owner.Get("DA")) is not PdfString appearance) return;
        if (Restate(appearance.Value, null) is { } restated) owner.Set("DA", new PdfString(restated));
    }

    // ---- what a space means ----

    /// <summary>What content that chooses this space sets its colours in.</summary>
    private InkSpace Meaning(PdfObject? space)
    {
        switch (_reader.Resolve(space))
        {
            case PdfName name:
                return name.Value is "DeviceRGB" or "CalRGB" ? InkSpace.Rgb : InkSpace.Other;
            case PdfArray { Count: > 0 } array:
                var family = (_reader.Resolve(array[0]) as PdfName)?.Value;
                if (family == "CalRGB") return InkSpace.Rgb;
                if (family == "Lab") return InkSpace.Lab;
                if (family == "ICCBased" && array.Count > 1 && _reader.ResolveStream(array[1]) is { } profile)
                    return profile.Dict.GetInt("N") == RgbComponents ? InkSpace.Rgb : InkSpace.Other;
                if (family == "Pattern" && array.Count > 1 && Meaning(array[1]) == InkSpace.Rgb) return InkSpace.PatternOverRgb;
                return InkSpace.Other;
            default:
                return InkSpace.Other;
        }
    }

    /// <summary>The device space a calibrated or profiled space of one or four components is
    /// printed in, when the space is one; null otherwise.</summary>
    private string? DeviceTwin(PdfObject? space)
    {
        if (_reader.Resolve(space) is not PdfArray { Count: > 1 } array) return null;
        var family = (_reader.Resolve(array[0]) as PdfName)?.Value;
        if (family == "CalGray") return "DeviceGray";
        if (family != "ICCBased" || _reader.ResolveStream(array[1]) is not { } profile) return null;
        return profile.Dict.GetInt("N") switch { 1 => "DeviceGray", InkComponents => "DeviceCMYK", _ => null };
    }

    // ---- second round: colour spaces ----

    private void SpaceEntry(PdfDictionary spaces, string key)
    {
        var value = spaces.Get(key);
        // A space no content chooses is no colour of the page: only the spaces that hold RGB
        // inside another, which content keeps choosing by name, are of note to a reader.
        if (_probe) { Space(value); return; }
        if (key == "DefaultRGB") { spaces.Remove(key); return; }
        // A space of three components is no longer chosen by any content restated: the entry goes.
        if (Meaning(value) is InkSpace.Rgb or InkSpace.Lab) { spaces.Remove(key); return; }
        if (DeviceTwin(value) is { } device) { spaces.Set(key, new PdfName(device)); return; }
        Space(value);
    }

    /// <summary>A space that holds another - a palette, a spot colour, a pattern's colour -
    /// restated in place when what it holds is RGB.</summary>
    private void Space(PdfObject? space)
    {
        if (_reader.Resolve(space) is not PdfArray { Count: > 1 } array || !_seen.Add(array)) return;
        var family = (_reader.Resolve(array[0]) as PdfName)?.Value;
        switch (family)
        {
            case "Pattern" when Meaning(array[1]) == InkSpace.Rgb:
                if (_probe) Note("a pattern painted in an RGB colour");
                else array.ReplaceAt(1, new PdfName("DeviceCMYK"));
                break;
            case "Indexed" when array.Count > RgbComponents:
                Palette(array);
                break;
            case "Separation" or "DeviceN" when array.Count > RgbComponents:
                SpotColour(array, family == "DeviceN" && _reader.Resolve(array[1]) is PdfArray names ? names.Count : 1);
                break;
        }
    }

    /// <summary><c>[/Indexed base hival lookup]</c>: an RGB or Lab palette becomes an ink palette, entry for entry.</summary>
    private void Palette(PdfArray indexed)
    {
        var meaning = Meaning(indexed[1]);
        if (meaning is not (InkSpace.Rgb or InkSpace.Lab))
        {
            if (_probe) return;
            if (DeviceTwin(indexed[1]) is { } device) indexed.ReplaceAt(1, new PdfName(device));
            else Space(indexed[1]);
            return;
        }
        if (_probe) { Note("a palette of RGB colours"); return; }
        byte[]? lookup = _reader.Resolve(indexed[RgbComponents]) switch
        {
            PdfString text => text.Value,
            PdfStream stream => TryDecode(stream),
            _ => null,
        };
        if (lookup is null) { Leave("a palette that does not decode"); return; }
        var entries = lookup.Length / RgbComponents;
        var inks = new byte[entries * InkComponents];
        var lab = new double[RgbComponents];
        for (var i = 0; i < entries; i++)
        {
            byte r = lookup[i * RgbComponents], g = lookup[i * RgbComponents + 1], b = lookup[i * RgbComponents + 2];
            if (meaning == InkSpace.Lab)
            {
                // The palette holds L* over 0..100 and a*, b* over the default -100..100.
                lab[0] = r * 100.0 / byte.MaxValue; lab[1] = g * 200.0 / byte.MaxValue - 100; lab[2] = b * 200.0 / byte.MaxValue - 100;
                r = Level(ProcessInkContent.LabToRgb(lab, 0)); g = Level(ProcessInkContent.LabToRgb(lab, 1)); b = Level(ProcessInkContent.LabToRgb(lab, 2));
            }
            _inks.Convert(r, g, b, inks, i * InkComponents);
        }
        indexed.ReplaceAt(1, new PdfName("DeviceCMYK"));
        indexed.ReplaceAt(RgbComponents, new PdfString(inks, isHex: true));
    }

    private static byte Level(double unit) => (byte)(Math.Max(0, Math.Min(1, unit)) * byte.MaxValue + 0.5);

    /// <summary><c>[/Separation name alternate tint]</c> (or DeviceN): a spot colour that falls
    /// back on RGB falls back on inks, its tint transform tabulated through the conversion.</summary>
    private void SpotColour(PdfArray spot, int inputs)
    {
        var meaning = Meaning(spot[2]);
        if (meaning is not (InkSpace.Rgb or InkSpace.Lab))
        {
            if (!_probe && DeviceTwin(spot[2]) is { } device) spot.ReplaceAt(2, new PdfName(device));
            return;
        }
        if (_probe) { Note("a spot colour whose fallback is RGB"); return; }
        var tint = PdfFunction.Parse(spot[RgbComponents], _reader);
        if (tint is null || InkFunction(tint, inputs, meaning) is not { } table) { Leave("a spot colour whose fallback is RGB"); return; }
        spot.ReplaceAt(2, new PdfName("DeviceCMYK"));
        spot.ReplaceAt(RgbComponents, _addObject(table));
    }

    // ---- second round: shadings ----

    private void Shading(PdfDictionary shading)
    {
        var meaning = Meaning(shading.Get("ColorSpace"));
        if (meaning is not (InkSpace.Rgb or InkSpace.Lab))
        {
            if (!_probe && DeviceTwin(shading.Get("ColorSpace")) is { } device) shading.Set("ColorSpace", new PdfName(device));
            else Space(shading.Get("ColorSpace"));
            return;
        }
        if (_probe) { Note("a shading in RGB"); return; }
        // A mesh without a function carries a colour at every vertex, in its stream: not restated here.
        var function = shading.Get("Function") is null ? null : PdfFunction.Parse(shading.Get("Function"), _reader);
        var inputs = shading.GetInt("ShadingType") == 1 ? 2 : 1;
        if (function is null || InkFunction(function, inputs, meaning) is not { } table) { Leave("a mesh shading with RGB at its vertices"); return; }
        shading.Set("ColorSpace", new PdfName("DeviceCMYK"));
        shading.Set("Function", table);
        if (_reader.Resolve(shading.Get("Background")) is PdfArray { Count: RgbComponents } background)
        {
            var v = PdfArrayHelper.ToDoubleArray(background);
            var (c, m, y, k) = meaning == InkSpace.Lab
                ? _inks.Convert(ProcessInkContent.LabToRgb(v, 0), ProcessInkContent.LabToRgb(v, 1), ProcessInkContent.LabToRgb(v, 2))
                : _inks.Convert(v[0], v[1], v[2]);
            shading.Set("Background", new PdfArray([new PdfReal(c), new PdfReal(m), new PdfReal(y), new PdfReal(k)]));
        }
    }

    /// <summary>A function whose outputs are RGB (or Lab), tabulated as a sampled function
    /// (type 0) whose outputs are the inks of those colours; null when it has more inputs than
    /// a table reasonably covers or does not give three outputs.</summary>
    private PdfStream? InkFunction(PdfFunction function, int inputs, InkSpace meaning)
    {
        if (inputs < 1 || inputs > MaxSampledInputs || function.Domain.Length < inputs) return null;
        var perInput = inputs switch { 1 => LineSamples, 2 => PlaneSamples, _ => SolidSamples };
        var total = 1;
        for (var i = 0; i < inputs; i++) total *= perInput;
        var samples = new byte[total * InkComponents];
        var at = new double[inputs];
        for (var n = 0; n < total; n++)
        {
            // The first input varies fastest, as a sampled function's table is laid out.
            for (int i = 0, rest = n; i < inputs; i++, rest /= perInput)
            {
                double lo = function.Domain[i][0], hi = function.Domain[i][1];
                at[i] = lo + (hi - lo) * (rest % perInput) / (perInput - 1);
            }
            var colour = function.Evaluate(at);
            if (colour.Length < RgbComponents) return null;
            var (c, m, y, k) = meaning == InkSpace.Lab
                ? _inks.Convert(ProcessInkContent.LabToRgb(colour, 0), ProcessInkContent.LabToRgb(colour, 1), ProcessInkContent.LabToRgb(colour, 2))
                : _inks.Convert(colour[0], colour[1], colour[2]);
            samples[n * InkComponents] = Level(c); samples[n * InkComponents + 1] = Level(m);
            samples[n * InkComponents + 2] = Level(y); samples[n * InkComponents + 3] = Level(k);
        }
        var dict = new PdfDictionary();
        dict.Set("FunctionType", new PdfInteger(0));
        var domain = new PdfArray();
        var size = new PdfArray();
        for (var i = 0; i < inputs; i++)
        {
            domain.Add(new PdfReal(function.Domain[i][0]));
            domain.Add(new PdfReal(function.Domain[i][1]));
            size.Add(new PdfInteger(perInput));
        }
        dict.Set("Domain", domain);
        dict.Set("Size", size);
        dict.Set("BitsPerSample", new PdfInteger(8));
        dict.Set("Range", new PdfArray([new PdfInteger(0), new PdfInteger(1), new PdfInteger(0), new PdfInteger(1),
            new PdfInteger(0), new PdfInteger(1), new PdfInteger(0), new PdfInteger(1)]));
        dict.Set("Length", new PdfInteger(samples.Length));
        return new PdfStream(dict, samples);
    }

    // ---- second round: images ----

    private void Image(PdfStream image)
    {
        var dict = image.Dict;
        if (dict.Get("ImageMask") is PdfBoolean { Value: true }) return;
        var space = dict.Get("ColorSpace");
        var meaning = Meaning(space);
        if (_probe && dict.ContainsKey("SMask")) Note("an image with a soft mask");
        if (meaning is InkSpace.Rgb or InkSpace.Lab)
        {
            if (_probe) Note("an image of RGB samples");
            else if (!new XImage("Im", image, _reader).ConvertToProcessInks(_inks)) Leave("an image whose samples do not decode");
            return;
        }
        if (!_probe && DeviceTwin(space) is { } device) dict.Set("ColorSpace", new PdfName(device));
        else Space(space);
    }

    private byte[]? TryDecode(PdfStream stream)
    {
        try { return _reader.DecodeStream(stream); }
        catch { return null; }
    }

    private void Leave(string what)
    {
        if (!Left.Contains(what)) Left.Add(what);
    }

    private void Note(string what)
    {
        if (!Found.Contains(what)) Found.Add(what);
    }
}
