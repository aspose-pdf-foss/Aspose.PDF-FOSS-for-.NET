using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Aspose.Pdf.Content;
using Aspose.Pdf.Core;

namespace Aspose.Pdf.Converters;

internal static partial class SvgToPdfConverter
{
    private static bool IsGradient(XmlElement el) =>
        el.LocalName is "linearGradient" or "radialGradient";

    /// <summary>Resolve an attribute through the gradient's href inheritance chain.</summary>
    private static string GradAttr(XmlElement grad, Ctx ctx, string name, int depth = 0)
    {
        var v = grad.GetAttribute(name);
        if (!string.IsNullOrEmpty(v) || depth > 4) return v;
        var href = Href(grad);
        if (!string.IsNullOrEmpty(href) && href.StartsWith('#')
            && ctx.Defs.TryGetValue(href[1..], out var parent) && IsGradient(parent))
            return GradAttr(parent, ctx, name, depth + 1);
        return "";
    }

    /// <summary>The most opaque stop of the gradient (1 when no stop declares an
    /// opacity). A gradient whose every stop is nearly transparent is a sheen
    /// overlay — painting it opaque would white out the artwork beneath (the
    /// pie's radial highlight: stop-opacity 0.06/0.2/0).</summary>
    private static double MaxStopOpacity(XmlElement grad, Ctx ctx)
    {
        var opacities = StopOpacities(grad, ctx);
        return opacities.Count == 0 ? 1.0 : opacities.Max();
    }

    /// <summary>The one opacity every stop of the gradient shares (1 when none declares one), or -1
    /// when the stops differ: a shared opacity is the fill's own alpha, a ramp of them is not.</summary>
    private static double UniformStopOpacity(XmlElement grad, Ctx ctx)
    {
        var opacities = StopOpacities(grad, ctx);
        if (opacities.Count == 0) return 1.0;
        var first = opacities[0];
        return opacities.TrueForAll(o => Math.Abs(o - first) < 1e-6) ? first : -1;
    }

    /// <summary>The stops' opacities in document order, 1 for a stop that declares none; the
    /// referenced gradient's when this one has no stops of its own.</summary>
    private static List<double> StopOpacities(XmlElement grad, Ctx ctx, int depth = 0)
    {
        var opacities = new List<double>();
        foreach (XmlNode child in grad.ChildNodes)
        {
            if (child is not XmlElement el || el.LocalName != "stop") continue;
            var op = el.GetAttribute("stop-opacity");
            var styleAttr = el.GetAttribute("style");
            if (!string.IsNullOrEmpty(styleAttr))
            {
                var m = SafeRegex.Match(styleAttr, @"stop-opacity\s*:\s*([^;]+)");
                if (m.Success) op = m.Groups[1].Value.Trim();
            }
            opacities.Add(string.IsNullOrEmpty(op) ? 1.0 : ParseOpacity(op));
        }
        if (opacities.Count == 0 && depth <= 4)
        {
            var href = Href(grad);
            if (!string.IsNullOrEmpty(href) && href.StartsWith('#')
                && ctx.Defs.TryGetValue(href[1..], out var parent) && IsGradient(parent))
                return StopOpacities(parent, ctx, depth + 1);
        }
        return opacities;
    }

