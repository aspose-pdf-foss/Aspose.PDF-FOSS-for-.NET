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
// The stages of the SVG text render: one run's emit and the tspan walk.
    private static void EmitSvgTextRun(SvgTextRenderState sx, string text, Dictionary<string, string> runStyle)
    {
        if (text.Length == 0) return;
        // U+A880 is the exporter's PUA stand-in for a space-like glyph slot
        // (see SvgDevice.ShowText); map it back to a plain space on import.
        text = text.Replace('ꢀ', ' ');
        sx.fontSize = ParseLength(Prop(runStyle, "font-size"));
        if (sx.fontSize <= 0) sx.fontSize = 16;
        // Text read right to left is drawn in its visual order, which the stated places do not follow.
        if (Text.BidiReorderer.ContainsRtl(text)) sx.glyphXs.Clear();
        if (sx.glyphXs.Count > 0)
        {
            EmitPlacedGlyphs(sx, text, runStyle);
            return;
        }
        if (text.Trim().Length == 0)
        {
            // White space between runs draws nothing but advances the pen.
            sx.chunkAnchor ??= Prop(runStyle, "text-anchor");
            sx.curX += MeasureText(text, MapFont(runStyle), sx.fontSize);
            return;
        }

        ResolveRunFace(sx, text, runStyle);
        EmitFacedRun(sx, text, runStyle);
    }

    /// <summary>The face a run is drawn in: the one the document declares for its family, else - for characters
    /// the standard faces cannot encode - an installed face that has them all, else a standard face.</summary>
    private static void ResolveRunFace(SvgTextRenderState sx, string text, Dictionary<string, string> runStyle)
    {
        sx.uniTtf = ResolveDeclaredFace(sx.ctx, Prop(runStyle, "font-family"));
        sx.declaredFaceName = sx.uniTtf is null ? null : DeclaredFaceName(sx.ctx, Prop(runStyle, "font-family"));
        if (sx.uniTtf is null && NeedsUnicodeSvg(text)) sx.uniTtf = ResolveSvgUnicodeTtf(text);
        sx.baseFont = MapFont(runStyle);
        sx.fontDict = GetOrCreate(sx.ctx.Surface.Resources, "Font");
        sx.fontRes = sx.uniTtf is null ? EnsureFontResource(sx.ctx, sx.baseFont) : "";
        sx.embedName = sx.declaredFaceName ?? "SvgUni";
    }

    /// <summary>Draws a run in the face resolved for it where the pen stands, and moves the pen past it.</summary>
    private static void EmitFacedRun(SvgTextRenderState sx, string text, Dictionary<string, string> runStyle)
    {
        sx.display = text;
        if (sx.uniTtf is not null)
        {
            if (IsPureRtlSvg(text)) sx.display = ToVisualRtlSvg(text);
            else if (Text.BidiReorderer.ContainsRtl(text)) sx.display = VisualizeMixedRtlSvg(text);
            else sx.display = text;
        }

        // (a run drawn as outlines is measured by them, and its face is not embedded for the measure)
        if (OutlineFace(sx, sx.display) is var (_, outlineParser)) sx.width = OutlinedWidth(outlineParser, sx.display, sx.fontSize);
        else sx.width = sx.uniTtf is null
            ? MeasureText(text, sx.baseFont, sx.fontSize)
            : Text.Type0FontEmbedder.MeasureText(sx.fontDict, sx.uniTtf, sx.embedName, sx.display, sx.fontSize,
                stripSpacesInBaseFont: true, resNameHint: NextCompositeResName(sx.fontDict, sx.uniTtf));
        FitToTextLength(sx, text);
        sx.anchor = Prop(runStyle, "text-anchor");
        sx.chunkAnchor ??= sx.anchor;
        sx.x = sx.curX;

        sx.visible = Prop(runStyle, "visibility") != "hidden";
        if (sx.visible)
        {
            DrawSvgTextRun(sx, text, runStyle);
        }
        sx.curX += sx.width;
    }

    /// <summary>How far, in font sizes, a stated place may stand off the pen and still be the pen's own place.</summary>
    private const double GlyphPlaceToleranceEm = 0.005;

    /// <summary>The x positions an element states for its characters when it states more than one: the first is
    /// where the pen already stands. A text fitted to a stated length keeps the single position.</summary>
    private static Queue<double> StatedGlyphXs(SvgTextRenderState sx, XmlElement elem)
    {
        var places = new Queue<double>();
        var list = elem.GetAttribute("x").Split(new[] { ' ', ',', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        if (list.Length < 2 || sx.elem.HasAttribute("textLength")) return places;
        places.Enqueue(sx.curX);
        foreach (var item in list.Skip(1))
            places.Enqueue(item.EndsWith('%') ? ParseLength(item[..^1]) / 100.0 * sx.ctx.VpW : ParseLength(item));
        return places;
    }

    /// <summary>A run whose element states an x for each character: a character stands at its stated x, not where
    /// the one before it ends. The characters whose stated places are the pen's own are drawn as one piece; a new
    /// piece, a text chunk of its own, starts where a stated x departs from the pen - and at every character of a
    /// text anchored at its middle or end, each being anchored on its own place. The characters that draw nothing
    /// are pieces of their own, stepped over.</summary>
    private static void EmitPlacedGlyphs(SvgTextRenderState sx, string text, Dictionary<string, string> runStyle)
    {
        ResolveRunFace(sx, text, runStyle);
        var eachOnItsOwn = Prop(runStyle, "text-anchor") is "middle" or "end";
        var tolerance = sx.fontSize * GlyphPlaceToleranceEm;
        var from = 0;
        var pen = sx.curX;
        var blank = false;
        for (var i = 0; i < text.Length; i++)
        {
            var placed = sx.glyphXs.Count > 0;
            var stated = placed ? sx.glyphXs.Dequeue() : pen;
            var apart = placed && !char.IsLowSurrogate(text[i]) && (eachOnItsOwn || Math.Abs(stated - pen) > tolerance);
            var nowBlank = DrawsNothing(sx, text[i]);
            if (apart || nowBlank != blank)
            {
                if (!blank) EmitGlyphPiece(sx, text[from..i], runStyle);
                EndSvgTextChunk(sx);
                sx.curX = pen = stated;
                StartSvgTextChunk(sx);
                from = i;
                blank = nowBlank;
            }
            pen += GlyphAdvance(sx, text, i);
        }
        if (!blank) EmitGlyphPiece(sx, text[from..], runStyle);
        sx.curX = pen;
    }

    /// <summary>A character the document's own face has no glyph for, and that no other face has a shape for
    /// either - white space, or a private-use character, which means something in that one face alone - draws
    /// nothing: the face's missing-glyph box is not put in its place.</summary>
    private static bool DrawsNothing(SvgTextRenderState sx, char c)
    {
        if (sx.declaredFaceName is null || sx.uniTtf is null) return false;
        if (!char.IsWhiteSpace(c) && char.GetUnicodeCategory(c) != UnicodeCategory.PrivateUse) return false;
        // (read off the face's own outline reader, the same lookup the embedder makes, without seating the face on the
        //  page: a run drawn as outlines embeds no font)
        if (OutlineParserFor(sx.ctx, sx.uniTtf) is { } reader) return reader.GlyphIdOrLookAlike(c) == 0;
        return !Text.Type0FontEmbedder.HasGlyph(sx.fontDict, sx.uniTtf, sx.embedName, c,
            stripSpacesInBaseFont: true, resNameHint: NextCompositeResName(sx.fontDict, sx.uniTtf));
    }

    /// <summary>A piece of white space alone draws nothing: the next stated place, or the pen, steps over it.</summary>
    private static void EmitGlyphPiece(SvgTextRenderState sx, string piece, Dictionary<string, string> runStyle)
    {
        if (piece.Trim().Length > 0) EmitFacedRun(sx, piece, runStyle);
    }

    /// <summary>The advance of the run's character at <paramref name="i"/> in the run's face; a surrogate pair's
    /// advance is its first half's.</summary>
    private static double GlyphAdvance(SvgTextRenderState sx, string text, int i)
    {
        if (char.IsLowSurrogate(text[i])) return 0;
        var glyph = text.Substring(i, char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? 2 : 1);
        if (OutlineFace(sx, glyph) is var (_, outlineParser)) return OutlinedWidth(outlineParser, glyph, sx.fontSize);
        return sx.uniTtf is null
            ? MeasureText(glyph, sx.baseFont, sx.fontSize)
            : Text.Type0FontEmbedder.MeasureText(sx.fontDict, sx.uniTtf, sx.embedName, glyph, sx.fontSize,
                stripSpacesInBaseFont: true, resNameHint: NextCompositeResName(sx.fontDict, sx.uniTtf));
    }

    /// <summary>A &lt;text&gt; whose whole content is this one run and that states a textLength draws the run at that
    /// length: spacingAndGlyphs scales the glyphs (Tz), spacing - the default - spreads the difference over the gaps
    /// between the characters (Tc). The run's width becomes the stated length, so its anchoring follows it.</summary>
    private static void FitToTextLength(SvgTextRenderState sx, string text)
    {
        sx.lengthAdjust = "";
        if (!sx.elem.HasAttribute("textLength") || sx.elem.ChildNodes.OfType<XmlElement>().Any() || text.Length == 0
            || sx.width <= 0)
            return;
        var target = GetFirstLen(sx.elem, "textLength", sx.ctx.VpW);
        if (target <= 0) return;
        if (sx.elem.GetAttribute("lengthAdjust") == "spacingAndGlyphs")
            sx.lengthAdjust = $"{F(target / sx.width * 100)} Tz ";
        else if (text.Length > 1)
            sx.lengthAdjust = $"{F((target - sx.width) / (text.Length - 1))} Tc ";
        else return;
        sx.width = target;
    }

    private static void WalkSvgTspans(SvgTextRenderState sx, XmlNode node, Dictionary<string, string> nodeStyle)
    {
        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            {
                EmitSvgTextRun(sx, sx.collapsed.GetValueOrDefault(child, ""), nodeStyle);
            }
            else if (child is XmlElement tspan && child.LocalName is "tspan" or "textPath" or "a")
            {
                var childStyle = ResolveStyle(tspan, nodeStyle, sx.ctx);
                var placed = tspan.HasAttribute("x") || tspan.HasAttribute("y");
                if (placed) EndSvgTextChunk(sx);
                if (tspan.HasAttribute("x")) sx.curX = GetFirstTextLen(tspan, "x", sx.ctx.VpW, childStyle);
                if (tspan.HasAttribute("y")) sx.curY = GetFirstTextLen(tspan, "y", sx.ctx.VpH, childStyle);
                sx.curX += GetFirstTextLen(tspan, "dx", sx.ctx.VpW, childStyle);
                sx.curY += GetFirstTextLen(tspan, "dy", sx.ctx.VpH, childStyle);
                if (placed) StartSvgTextChunk(sx);
                if (tspan.HasAttribute("x")) sx.glyphXs = StatedGlyphXs(sx, tspan);
                WalkSvgTspans(sx, tspan, childStyle);
                // The places a tspan states are its own characters': what is left of them goes with it.
                if (tspan.HasAttribute("x")) sx.glyphXs.Clear();
            }
        }
    }

    /// <summary>Opens a text chunk where the pen stands: the runs up to the next absolute position are anchored as one.</summary>
    private static void StartSvgTextChunk(SvgTextRenderState sx)
    {
        sx.chunkAt = sx.sb.Length;
        sx.chunkStartX = sx.curX;
        sx.chunkAnchor = null;
    }

    /// <summary>
    /// Closes the open text chunk: a middle or end anchor moves all of its runs back by half or all of the chunk's
    /// advance, so a label of several tspans is centred or ended as one line, not each run on its own start. Text
    /// placed by its matrix (this library's own SVG) is not moved.
    /// </summary>
    private static void EndSvgTextChunk(SvgTextRenderState sx)
    {
        var at = sx.chunkAt;
        sx.chunkAt = -1;
        if (at < 0 || sx.tmMatrix is not null || sx.sb.Length == at) return;
        var advance = sx.curX - sx.chunkStartX;
        var shift = sx.chunkAnchor switch { "middle" => -advance / 2, "end" => -advance, _ => 0.0 };
        if (shift == 0) return;
        sx.sb.Insert(at, $"q 1 0 0 1 {F(shift)} 0 cm\n");
        sx.sb.Append("Q\n");
    }

    /// <summary>
    /// The characters of each text node of a text element, its white space collapsed across the whole text as
    /// SVG does: every run of white space becomes one space, a space that follows one is dropped - even in the
    /// next tspan - and the text's leading and trailing spaces go. A space between two runs (`Source: ` before a
    /// link's tspan) stays. Under xml:space="preserve" only line breaks and tabs become spaces.
    /// </summary>
    private static Dictionary<XmlNode, string> CollapsedTextNodes(XmlElement text)
    {
        var nodes = new List<XmlNode>();
        CollectTextNodes(text, nodes);
        var result = new Dictionary<XmlNode, string>();
        if (text.GetAttribute("xml:space") == "preserve")
        {
            foreach (var node in nodes) result[node] = SafeRegex.Replace(node.Value ?? "", @"[\r\n\t]", " ");
            return result;
        }
        var afterSpace = true;
        foreach (var node in nodes)
        {
            var s = SafeRegex.Replace(node.Value ?? "", @"\s+", " ");
            if (afterSpace) s = s.TrimStart(' ');
            if (s.Length > 0) afterSpace = s[s.Length - 1] == ' ';
            result[node] = s;
        }
        for (var i = nodes.Count - 1; i >= 0; i--)
        {
            var trimmed = result[nodes[i]].TrimEnd(' ');
            result[nodes[i]] = trimmed;
            if (trimmed.Length > 0) break;
        }
        return result;
    }

    private static void CollectTextNodes(XmlNode node, List<XmlNode> nodes)
    {
        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) nodes.Add(child);
            else if (child is XmlElement && child.LocalName is "tspan" or "textPath" or "a") CollectTextNodes(child, nodes);
        }
    }

    /// <summary></summary>
    private static void DrawSvgTextRun(SvgTextRenderState sx, string text, Dictionary<string, string> runStyle)
    {
        var fillVal = Prop(runStyle, "fill");
        double fr = 0, fg = 0, fb = 0;
        var noFill = IsNoPaint(fillVal);
        if (!noFill && ParseUrlRef(fillVal) is null)
            (fr, fg, fb) = ParseColor(fillVal);

        var opacity = UnderItsGroups(sx.ctx, ParseOpacity(runStyle.GetValueOrDefault("opacity"))
                      * ParseOpacity(Prop(runStyle, "fill-opacity")) * (noFill ? 1 : ColorAlpha(fillVal)));

        sx.sb.Append("q\n");
        if (opacity < 0.999)
            sx.sb.Append($"/{RegisterAlphaGs(sx.ctx, opacity, opacity)} gs\n");
        if (!noFill)
            sx.sb.Append($"{F(fr)} {F(fg)} {F(fb)} rg ");

        if (!noFill && TryAppendRunOutlines(sx)) { AppendRunDecoration(sx, runStyle); return; }

        // The glyph payload: WinAnsi (escaped) string, or 2-byte Type0 hex codes.
        string glyphOp;
        string useFontRes;
        if (sx.uniTtf is not null)
        {
            var (rn, hex) = Text.Type0FontEmbedder.Embed(sx.fontDict, sx.uniTtf, sx.embedName, sx.display,
                stripSpacesInBaseFont: true, resNameHint: NextCompositeResName(sx.fontDict, sx.uniTtf));
            useFontRes = rn;
            glyphOp = $"<{Compat.ToHexString(hex)}>";
        }
        else
        {
            useFontRes = sx.fontRes;
            glyphOp = $"({EscapePdfString(text)})";
        }

        if (sx.tmMatrix is not null)
        {
            // FOSS-generated SVG (round-trip): a matrix() transform on <text> is the
            // PDF text matrix with its y-column negated (see SvgDevice) — negate it
            // back to recover the text matrix and place the run with Tm.
            sx.sb.Append($"BT /{useFontRes} {F(sx.fontSize)} Tf " +
                $"{F(sx.tmMatrix[0])} {F(sx.tmMatrix[1])} {F(-sx.tmMatrix[2])} {F(-sx.tmMatrix[3])} {F(sx.tmMatrix[4])} {F(sx.tmMatrix[5])} Tm ");
        }
        else
        {
            // Draw with a LOCAL y-flip (1 0 0 -1) so the glyphs are upright —
            // cancelling the page's scale(1,-1); without the flip the text
            // renders mirrored/upside-down.
            sx.sb.Append($"BT /{useFontRes} {F(sx.fontSize)} Tf 1 0 0 -1 {F(sx.x)} {F(sx.curY)} Tm ");
        }
        sx.sb.Append($"{sx.lengthAdjust}{glyphOp} Tj ET\n");
        AppendRunDecoration(sx, runStyle);
    }

    /// <summary>A run drawn as its glyphs' outlines - it looks the same and is no text to a reader copying the page:
    /// the text of a drawing the page hides from assistive technology (`aria-hidden="true"` on it or round it - a
    /// page drawn under the text layer that carries its words), and a run the document's own face draws in
    /// private-use codes alone (a viewer renumbers glyphs of a PDF's embedded font into U+E000 and on, codes that stand
    /// for no character). False where the run is other text, or no TrueType outlines are found for it, and the run is
    /// written as text.</summary>
    private static bool TryAppendRunOutlines(SvgTextRenderState sx)
    {
        if (OutlineFace(sx, sx.display) is not var (ttf, parser)) return false;
        var scale = sx.fontSize / (parser.UnitsPerEm > 0 ? parser.UnitsPerEm : DefaultUnitsPerEm);
        var ops = new StringBuilder();
        var x = sx.x;
        for (var i = 0; i < sx.display.Length; i++)
        {
            var gid = parser.GlyphIdOrLookAlike(CodePointAt(sx.display, ref i));
            // (each glyph is one form, drawn wherever it stands, in the run's fill; the run's local y flip, as its text
            //  matrix has it, stands the outline upright on the page)
            if (GlyphForm(sx.ctx, ttf, parser, gid) is { } form)
                ops.Append($"q {F(scale)} 0 0 {F(-scale)} {F(x)} {F(sx.curY)} cm /{form} Do Q\n");
            x += parser.GetAdvanceWidth(gid) * scale;
        }
        sx.sb.Append(ops);
        return true;
    }

    private const double DefaultUnitsPerEm = 1000;

    /// <summary>The face a run is drawn in as outlines (TryAppendRunOutlines) - the document's own, or for a hidden run
    /// in a standard face the installed face that stands for it - with its outline reader; null when the run is
    /// written as text: it is no hidden or private-use run, it is placed by its matrix or fitted to a length, or the
    /// face holds no TrueType outline for one of its characters.</summary>
    private static (byte[] Ttf, Text.GlyphOutlineParser Parser)? OutlineFace(SvgTextRenderState sx, string display)
    {
        if (sx.tmMatrix is not null || sx.elem.HasAttribute("textLength")) return null;
        if (sx.uniTtf is null || !AllPrivateUse(display))
        {
            if (!AriaHidden(sx.elem)) return null;
        }
        var ttf = sx.uniTtf ?? StandardFaceProgram(sx.baseFont);
        if (ttf is null || OutlineParserFor(sx.ctx, ttf) is not { HasGlyphOutlines: true } parser) return null;
        for (var i = 0; i < display.Length; i++)
        {
            var cp = CodePointAt(display, ref i);
            if (parser.GlyphIdOrLookAlike(cp) == 0 && !char.IsWhiteSpace(display[i])) return null;
        }
        return (ttf, parser);
    }

    /// <summary>A run's advance in the face it is outlined in: its glyphs' own widths, nothing embedded.</summary>
    private static double OutlinedWidth(Text.GlyphOutlineParser parser, string display, double fontSize)
    {
        double units = 0;
        for (var i = 0; i < display.Length; i++) units += parser.GetAdvanceWidth(parser.GlyphIdOrLookAlike(CodePointAt(display, ref i)));
        return units * fontSize / (parser.UnitsPerEm > 0 ? parser.UnitsPerEm : DefaultUnitsPerEm);
    }

    /// <summary>The code point at <paramref name="i"/>, a surrogate pair's whole (i then stands on its second half).</summary>
    private static int CodePointAt(string text, ref int i)
        => char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? char.ConvertToUtf32(text[i], text[++i]) : text[i];

    /// <summary>The form that fills one glyph's outline in font units, made once per surface, or null for a glyph with
    /// no outline (a space).</summary>
    private static string? GlyphForm(Ctx ctx, byte[] ttf, Text.GlyphOutlineParser parser, int gid)
    {
        var key = (ctx.Surface.Resources, ttf, gid);
        if (ctx.GlyphForms.TryGetValue(key, out var known)) return known;
        string? name = null;
        if (parser.GetOutline(gid) is { Contours.Length: > 0 } outline)
        {
            var content = new StringBuilder();
            PsToPdf.PsGlyphOutline.AppendToContent(content, outline, 1, flipY: false);
            content.Append('f');
            var dict = new PdfDictionary();
            dict.Set("Type", new PdfName("XObject"));
            dict.Set("Subtype", new PdfName("Form"));
            var bbox = new PdfArray();
            foreach (var v in new[] { outline.XMin, outline.YMin, outline.XMax, outline.YMax }) bbox.Add(new PdfReal(v));
            dict.Set("BBox", bbox);
            var bytes = Compat.Latin1.GetBytes(content.ToString());
            dict.Set("Length", new PdfInteger(bytes.Length));
            var xobjects = GetOrCreate(ctx.Surface.Resources, "XObject");
            name = "Gl" + xobjects.Keys.Count();
            while (xobjects.ContainsKey(name)) name += "_";
            xobjects.Set(name, new PdfStream(dict, bytes));
        }
        ctx.GlyphForms[key] = name;
        return name;
    }

    /// <summary>The element or one round it states `aria-hidden="true"`.</summary>
    private static bool AriaHidden(XmlElement? el)
    {
        for (XmlNode? n = el; n is XmlElement e; n = e.ParentNode)
            if (e.GetAttribute("aria-hidden").Trim().Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>The installed program a standard face's name stands for (Helvetica-Bold: Arial, bold), or null.</summary>
    private static byte[]? StandardFaceProgram(string baseFont)
    {
        var family = baseFont.StartsWith("Times", StringComparison.Ordinal) ? "Times New Roman"
            : baseFont.StartsWith("Courier", StringComparison.Ordinal) ? "Courier New" : "Arial";
        var style = (baseFont.Contains("Bold") ? Text.FontStyles.Bold : Text.FontStyles.Regular)
            | (baseFont.Contains("Italic") || baseFont.Contains("Oblique") ? Text.FontStyles.Italic : Text.FontStyles.Regular);
        try { return Text.FontRepository.TryFindFont(family, style)?.SourceFontData?.TtfData; }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or InvalidOperationException) { return null; }
    }

    /// <summary>Every character but white space a private-use one (the BMP area and planes 15 and 16), and one at least.</summary>
    private static bool AllPrivateUse(string text)
    {
        var any = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c)) continue;
            var cp = char.IsHighSurrogate(c) && i + 1 < text.Length ? char.ConvertToUtf32(c, text[++i]) : c;
            if (cp is not ((>= 0xE000 and <= 0xF8FF) or >= 0xF0000)) return false;
            any = true;
        }
        return any;
    }

    /// <summary>The outline reader of a face the document declares, read once per conversion.</summary>
    private static Text.GlyphOutlineParser? OutlineParserFor(Ctx ctx, byte[] ttf)
    {
        if (ctx.OutlineParsers.TryGetValue(ttf, out var known)) return known;
        Text.GlyphOutlineParser? parser;
        try { parser = new Text.GlyphOutlineParser(ttf); }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidOperationException or FormatException) { parser = null; }
        ctx.OutlineParsers[ttf] = parser;
        return parser;
    }

    /// <summary>The run's text-decoration lines as filled rects in user space, and the run's state closed.</summary>
    private static void AppendRunDecoration(SvgTextRenderState sx, Dictionary<string, string> runStyle)
    {
        var deco = Prop(runStyle, "text-decoration");
        if (deco.Contains("line-through") || deco.Contains("underline"))
        {
            var t = Math.Max(sx.fontSize * 0.06, 0.5);
            if (deco.Contains("line-through"))
                sx.sb.Append($"{F(sx.x)} {F(sx.curY - sx.fontSize * 0.30 - t / 2)} {F(sx.width)} {F(t)} re f\n");
            if (deco.Contains("underline"))
                sx.sb.Append($"{F(sx.x)} {F(sx.curY + sx.fontSize * 0.11 - t / 2)} {F(sx.width)} {F(t)} re f\n");
        }
        sx.sb.Append("Q\n");
    }
}
