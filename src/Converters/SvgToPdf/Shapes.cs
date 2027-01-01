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
    private static void RenderChildren(XmlNode node, Ctx ctx, Dictionary<string, string> style, double[] ctm)
    {
        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType != XmlNodeType.Element) continue;
            RenderElement((XmlElement)child, ctx, style, ctm);
        }
    }

    private static void RenderElement(XmlElement elem, Ctx ctx, Dictionary<string, string> parentStyle, double[] ctm)
    {
        switch (elem.LocalName)
        {
            case "defs": case "style": case "title": case "desc": case "metadata":
            case "symbol": case "clipPath": case "mask": case "linearGradient":
            case "radialGradient": case "pattern": case "marker": case "filter":
                return; // definition containers — referenced, not painted
        }

        var style = ResolveStyle(elem, parentStyle, ctx);
        if (Prop(style, "display") == "none") return;

        var sb = ctx.Surface.Sb;
        switch (elem.LocalName)
        {
            case "g":
            case "a":
            case "svg":
            case "switch":
                // (a group of no opacity at all shows nothing, whatever opacity its elements state)
                var groupAlpha = ParseOpacity(style.GetValueOrDefault("opacity"));
                if (groupAlpha <= 0) return;
                var alphaAbove = ctx.GroupAlpha;
                ctx.GroupAlpha *= groupAlpha;
                sb.Append("q\n");
                var groupCtm = OpenGroup(elem, ctx, style, ctm);
                if (elem.LocalName == "switch")
                {
                    // Pick the first RENDERABLE alternative: skip foreignObject (Adobe
                    // Illustrator puts its private <i:pgf> payload there) and children
                    // gated on unsupported required* attributes. A foreignObject holding a
                    // plain-text label is what a browser shows, so when a <text> alternative
                    // follows it - the position its author gave the label for a reader
                    // without HTML - that text is drawn with the label's words; an empty
                    // label is what the browser shows too, so the switch draws nothing.
                    foreach (XmlNode child in elem.ChildNodes)
                    {
                        if (child is not XmlElement cand) continue;
                        if (cand.LocalName == "foreignObject")
                        {
                            // An extension the reader lacks gates the alternative off (an Illustrator
                            // payload), whatever it holds.
                            if (!string.IsNullOrEmpty(cand.GetAttribute("requiredExtensions"))) continue;
                            if (PlainTextBlocks(cand) is { Count: > 0 } blocks && blocks[0].NamespaceURI is "" or XhtmlNamespace
                                && CollapseWs(cand.InnerText).Length == 0) break;
                            if (ForeignObjectText(cand) is not { } label || TextAlternativeAfter(cand) is not { } alt) continue;
                            var labelled = (XmlElement)alt.CloneNode(false);
                            labelled.InnerText = label;
                            RenderText(labelled, ctx, ResolveStyle(alt, style, ctx), groupCtm);
                            break;
                        }
                        if (!string.IsNullOrEmpty(cand.GetAttribute("requiredExtensions"))) continue;
                        RenderElement(cand, ctx, style, groupCtm);
                        break;
                    }
                }
                else
                {
                    RenderChildren(elem, ctx, style, groupCtm);
                }
                sb.Append("Q\n");
                ctx.GroupAlpha = alphaAbove;
                break;

            case "use":
                RenderUse(elem, ctx, style, ctm);
                break;

            case "rect":
            case "circle":
            case "ellipse":
            case "line":
            case "polyline":
            case "polygon":
            case "path":
                RenderShape(elem, ctx, style, ctm);
                break;

            case "text":
                RenderText(elem, ctx, style, ctm);
                break;

            case "image":
                RenderImage(elem, ctx, style, ctm);
                break;

            case "foreignObject":
                RenderForeignObjectText(elem, ctx, style, ctm);
                break;

            default:
                // Try to render children for unknown containers
                if (elem.HasChildNodes)
                    RenderChildren(elem, ctx, style, ctm);
                break;
        }
    }

    /// <summary>The first text alternative after a switch's foreignObject, or null.</summary>
    private static XmlElement? TextAlternativeAfter(XmlElement foreignObject)
    {
        for (var next = foreignObject.NextSibling; next is not null; next = next.NextSibling)
            if (next is XmlElement { LocalName: "text" } text) return text;
        return null;
    }

    /// <summary>Emit a group prologue (transform, clip, mask, group opacity) and return
    /// the composed CTM. Caller wraps with q/Q.</summary>
    private static double[] OpenGroup(XmlElement elem, Ctx ctx, Dictionary<string, string> style, double[] ctm)
    {
        var newCtm = ApplyTransform(elem, ctx.Surface.Sb, ctm);
        // A nested <svg x= y=> establishes its viewport at that offset — the
        // x/y translate exactly like <use>'s (the legend svg at x=510).
        if (elem.LocalName == "svg")
        {
            var sx = GetLen(elem, "x", ctx.VpW);
            var sy = GetLen(elem, "y", ctx.VpH);
            if (sx != 0 || sy != 0)
            {
                ctx.Surface.Sb.Append($"1 0 0 1 {F(sx)} {F(sy)} cm\n");
                newCtm = Mul(new[] { 1.0, 0, 0, 1, sx, sy }, newCtm);
            }
            // Its viewBox maps onto its own width and height, as the root's onto the page.
            newCtm = ApplyNestedViewport(elem, elem, ctx, newCtm);
        }
        ApplyClipPath(style, ctx);
        ApplyMask(style, ctx);
        // (the group's own opacity under that of the groups round it, which ctx.GroupAlpha already holds)
        if (ParseOpacity(style.GetValueOrDefault("opacity")) < 0.999)
        {
            var gsName = RegisterAlphaGs(ctx, ctx.GroupAlpha, ctx.GroupAlpha);
            ctx.Surface.Sb.Append($"/{gsName} gs\n");
        }
        return newCtm;
    }

    private static void RenderUse(XmlElement elem, Ctx ctx, Dictionary<string, string> style, double[] ctm)
    {
        if (ctx.UseDepth > 8) return;
        var href = Href(elem);
        if (string.IsNullOrEmpty(href) || !href.StartsWith('#')) return;
        if (!ctx.Defs.TryGetValue(href[1..], out var target)) return;

        var sb = ctx.Surface.Sb;
        sb.Append("q\n");
        var newCtm = ApplyTransform(elem, sb, ctm);
        var x = GetLen(elem, "x", ctx.VpW);
        var y = GetLen(elem, "y", ctx.VpH);
        if (x != 0 || y != 0)
        {
            sb.Append($"1 0 0 1 {F(x)} {F(y)} cm\n");
            newCtm = Mul(new[] { 1.0, 0, 0, 1, x, y }, newCtm);
        }
        ctx.UseDepth++;
        if (target.LocalName == "symbol")
        {
            // A symbol is painted only through a use: its viewBox fills the use's width and
            // height, and its children are drawn as a group's.
            newCtm = ApplyNestedViewport(target, elem, ctx, newCtm);
            RenderChildren(target, ctx, ResolveStyle(target, style, ctx), newCtm);
        }
        else
        {
            RenderElement(target, ctx, style, newCtm);
        }
        ctx.UseDepth--;
        sb.Append("Q\n");
    }

    private static void RenderShape(XmlElement elem, Ctx ctx, Dictionary<string, string> style, double[] ctm)
    {
        var sr = new ShapeRenderState();
        sr.elem = elem;
        sr.ctx = ctx;
        sr.style = style;
        sr.ctm = ctm;
        var (pathData, bbox, vertices) = BuildShapePath(sr.elem, sr.ctx);
        if (pathData.Length == 0) return;

        sr.sb = sr.ctx.Surface.Sb;
        sr.sb.Append("q\n");
        sr.newCtm = ApplyTransform(sr.elem, sr.sb, sr.ctm);
        ApplyClipPath(sr.style, sr.ctx);
        ApplyMask(sr.style, sr.ctx);

        sr.visible = Prop(sr.style, "visibility") != "hidden";

        sr.fillVal = Prop(sr.style, "fill");
        sr.strokeVal = Prop(sr.style, "stroke");
        sr.hasFill = sr.visible && !IsNoPaint(sr.fillVal);
        // stroke-width:0 as a presentation ATTRIBUTE is no stroke (the list box strokes
        // nothing), but `stroke-width: 0px` set by a STYLE still strokes: the reference writes
        // `0 w` and draws the thinnest device line (probed 2026-09-17 on a dashboard chart's viewport
        // rectangle, whose style declares 0px, and which the reference strokes as a hairline).
        var strokeWidth = ParseLength(Prop(sr.style, "stroke-width"));
        bool hasStroke = sr.visible && !IsNoPaint(sr.strokeVal)
            && (strokeWidth > 0 || sr.style.ContainsKey(StrokeWidthFromStyle));
        sr.fillIsPattern = false;
        // A gradient whose stops share one opacity paints its true colours under that alpha
        // (a 0.2 sheen composites at 0.2 over the artwork, as the browser draws it); a ramp of
        // differing near-transparent stops is a sheen overlay skipped rather than painted opaque
        // over what it covers.
        var gradientAlpha = 1.0;
        if (sr.hasFill && ParseUrlRef(sr.fillVal) is { } sheenUrl
            && sr.ctx.Defs.TryGetValue(sheenUrl, out var sheenEl) && IsGradient(sheenEl))
        {
            var shared = UniformStopOpacity(sheenEl, sr.ctx);
            if (shared >= 0) gradientAlpha = shared;
            else if (MaxStopOpacity(sheenEl, sr.ctx) <= 0.25) sr.hasFill = false;
        }

        sr.tilingName = null;
        if (sr.hasFill && ParseUrlRef(sr.fillVal) is { } tileUrl
            && sr.ctx.Defs.TryGetValue(tileUrl, out var tileEl) && tileEl.LocalName == "pattern")
        {
            sr.tilingName = RegisterTilingPattern(tileEl, sr.ctx, sr.newCtm, bbox);
            if (sr.tilingName is null) sr.hasFill = false;
        }

        // Each paint's opacity is a state of its own, allocated as AlphaGsFor says - the
        // stroke's first, as the reference writes them. The element's own `opacity` still
        // scales both: a synthetic probe (2026-09-17) found the reference ignoring it, but a
        // real chart's `style="opacity: 0"` zoom rectangle is absent from the reference's own
        // render, so the real document wins until a probe settles the style-declared case.
        sr.opacity = ParseOpacity(sr.style.GetValueOrDefault("opacity"));
        sr.fillOpacity = UnderItsGroups(sr.ctx, sr.opacity * ParseOpacity(Prop(sr.style, "fill-opacity")) * gradientAlpha * ColorAlpha(sr.fillVal));
        sr.strokeOpacity = UnderItsGroups(sr.ctx, sr.opacity * ParseOpacity(Prop(sr.style, "stroke-opacity")) * ColorAlpha(sr.strokeVal));
        if (hasStroke && AlphaGsFor(sr.ctx, sr.strokeOpacity, stroke: true) is { } strokeGs)
            sr.sb.Append($"/{strokeGs} gs\n");
        // (a gradient's shared stop opacity needs a state that really carries /ca)
        if (sr.hasFill && (gradientAlpha < 1
                ? FillAlphaGsFor(sr.ctx, sr.fillOpacity)
                : AlphaGsFor(sr.ctx, sr.fillOpacity, stroke: false)) is { } fillGs)
            sr.sb.Append($"/{fillGs} gs\n");

        if (sr.hasFill)
        {
            FillShape(sr, bbox);
        }
        if (hasStroke)
        {
            StrokeShape(sr);
        }

        sr.sb.Append(pathData);

        sr.evenOdd = Prop(sr.style, "fill-rule") == "evenodd";
        if (sr.hasFill && hasStroke) sr.sb.Append(sr.evenOdd ? "B*\n" : "B\n");
        else if (hasStroke) sr.sb.Append("S\n");
        else if (sr.hasFill) sr.sb.Append(sr.evenOdd ? "f*\n" : "f\n");
        else sr.sb.Append("n\n");

        _ = sr.fillIsPattern;

        if (sr.visible && vertices.Count >= 2)
            RenderMarkers(sr.elem, sr.ctx, sr.style, sr.newCtm, vertices);

        sr.sb.Append("Q\n");
    }

    private static void RenderMarkers(XmlElement elem, Ctx ctx,
        Dictionary<string, string> style, double[] ctm, List<(double X, double Y)> v)
    {
        var start = MarkerRef(elem, style, "marker-start");
        var mid = MarkerRef(elem, style, "marker-mid");
        var end = MarkerRef(elem, style, "marker-end");
        if (start is null && mid is null && end is null) return;

        var strokeWidth = ParseLength(Prop(style, "stroke-width"));
        if (strokeWidth <= 0) strokeWidth = 1;

        double Angle((double X, double Y) a, (double X, double Y) b) =>
            Math.Atan2(b.Y - a.Y, b.X - a.X) * 180.0 / Math.PI;

        if (start is not null)
            RenderOneMarker(start, ctx, ctm, v[0], Angle(v[0], v[1]), strokeWidth, isStart: true);
        if (mid is not null)
            for (var i = 1; i + 1 < v.Count; i++)
                RenderOneMarker(mid, ctx, ctm, v[i], Angle(v[i], v[i + 1]), strokeWidth, isStart: false);
        if (end is not null)
            RenderOneMarker(end, ctx, ctm, v[^1], Angle(v[^2], v[^1]), strokeWidth, isStart: false);
    }

    private static XmlElement? MarkerRef(XmlElement elem, Dictionary<string, string> style, string prop)
    {
        var v = elem.GetAttribute(prop);
        if (string.IsNullOrEmpty(v)) v = style.GetValueOrDefault(prop) ?? "";
        var id = ParseUrlRef(v);
        if (id is null) return null;
        return DefsLookup(elem, id);
    }

    private static XmlElement? DefsLookup(XmlElement scope, string id)
    {
        var doc = scope.OwnerDocument;
        if (doc?.DocumentElement is null) return null;
        foreach (var node in doc.DocumentElement.SelectNodes(".//*")!.Cast<XmlNode>())
            if (node is XmlElement el && el.GetAttribute("id") == id)
                return el;
        return null;
    }

    private static void RenderOneMarker(XmlElement marker, Ctx ctx, double[] ctm,
        (double X, double Y) at, double tangentDeg, double strokeWidth, bool isStart)
    {
        if (marker.LocalName != "marker") return;
        var sb = ctx.Surface.Sb;

        var orient = marker.GetAttribute("orient");
        double angle;
        if (orient is "auto" or "auto-start-reverse" or "")
            angle = tangentDeg + (isStart && orient == "auto-start-reverse" ? 180 : 0);
        else
            angle = ParseLength(orient);

        var mw = marker.HasAttribute("markerWidth") ? ParseLength(marker.GetAttribute("markerWidth")) : 3;
        var mh = marker.HasAttribute("markerHeight") ? ParseLength(marker.GetAttribute("markerHeight")) : 3;
        var refX = ParseLength(marker.GetAttribute("refX"));
        var refY = ParseLength(marker.GetAttribute("refY"));
        double vbW = mw, vbH = mh;
        var vb = marker.GetAttribute("viewBox");
        if (!string.IsNullOrEmpty(vb))
        {
            var parts = vb.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 4)
            {
                vbW = ParseLength(parts[2]);
                vbH = ParseLength(parts[3]);
            }
        }
        if (vbW <= 0) vbW = mw;
        if (vbH <= 0) vbH = mh;

        // markerUnits=strokeWidth (the default) scales the marker with the line width.
        var unitScale = marker.GetAttribute("markerUnits") == "userSpaceOnUse" ? 1.0 : strokeWidth;
        var sx = unitScale * mw / vbW;
        var sy = unitScale * mh / vbH;

        var rad = angle * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);

        sb.Append("q\n");
        sb.Append($"1 0 0 1 {F(at.X)} {F(at.Y)} cm\n");
        sb.Append($"{F(cos)} {F(sin)} {F(-sin)} {F(cos)} 0 0 cm\n");
        sb.Append($"{F(sx)} 0 0 {F(sy)} 0 0 cm\n");
        sb.Append($"1 0 0 1 {F(-refX)} {F(-refY)} cm\n");

        var markerCtm = Mul(new[] { 1.0, 0, 0, 1, -refX, -refY },
            Mul(new[] { sx, 0, 0, sy, 0, 0 },
                Mul(new[] { cos, sin, -sin, cos, 0, 0 },
                    Mul(new[] { 1.0, 0, 0, 1, at.X, at.Y }, ctm))));

        var markerStyle = ResolveStyle(marker,
            new Dictionary<string, string>(InitialStyle, StringComparer.Ordinal), ctx);
        RenderChildren(marker, ctx, markerStyle, markerCtm);
        sb.Append("Q\n");
    }

    private static void EmitStrokeState(Dictionary<string, string> style, StringBuilder sb)
    {
        var sw = Prop(style, "stroke-width");
        if (!string.IsNullOrEmpty(sw))
            sb.Append($"{F(Math.Max(0.0, ParseLength(sw)))} w ");
        var cap = Prop(style, "stroke-linecap");
        if (cap == "round") sb.Append("1 J ");
        else if (cap == "square") sb.Append("2 J ");
        var join = Prop(style, "stroke-linejoin");
        if (join == "round") sb.Append("1 j ");
        else if (join == "bevel") sb.Append("2 j ");
        var dash = Prop(style, "stroke-dasharray");
        if (!string.IsNullOrEmpty(dash) && dash != "none")
        {
            var nums = SafeRegex.Matches(dash, @"[\d.]+").Cast<Match>()
                .Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
            if (nums.Length > 0)
                sb.Append($"[{string.Join(" ", nums.Select(F))}] {F(DashPhase(Prop(style, "stroke-dashoffset"), nums))} d ");
        }
        sb.Append('\n');
    }

    /// <summary>The phase a stroke-dashoffset gives the dash pattern: the offset taken round the pattern's
    /// length (an odd list repeats once to make the pattern), so a negative offset starts as far back.</summary>
    private static double DashPhase(string offset, double[] dashes)
    {
        double length = dashes.Sum() * (dashes.Length % 2 == 1 ? 2 : 1);
        if (length <= 0) return 0;
        var phase = ParseLength(offset) % length;
        return phase < 0 ? phase + length : phase;
    }

    private sealed class BboxAcc
    {
        public double MinX = double.MaxValue, MinY = double.MaxValue,
            MaxX = double.MinValue, MaxY = double.MinValue;
        public void Add(double x, double y)
        {
            if (x < MinX) MinX = x;
            if (y < MinY) MinY = y;
            if (x > MaxX) MaxX = x;
            if (y > MaxY) MaxY = y;
        }
        public double[] ToArray() => MinX > MaxX
            ? new[] { 0.0, 0, 1, 1 }
            : new[] { MinX, MinY, Math.Max(MaxX - MinX, 1e-6), Math.Max(MaxY - MinY, 1e-6) };
    }

    private static double Diag(Ctx ctx) =>
        Math.Sqrt(ctx.VpW * ctx.VpW + ctx.VpH * ctx.VpH) / Math.Sqrt(2);

    private static void ApplyClipPath(Dictionary<string, string> style, Ctx ctx)
    {
        var refId = ParseUrlRef(style.GetValueOrDefault("clip-path"));
        if (refId is null || !ctx.Defs.TryGetValue(refId, out var clipEl) || clipEl.LocalName != "clipPath")
            return;
        var sb = ctx.Surface.Sb;
        var any = false;
        var evenOdd = false;
        foreach (XmlNode child in clipEl.ChildNodes)
        {
            if (child is not XmlElement shape) continue;
            // clip-rule, on the shape or inherited from the clipPath: evenodd clips with W*.
            var rule = shape.GetAttribute("clip-rule");
            if (rule.Length == 0) rule = clipEl.GetAttribute("clip-rule");
            evenOdd |= rule.Trim() == "evenodd";
            var (pathData, _, _) = BuildShapePath(shape, ctx);
            if (pathData.Length == 0 && shape.LocalName == "use")
            {
                var href = Href(shape);
                if (href is { Length: > 1 } && href.StartsWith('#')
                    && ctx.Defs.TryGetValue(href[1..], out var t))
                    (pathData, _, _) = BuildShapePath(t, ctx);
            }
            if (pathData.Length == 0) continue;
            // A transform on the clip shape or on the clipPath maps the shape's geometry. The clip is set in
            // the space it is used in (W n) and its shapes are one path, so the points themselves are mapped.
            sb.Append(ClipShapeMatrix(shape, clipEl) is { } matrix ? MappedPath(pathData, matrix) : pathData);
            any = true;
        }
        if (any) sb.Append(evenOdd ? "W* n\n" : "W n\n");
    }

    /// <summary>The transform a clip shape states composed with the one its clipPath states; null when neither does.</summary>
    private static double[]? ClipShapeMatrix(XmlElement shape, XmlElement clipPath)
    {
        var own = ParseTransformMatrix(shape.GetAttribute("transform"));
        var whole = ParseTransformMatrix(clipPath.GetAttribute("transform"));
        if (own is null) return whole;
        return whole is null ? own : Mul(own, whole);
    }

    /// <summary>A shape's path operators with every point mapped through <paramref name="m"/>. A rectangle,
    /// which a rotation or a skew leaves no rectangle, becomes its four corners.</summary>
    private static string MappedPath(string path, double[] m)
    {
        var mapped = new StringBuilder(path.Length);
        var operands = new List<double>();
        foreach (var token in path.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                operands.Add(number);
                continue;
            }
            if (token == "re" && operands is [var x, var y, var w, var h])
            {
                mapped.Append($"{MappedPoint(m, x, y)} m {MappedPoint(m, x + w, y)} l {MappedPoint(m, x + w, y + h)} l {MappedPoint(m, x, y + h)} l h ");
            }
            else
            {
                for (var i = 0; i + 1 < operands.Count; i += 2) mapped.Append(MappedPoint(m, operands[i], operands[i + 1])).Append(' ');
                mapped.Append(token).Append(' ');
            }
            operands.Clear();
        }
        return mapped.ToString();
    }

    private static string MappedPoint(double[] m, double x, double y) =>
        $"{F(m[0] * x + m[2] * y + m[4])} {F(m[1] * x + m[3] * y + m[5])}";

    private static void ApplyMask(Dictionary<string, string> style, Ctx ctx)
    {
        var refId = ParseUrlRef(style.GetValueOrDefault("mask"));
        if (refId is null || !ctx.Defs.TryGetValue(refId, out var maskEl) || maskEl.LocalName != "mask")
            return;
        if (ctx.MaskDepth > 3) return;

        // Render the mask content into its own Form XObject; the luminance of the
        // result becomes the alpha of everything drawn afterwards in this q…Q scope.
        var maskSurface = new Surface();
        var saved = ctx.Surface;
        ctx.Surface = maskSurface;
        ctx.MaskDepth++;
        var maskStyle = new Dictionary<string, string>(InitialStyle, StringComparer.Ordinal);
        // Mask content coordinates are user-space at reference time (default
        // maskContentUnits=userSpaceOnUse); the form inherits the ambient CTM.
        RenderChildren(maskEl, ctx, maskStyle, Identity6());
        ctx.MaskDepth--;
        ctx.Surface = saved;

        var formDict = new PdfDictionary();
        formDict.Set("Type", new PdfName("XObject"));
        formDict.Set("Subtype", new PdfName("Form"));
        formDict.Set("FormType", new PdfInteger(1));
        var bboxArr = new PdfArray();
        // Generous BBox in current user space: the whole viewport plus margin.
        bboxArr.Add(new PdfReal(-ctx.VpW)); bboxArr.Add(new PdfReal(-ctx.VpH));
        bboxArr.Add(new PdfReal(2 * ctx.VpW)); bboxArr.Add(new PdfReal(2 * ctx.VpH));
        formDict.Set("BBox", bboxArr);
        var group = new PdfDictionary();
        group.Set("S", new PdfName("Transparency"));
        group.Set("CS", new PdfName("DeviceGray"));
        formDict.Set("Group", group);
        if (maskSurface.Resources.Keys.Any())
            formDict.Set("Resources", maskSurface.Resources);
        var contentBytes = Compat.Latin1.GetBytes(maskSurface.Sb.ToString());
        formDict.Set("Length", new PdfInteger(contentBytes.Length));
        var form = new PdfStream(formDict, contentBytes);

        var smask = new PdfDictionary();
        smask.Set("S", new PdfName("Luminosity"));
        smask.Set("G", form);
        var gs = new PdfDictionary();
        gs.Set("Type", new PdfName("ExtGState"));
        gs.Set("SMask", smask);

        var name = $"GSm{ctx.GsCounter++}";
        var gsRes = GetOrCreate(ctx.Surface.Resources, "ExtGState");
        while (gsRes.ContainsKey(name)) name = $"GSm{ctx.GsCounter++}";
        gsRes.Set(name, gs);
        ctx.Surface.Sb.Append($"/{name} gs\n");
    }
}