    /// <summary>Build a PDF shading pattern for the gradient and register it under
    /// the surface's /Pattern resources; returns the resource name (or null).</summary>
    private static string? RegisterGradientPattern(XmlElement grad, Ctx ctx, double[] ctm, double[] bbox)
    {
        // (stops sharing one opacity keep their true colours: the fill's alpha state carries it)
        var stops = GradStops(grad, ctx, blendOpacity: UniformStopOpacity(grad, ctx) < 0);
        if (stops.Count == 0) return null;
        if (stops.Count == 1)
            stops.Add(stops[0] with { Offset = 1 });

        // Function: single segment (Type 2) or stitching (Type 3).
        PdfObject BuildFn()
        {
            PdfDictionary Exp((double, double, double, double) s0, (double, double, double, double) s1)
            {
                var fn = new PdfDictionary();
                fn.Set("FunctionType", new PdfInteger(2));
                var domain = new PdfArray();
                domain.Add(new PdfInteger(0)); domain.Add(new PdfInteger(1));
                fn.Set("Domain", domain);
                var c0 = new PdfArray();
                c0.Add(new PdfReal(s0.Item2)); c0.Add(new PdfReal(s0.Item3)); c0.Add(new PdfReal(s0.Item4));
                fn.Set("C0", c0);
                var c1 = new PdfArray();
                c1.Add(new PdfReal(s1.Item2)); c1.Add(new PdfReal(s1.Item3)); c1.Add(new PdfReal(s1.Item4));
                fn.Set("C1", c1);
                fn.Set("N", new PdfInteger(1));
                return fn;
            }

            var norm = stops.Select(s => (s.Offset, s.R, s.G, s.B)).ToList();
            if (norm[0].Offset > 0) norm.Insert(0, norm[0] with { Offset = 0 });
            if (norm[^1].Offset < 1) norm.Add(norm[^1] with { Offset = 1 });
            if (norm.Count == 2)
                return Exp(norm[0], norm[1]);

            var stitch = new PdfDictionary();
            stitch.Set("FunctionType", new PdfInteger(3));
            var dom = new PdfArray();
            dom.Add(new PdfInteger(0)); dom.Add(new PdfInteger(1));
            stitch.Set("Domain", dom);
            var fns = new PdfArray();
            var bounds = new PdfArray();
            var encode = new PdfArray();
            for (var i = 0; i + 1 < norm.Count; i++)
            {
                fns.Add(Exp(norm[i], norm[i + 1]));
                if (i + 1 < norm.Count - 1)
                    bounds.Add(new PdfReal(norm[i + 1].Offset));
                encode.Add(new PdfInteger(0)); encode.Add(new PdfInteger(1));
            }
            stitch.Set("Functions", fns);
            stitch.Set("Bounds", bounds);
            stitch.Set("Encode", encode);
            return stitch;
        }

        var (shading, m) = BuildGradientShading(grad, ctx, ctm, bbox, BuildFn(), "DeviceRGB");

        var pattern = new PdfDictionary();
        pattern.Set("Type", new PdfName("Pattern"));
        pattern.Set("PatternType", new PdfInteger(2));
        pattern.Set("Shading", shading);
        var matArr = new PdfArray();
        foreach (var v in m) matArr.Add(new PdfReal(v));
        pattern.Set("Matrix", matArr);

        var patRes = GetOrCreate(ctx.Surface.Resources, "Pattern");
        var name = $"P{ctx.PatCounter++}";
        while (patRes.ContainsKey(name)) name = $"P{ctx.PatCounter++}";
        patRes.Set(name, pattern);
        return name;
    }

    /// <summary>Build a PDF tiling pattern (PatternType 1) for an SVG
    /// &lt;pattern&gt; and register it under the surface's /Pattern
    /// resources; null when the tile has no area. The tile cell is
    /// [x, y, x+w, y+h] in pattern space with the content drawn in raw user
    /// coordinates (matching SVG's user-space pattern content model), and
    /// the pattern matrix bakes patternTransform and the referencing
    /// element's CTM, so PDF's cell replication reproduces SVG's tiling
    /// phase.</summary>
    private static string? RegisterTilingPattern(XmlElement pat, Ctx ctx, double[] ctm, double[] bbox)
    {
        if (ctx.PatternDepth > 3) return null;

        var isBbox = pat.GetAttribute("patternUnits") != "userSpaceOnUse";
        double TileLen(string attr, double bboxLen, double vpLen)
        {
            var v = pat.GetAttribute(attr);
            if (string.IsNullOrEmpty(v)) return 0;
            if (v.EndsWith('%')) return ParseLength(v[..^1]) / 100.0 * (isBbox ? bboxLen : vpLen);
            var n = ParseLength(v);
            return isBbox ? n * bboxLen : n;
        }
        var tx = (isBbox ? bbox[0] : 0) + TileLen("x", bbox[2], ctx.VpW);
        var ty = (isBbox ? bbox[1] : 0) + TileLen("y", bbox[3], ctx.VpH);
        var tw = TileLen("width", bbox[2], ctx.VpW);
        var th = TileLen("height", bbox[3], ctx.VpH);
        if (tw <= 0 || th <= 0) return null;

        // Pattern content into its own stream (fresh style, identity CTM —
        // the pattern matrix carries all placement).
        var patSurface = new Surface();
        var saved = ctx.Surface;
        ctx.Surface = patSurface;
        ctx.PatternDepth++;
        var patStyle = new Dictionary<string, string>(InitialStyle, StringComparer.Ordinal);
        RenderChildren(pat, ctx, patStyle, Identity6());
        ctx.PatternDepth--;
        ctx.Surface = saved;

        // patternContentUnits=objectBoundingBox scales the content by the
        // target bounding box (about the bbox origin). User-space content
        // anchors at the TILE origin (the tile establishes the content
        // coordinate system, as browsers place it).
        // A viewBox maps the content onto the tile instead, patternContentUnits aside.
        string contentPrefix = "";
        if (PatternViewBox(pat, tw, th) is { } vb)
            contentPrefix = $"{F(vb[0])} 0 0 {F(vb[3])} {F(tx + vb[4])} {F(ty + vb[5])} cm\n";
        else if (pat.GetAttribute("patternContentUnits") == "objectBoundingBox")
            contentPrefix = $"{F(bbox[2])} 0 0 {F(bbox[3])} {F(bbox[0])} {F(bbox[1])} cm\n";
        else if (tx != 0 || ty != 0) contentPrefix = $"1 0 0 1 {F(tx)} {F(ty)} cm\n";

        var patDict = new PdfDictionary();
        patDict.Set("Type", new PdfName("Pattern"));
        patDict.Set("PatternType", new PdfInteger(1));
        patDict.Set("PaintType", new PdfInteger(1));
        patDict.Set("TilingType", new PdfInteger(1));
        // Pattern content draws UNCLIPPED by the tile, as browsers render it
        // (a circle seated on the tile corner paints whole, not quartered), so
        // the cell box extends one period beyond the tile on every side while
        // XStep/YStep keep the SVG tiling phase.
        var cell = new PdfArray();
        cell.Add(new PdfReal(tx - tw)); cell.Add(new PdfReal(ty - th));
        cell.Add(new PdfReal(tx + 2 * tw)); cell.Add(new PdfReal(ty + 2 * th));
        patDict.Set("BBox", cell);
        patDict.Set("XStep", new PdfReal(tw));
        patDict.Set("YStep", new PdfReal(th));
        patDict.Set("Resources", patSurface.Resources);

        var patTf = ParseTransformMatrix(pat.GetAttribute("patternTransform")) ?? Identity6();
        var m = Mul(patTf, ctm);
        var matArr = new PdfArray();
        foreach (var v in m) matArr.Add(new PdfReal(v));
        patDict.Set("Matrix", matArr);

        var contentBytes = Compat.Latin1.GetBytes(contentPrefix + patSurface.Sb);
        patDict.Set("Length", new PdfInteger(contentBytes.Length));
        var stream = new PdfStream(patDict, contentBytes);

        var patRes = GetOrCreate(ctx.Surface.Resources, "Pattern");
        var name = $"P{ctx.PatCounter++}";
        while (patRes.ContainsKey(name)) name = $"P{ctx.PatCounter++}";
        patRes.Set(name, stream);
        return name;
    }

    /// <summary>The matrix a pattern's viewBox maps its content onto a tile of the given size by (the tile's own corner
    /// aside); null when it states no usable viewBox.</summary>
    private static double[]? PatternViewBox(XmlElement pat, double tileWidth, double tileHeight)
    {
        var parts = pat.GetAttribute("viewBox").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4) return null;
        double vbW = ParseLength(parts[2]), vbH = ParseLength(parts[3]);
        if (vbW <= 0 || vbH <= 0) return null;
        return ViewBoxMatrix(tileWidth, tileHeight, ParseLength(parts[0]), ParseLength(parts[1]), vbW, vbH,
            pat.GetAttribute("preserveAspectRatio"));
    }

    private static void RenderImage(XmlElement elem, Ctx ctx, Dictionary<string, string> style, double[] ctm)
    {
        var href = Href(elem);
        if (string.IsNullOrEmpty(href)) return;

        var svgUri = SafeRegex.Match(href, @"^data:image/svg\+xml(?<params>(?:;[^;,]*)*),(?<payload>.*)$",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (svgUri.Success)
        {
            RenderSvgDataImage(elem, ctx, style, ctm, svgUri.Groups["params"].Value, svgUri.Groups["payload"].Value);
            return;
        }

        byte[]? data = null;
        var dataUri = SafeRegex.Match(href, @"^data:image/(png|jpeg|jpg);base64,(.*)$",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (dataUri.Success)
        {
            try { data = HtmlToPdfConverter.Base64Payload(dataUri.Groups[2].Value.Trim()); }
            catch (FormatException) { return; }
        }
        else if (!href.StartsWith("http", StringComparison.OrdinalIgnoreCase) && ctx.BaseDir is not null)
        {
            var path = Path.Combine(ctx.BaseDir, href);
            if (File.Exists(path)) data = File.ReadAllBytes(path);
        }
        if (data is null) return;

        ImageStamp stamp;
        try
        {
            stamp = data.Length >= 2 && data[0] == 0xFF && data[1] == 0xD8
                ? ImageStamp.FromJpeg(data)
                : ImageStamp.FromPngData(data);
        }
        catch
        {
            return;
        }

        var x = GetLen(elem, "x", ctx.VpW);
        var y = GetLen(elem, "y", ctx.VpH);
        var w = GetLen(elem, "width", ctx.VpW);
        var h = GetLen(elem, "height", ctx.VpH);
        if (w <= 0) w = stamp.PixelWidth;
        if (h <= 0) h = stamp.PixelHeight;
        if (w <= 0 || h <= 0) return;

        // preserveAspectRatio: default xMidYMid meet — letterbox into the box.
        var par = elem.GetAttribute("preserveAspectRatio");
        double dx = x, dy = y, dw = w, dh = h;
        if (par != "none" && stamp.PixelWidth > 0 && stamp.PixelHeight > 0)
        {
            var scale = Math.Min(w / stamp.PixelWidth, h / stamp.PixelHeight);
            dw = stamp.PixelWidth * scale;
            dh = stamp.PixelHeight * scale;
            dx = x + (w - dw) / 2;
            dy = y + (h - dh) / 2;
        }

        var name = RegisterImageXObject(stamp, ctx);
        var sb = ctx.Surface.Sb;
        sb.Append("q\n");
        ApplyTransform(elem, sb, ctm);
        var opacity = UnderItsGroups(ctx, ParseOpacity(style.GetValueOrDefault("opacity")));
        if (opacity < 0.999)
            sb.Append($"/{RegisterAlphaGs(ctx, opacity, opacity)} gs\n");
        // In the y-down user space the image box top is at dy; the unit image square
        // maps bottom-left origin, so flip locally: [w 0 0 -h x y+h].
        sb.Append($"{F(dw)} 0 0 {F(-dh)} {F(dx)} {F(dy + dh)} cm\n");
        sb.Append($"/{name} Do\n");
        sb.Append("Q\n");
    }

    /// <summary>An image whose source is an SVG document in a data URI - base64 or percent-encoded -
    /// is drawn as vector content: the document is placed like a nested svg whose viewport is the
    /// image's box, with its own definitions and style sheet in force while it draws.</summary>
    private static void RenderSvgDataImage(XmlElement elem, Ctx ctx, Dictionary<string, string> style,
        double[] ctm, string parameters, string payload)
    {
        if (ctx.UseDepth > 8) return;
        string text;
        try
        {
            text = parameters.IndexOf(";base64", StringComparison.OrdinalIgnoreCase) >= 0
                ? Encoding.UTF8.GetString(HtmlToPdfConverter.Base64Payload(payload.Trim()))
                : Uri.UnescapeDataString(payload);
        }
        catch (FormatException)
        {
            return;
        }
        var root = LoadSvgXml(text).DocumentElement;
        if (root is null || root.LocalName != "svg") return;

        var placed = (XmlElement)elem.OwnerDocument.ImportNode(root, true);
        // A document without a viewBox is scaled by its own size, as a nested svg's would be.
        if (!placed.HasAttribute("viewBox") && placed.HasAttribute("width") && placed.HasAttribute("height"))
        {
            placed.SetAttribute("viewBox",
                $"0 0 {F(ParseLength(placed.GetAttribute("width")))} {F(ParseLength(placed.GetAttribute("height")))}");
        }
        foreach (var attr in new[] { "x", "y", "width", "height", "preserveAspectRatio", "transform" })
        {
            var value = elem.GetAttribute(attr);
            if (!string.IsNullOrEmpty(value)) placed.SetAttribute(attr, value);
            else if (attr is "x" or "y" or "transform") placed.RemoveAttribute(attr);
        }

        var defs = ctx.Defs;
        var css = ctx.Css;
        ctx.Defs = new Dictionary<string, XmlElement>(defs, StringComparer.Ordinal);
        ctx.Css = new List<(string Selector, int Specificity, int Order, Dictionary<string, string> Props)>(css);
        ctx.UseDepth++;
        try
        {
            CollectDefsAndCss(placed, ctx);
            RenderElement(placed, ctx, style, ctm);
        }
        finally
        {
            ctx.UseDepth--;
            ctx.Defs = defs;
            ctx.Css = css;
        }
    }

    private static string RegisterImageXObject(ImageStamp stamp, Ctx ctx)
    {
        var xobjRes = GetOrCreate(ctx.Surface.Resources, "XObject");
        var name = "Im0";
        var counter = 0;
        while (xobjRes.ContainsKey(name)) name = $"Im{++counter}";
        xobjRes.Set(name, stamp.BuildImageXObject());
        return name;
    }

    /// <summary>The alpha levels of an 8-bit ExtGState value: the reference writes an opacity as a
    /// whole number of them, truncated, and an opacity at the top level as no state at all.</summary>
    private const int AlphaLevels = 255;

    /// <summary>The ExtGState for one paint's opacity, allocated as the reference allocates it: one
    /// dictionary per alpha VALUE per page, created by the first paint that asks for the value and
    /// carrying only that paint's key - /CA for a stroke, /ca for a fill - then reused by every later
    /// paint of the same value, stroke or fill alike. So a stroke at alpha 0 drawn after a fill at
    /// alpha 0 reuses a state without /CA and is drawn OPAQUE. That is what the reference draws
    /// (probed 2026-09-17, 33 cases: a dashboard chart's five stroke-opacity:0 grid lines, its bar outline and
    /// its icon are all solid in the reference because a fill-opacity:0 rect allocated the alpha-0
    /// state first; drawn alone, each of those strokes is invisible). Null for an opaque paint.</summary>
    private static string? AlphaGsFor(Ctx ctx, double alpha, bool stroke)
    {
        var level = (int)Math.Floor(Compat.Clamp(alpha, 0, 1) * AlphaLevels);
        if (level >= AlphaLevels) return null;
        if (ctx.AlphaGsByLevel.TryGetValue(level, out var existing)) return existing;
        var gsRes = GetOrCreate(ctx.Surface.Resources, "ExtGState");
        var name = $"GSa{ctx.GsCounter++}";
        while (gsRes.ContainsKey(name)) name = $"GSa{ctx.GsCounter++}";
        var gs = new PdfDictionary();
        gs.Set("Type", new PdfName("ExtGState"));
        gs.Set(stroke ? "CA" : "ca", new PdfReal((double)level / AlphaLevels));
        gsRes.Set(name, gs);
        ctx.AlphaGsByLevel[level] = name;
        return name;
    }

    /// <summary>A fill alpha state that is sure to carry /ca: a gradient's shared stop opacity
    /// composites through it even when a stroke of the same value allocated the shared state
    /// first (that state carries only /CA and would paint the fill opaque). Null for an opaque fill.</summary>
    private static string? FillAlphaGsFor(Ctx ctx, double alpha)
    {
        var level = (int)Math.Floor(Compat.Clamp(alpha, 0, 1) * AlphaLevels);
        if (level >= AlphaLevels) return null;
        var gsRes = GetOrCreate(ctx.Surface.Resources, "ExtGState");
        if (ctx.AlphaGsByLevel.TryGetValue(level, out var shared)
            && gsRes.Get(shared) is PdfDictionary sharedGs && sharedGs.ContainsKey("ca"))
            return shared;
        if (ctx.FillAlphaGsByLevel.TryGetValue(level, out var existing)) return existing;
        var name = $"GSa{ctx.GsCounter++}";
        while (gsRes.ContainsKey(name)) name = $"GSa{ctx.GsCounter++}";
        var gs = new PdfDictionary();
        gs.Set("Type", new PdfName("ExtGState"));
        gs.Set("ca", new PdfReal((double)level / AlphaLevels));
        gsRes.Set(name, gs);
        ctx.FillAlphaGsByLevel[level] = name;
        return name;
    }

    private static string RegisterAlphaGs(Ctx ctx, double fillAlpha, double strokeAlpha)
    {
        var gsRes = GetOrCreate(ctx.Surface.Resources, "ExtGState");
        var name = $"GSa{ctx.GsCounter++}";
        while (gsRes.ContainsKey(name)) name = $"GSa{ctx.GsCounter++}";
        var gs = new PdfDictionary();
        gs.Set("Type", new PdfName("ExtGState"));
        gs.Set("ca", new PdfReal(Compat.Clamp(fillAlpha, 0, 1)));
        gs.Set("CA", new PdfReal(Compat.Clamp(strokeAlpha, 0, 1)));
        gsRes.Set(name, gs);
        return name;
    }

    /// <summary>A fill/stroke value that paints nothing: <c>none</c> or <c>transparent</c>.</summary>
    private static bool IsNoPaint(string? v) =>
        !string.IsNullOrEmpty(v) && (v == "none" || v.Equals("transparent", StringComparison.OrdinalIgnoreCase));

    /// <summary>Extract the id from a <c>url(#id)</c> reference, or null.</summary>
    private static string? ParseUrlRef(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var m = SafeRegex.Match(value, @"url\(\s*['""]?#([^'"")\s]+)['""]?\s*\)");
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string Href(XmlElement el)
    {
        var href = el.GetAttribute("href");
        if (string.IsNullOrEmpty(href))
#pragma warning disable S1075 // an XML namespace name, an identifier and not a location
            href = el.GetAttribute("href", "http://www.w3.org/1999/xlink");
#pragma warning restore S1075
        if (string.IsNullOrEmpty(href))
            href = el.GetAttribute("xlink:href");
        return href;
    }

    /// <summary>A paint's opacity as its state is to say it: an opaque paint sets no state and keeps the one its
    /// groups set; one that states an opacity sets its own, which then holds the groups' share as well.</summary>
    private static double UnderItsGroups(Ctx ctx, double alpha) => alpha < 1 ? alpha * ctx.GroupAlpha : alpha;

    private static double ParseOpacity(string? v)
    {
        if (string.IsNullOrEmpty(v)) return 1.0;
        if (v.EndsWith('%')) v = v[..^1];
        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var o))
            return Compat.Clamp(v.Length > 0 && o > 1 ? o / 100.0 : o, 0, 1);
        return 1.0;
    }
}
