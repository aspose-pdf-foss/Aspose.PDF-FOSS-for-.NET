using System.Globalization;
using System.Text;
using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Devices;

public sealed partial class SvgDevice
{
    private static readonly double[] Identity = { 1, 0, 0, 1, 0, 0 };

    /// <summary>Compose two affine matrices (PDF row-vector convention): m1 × m2.</summary>
    private static double[] MulAffine(double[] m1, double[] m2) => new[]
    {
        m1[0] * m2[0] + m1[1] * m2[2],
        m1[0] * m2[1] + m1[1] * m2[3],
        m1[2] * m2[0] + m1[3] * m2[2],
        m1[2] * m2[1] + m1[3] * m2[3],
        m1[4] * m2[0] + m1[5] * m2[2] + m2[4],
        m1[4] * m2[1] + m1[5] * m2[3] + m2[5],
    };

    /// <summary>A colour as #RRGGBB, the colour syntax SVG 1.1 knows: a path or a text run states its alpha
    /// in its fill-opacity or stroke-opacity.</summary>
    private static string FormatOpaqueHex(double r, double g, double b) =>
        $"#{ClampByte(r):X2}{ClampByte(g):X2}{ClampByte(b):X2}";

    private static int ClampByte(double v) => Compat.Clamp((int)Math.Round(v * 255), 0, 255);

    /// <summary>
    /// Set an RGB colour from the numeric operands of an <c>sc</c>/<c>scn</c>
    /// operator, inferring the model from the component count. A trailing pattern
    /// name (scn) or zero numeric operands leaves the colour unchanged.
    /// </summary>
    /// <summary>Resolve a cs/CS operand: a device-space name directly, otherwise the
    /// named entry of the page's /ColorSpace resources (Separation/DeviceN/ICC/...).</summary>
    private static SoftwarePageRenderer.ImageColorSpaceInfo? ResolveNamedColorSpace(
        string name, PdfDictionary? resources, PdfReader reader)
    {
        if (name is "DeviceGray" or "DeviceRGB" or "DeviceCMYK" or "Pattern")
            return null;
        var csDict = reader.ResolveDict(resources?.Get("ColorSpace"));
        var entry = csDict?.Get(name);
        if (entry is null) return null;
        var info = SoftwarePageRenderer.ResolveImageColorSpace(entry, reader);
        return info.TintTransform is not null ? info : null;
    }

    /// <summary>Map scn tint operands through the space's tint transform into RGB.
    /// Returns false when the operands don't fit the space (caller falls back to the
    /// operand-count inference).</summary>
    private static (double r, double g, double b)? TintToRgb(SoftwarePageRenderer.ImageColorSpaceInfo cs,
        List<PdfObject> operands)
    {
        var n = cs.TintComponents;
        if (n <= 0 || operands.Count < n) return null;
        var tints = new double[n];
        for (var i = 0; i < n; i++)
        {
            if (operands[operands.Count - n + i] is not (PdfInteger or PdfReal)) return null;
            tints[i] = Num(operands[operands.Count - n + i]);
        }
        double[] alt;
        try { alt = cs.TintTransform!.Evaluate(tints); }
        catch { return null; }
        switch (cs.AltSpaceName)
        {
            case "DeviceCMYK" when alt.Length >= 4:
                var (r, g, b) = CmykToRgb(alt[0], alt[1], alt[2], alt[3]);
                return (r, g, b);
            case "DeviceRGB" when alt.Length >= 3:
                return (alt[0], alt[1], alt[2]);
            case "DeviceGray" when alt.Length >= 1:
                return (alt[0], alt[0], alt[0]);
        }
        return null;
    }

    /// <summary>The colour the operands set by their count - gray, RGB or CMYK - or the current colour when the
    /// count fits none.</summary>
    private static (double r, double g, double b) SetColorFromComponents(List<PdfObject> operands, double r, double g, double b)
    {
        var nums = operands.Where(o => o is PdfInteger or PdfReal).Select(Num).ToList();
        switch (nums.Count)
        {
            case 1:
                return (nums[0], nums[0], nums[0]);
            case 3:
                return (nums[0], nums[1], nums[2]);
            case 4:
                var (cr, cg, cb) = CmykToRgb(nums[0], nums[1], nums[2], nums[3]);
                return (cr, cg, cb);
        }
        return (r, g, b);
    }

    /// <summary>CMYK→RGB through the profile table the renderers use for k/K (<see cref="CmykToRgbLut"/>): the
    /// drawing paints the process colours the page renders in.</summary>
    private static (double r, double g, double b) CmykToRgb(double c, double m, double y, double k)
    {
        var (r, g, b) = CmykToRgbLut.Convert(c, m, y, k);
        return (r / 255.0, g / 255.0, b / 255.0);
    }

    /// <summary>The colour map of a named /ColorSpace resource: components → RGB exactly as the renderers paint
    /// them (the content parser's `scn`) - tints of any transform, Lab, Indexed, ICC, process colour. Null for a
    /// pattern space or a name the resources do not hold.</summary>
    private static Func<double[], (double r, double g, double b)>? ColorMapOf(string name, PdfDictionary? resources, PdfReader reader)
    {
        var csDict = resources is not null ? reader.ResolveDict(resources.Get("ColorSpace")) : null;
        if (csDict is null || reader.Resolve(csDict.Get(name)) is not PdfArray arr || arr.Count < 1) return null;
        if ((reader.Resolve(arr[0]) as PdfName)?.Value == "Pattern") return null;
        var resolver = new Aspose.Pdf.Content.ContentStreamParser(reader);
        return components => resolver.ColorIn(csDict, name, components);
    }

    /// <summary>The operands as colour components, or null when one is not a number.</summary>
    private static double[]? NumericComponents(List<PdfObject> operands)
    {
        if (operands.Count == 0 || operands.Any(o => o is not (PdfInteger or PdfReal))) return null;
        return operands.Select(Num).ToArray();
    }

    private static string MapLineCap(int cap) => cap switch
    {
        1 => "round",
        2 => "square",
        _ => "butt",
    };

    private static string MapLineJoin(int join) => join switch
    {
        1 => "round",
        2 => "bevel",
        _ => "miter",
    };

    private static string MapFontName(string baseFont) => baseFont switch
    {
        var n when n.Contains("Helvetica") => "Helvetica, Arial, sans-serif",
        var n when n.Contains("Times") => "Times New Roman, serif",
        var n when n.Contains("Courier") => "Courier New, monospace",
        _ => "sans-serif",
    };

    private static string MapBlendMode(string pdfMode) => pdfMode switch
    {
        "Multiply" => "multiply",
        "Screen" => "screen",
        "Overlay" => "overlay",
        "Darken" => "darken",
        "Lighten" => "lighten",
        "ColorDodge" => "color-dodge",
        "ColorBurn" => "color-burn",
        "HardLight" => "hard-light",
        "SoftLight" => "soft-light",
        "Difference" => "difference",
        "Exclusion" => "exclusion",
        "Hue" => "hue",
        "Saturation" => "saturation",
        "Color" => "color",
        "Luminosity" => "luminosity",
        _ => CssNormalBlend,
    };

    /// <summary>
    /// Render a named XObject. Form XObjects are decoded and recursed into with their
    /// own /Resources (falling back to the parent's) and optional /Matrix composed
    /// into the CTM. Image XObjects are not yet emitted.
    /// </summary>
    private void RenderXObject(string name, PdfDictionary? resources, PdfReader reader,
        StringBuilder sb, int depth, GState gs,
        List<LinkRect>? links)
    {
        if (depth >= MaxXObjectDepth || resources is null) return;

        var xobjDict = reader.ResolveDict(resources.Get("XObject"));
        if (xobjDict is null) return;

        var xobj = reader.ResolveStream(xobjDict.Get(name));
        if (xobj is null) return;

        var subtype = xobj.Dict.GetName("Subtype");
        if (subtype == "Image")
        {
            EmitImage(name, xobj, reader, sb, gs, links);
            return;
        }
        if (subtype != "Form" || !_openForms.Add(xobj)) return;
        try { RenderForm(xobj, resources, reader, sb, depth, gs, links); }
        finally { _openForms.Remove(xobj); }
    }

    /// <summary>Render a Form XObject's content with its own /Resources (falling back to the
    /// parent's) and its optional /Matrix composed into the CTM.</summary>
    private void RenderForm(PdfStream xobj, PdfDictionary? resources, PdfReader reader,
        StringBuilder sb, int depth, GState gs,
        List<LinkRect>? links)
    {
        byte[] formBytes;
        try { formBytes = reader.DecodeStream(xobj); }
        catch { return; }

        var formResources = reader.ResolveDict(xobj.Dict.Get("Resources")) ?? resources;

        // Optional /Matrix maps form space into the current user space.
        var formGs = gs.Clone();
        var matrix = reader.Resolve(xobj.Dict.Get("Matrix")) as PdfArray;
        if (matrix is not null && matrix.Count >= 6)
        {
            var m = new[]
            {
                Num(matrix[0]), Num(matrix[1]), Num(matrix[2]),
                Num(matrix[3]), Num(matrix[4]), Num(matrix[5]),
            };
            formGs.Ctm = MulAffine(m, formGs.Ctm);
        }
        // A pattern the form sets is placed in the form's own space (PDF 32000-1 §8.7.3.1).
        formGs.PatternBase = formGs.Ctm;

        // The soft mask in force when the form is drawn masks what the form draws as a whole: it goes on a group
        // around the form, and the form's content starts without one - a /None set inside the form ends only a mask
        // set inside it (§11.6.5.2), where it ended the outer mask and the form painted unmasked.
        var mask = gs.MaskId;
        formGs.MaskId = null;
        if (mask is not null) sb.Append($"<g mask=\"url(#{mask})\">");
        // A transparency group is composited as a whole (§11.6.6): the alpha and the blend mode in force when it is
        // drawn are the group's opacity and blend mode, and its content starts opaque in the normal blend mode - where
        // each element took the outer alpha until the group's own state set another (an Illustrator watermark drawn at
        // 10% painted solid black), and a group multiplied over a picture painted normally once its own state reset
        // the mode.
        var group = IsTransparencyGroup(xobj, reader);
        var groupOpacity = group && gs.FillAlpha < 1 ? gs.FillAlpha : 1;
        var groupBlend = group ? MapBlendMode(gs.BlendMode) : CssNormalBlend;
        var composited = groupOpacity < 1 || groupBlend != CssNormalBlend;
        if (composited)
        {
            formGs.FillAlpha = formGs.StrokeAlpha = 1;
            formGs.BlendMode = "Normal";
            sb.Append("<g");
            if (groupOpacity < 1) sb.Append($" opacity=\"{F(groupOpacity)}\"");
            if (groupBlend != CssNormalBlend) sb.Append($" style=\"mix-blend-mode:{groupBlend}\"");
            sb.Append('>');
        }
        RenderToSvg(formBytes, formResources, reader, sb, depth + 1, formGs, links);
        if (composited) sb.AppendLine("</g>");
        if (mask is not null) sb.AppendLine("</g>");
    }

    /// <summary>The CSS name of the normal blend mode, the one an element composites in unless it says otherwise.</summary>
    private const string CssNormalBlend = "normal";

    /// <summary>Emit an image XObject as an inline data-URI PNG. The image's unit
    /// square is mapped through the CTM; axis-aligned placements drawn the page's way up use
    /// x/y/width/height, anything else keeps the full matrix. A stencil mask paints the fill
    /// colour through its samples, where its samples were drawn as a black and white picture.
    /// A picture is drawn at the fill alpha (ca), as PDF composites an image, where it was drawn opaque; a stencil
    /// carries the alpha in its colour.</summary>
    private void EmitImage(string name, PdfStream xobj, PdfReader reader,
        StringBuilder sb, GState gs, List<LinkRect>? links)
    {
        byte[] bytes;
        byte[]? managedPng = null;
        bool stencil;
        var mime = "image/png";
        var opacity = "";
        try
        {
            stencil = xobj.Dict.GetBool("ImageMask");
            if (stencil && gs.FillPaint is not null)
            {
                EmitPaintedStencil(xobj, reader, sb, gs, links);
                return;
            }
            if (!stencil && gs.FillAlpha < 1.0) opacity = $" opacity=\"{F(gs.FillAlpha)}\"";
            // A photograph goes into the page as the JPEG it is: written out as PNG it was several
            // times its size - a page of one photo, saved as SVG, came out at seven times the PDF.
            // (Handed to a caller's saving strategy, an image stays the PNG that strategy is promised.)
            if (!stencil && SaveOptions?.CustomStrategyOfEmbeddedImagesSaving is null && OwnJpeg(xobj, reader) is { } jpeg)
                (bytes, mime) = (jpeg, "image/jpeg");
            else if ((stencil ? StencilPng(xobj, reader, FillColour(gs)) : new ImageXObject(name, xobj, reader).ToPng()) is not { } png) return;
            else bytes = managedPng = png;
            // A document saved as SVG embeds each image as the BCL Bitmap PNG
            // encoder writes it; re-encode through GDI+ so chunk layout and
            // byte bulk match that output (the zipped-output sizes the corpus
            // pins are the BCL encoder's). The device used on its own (a
            // converter drawing pages to read them back) keeps the managed
            // PNG, as on every other system: the same pixels, without decoding
            // and encoding each image once more.
            if (managedPng is not null && SaveOptions is not null && Compat.IsWindowsVersionAtLeast(6, 1))
            {
                try { bytes = GdiReencodePng(bytes); }
                catch { /* keep the managed-encoder PNG */ }
            }
        }
        catch
        {
            return; // undecodable image: skip rather than fail the page
        }

        // The image occupies the unit square (0,0)-(1,1) in user space.
        var m = gs.Ctm;
        var (x0, y0) = Apply(m, 0, 0);
        var (x1, y1) = Apply(m, 1, 1);
        var link = LinkAt(links, (x0 + x1) / 2.0, (y0 + y1) / 2.0);
        if (link is not null) sb.AppendLine($"<a xlink:href=\"{EscapeXml(link.Uri)}\" target=\"_blank\" >");

        string href;
        if (SaveOptions?.CustomStrategyOfEmbeddedImagesSaving is { } strategy)
        {
            // The caller owns the bytes: hand them over and use whatever
            // reference it returns as the image href.
            var info = new Aspose.Pdf.SvgSaveOptions.SvgImageSavingInfo
            {
                ContentStream = new MemoryStream(bytes, writable: false),
                SupposedFileName = $"image{++_imgCounter}.png",
                ImageType = Aspose.Pdf.SvgSaveOptions.SvgExternalImageType.Png,
            };
            href = EscapeXml(strategy(info));
        }
        else
        {
            href = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
        }
        // A picture written into the page body as its own data is noted: drawn again, it shares one
        // copy; followed by its next strip, the two are one image (see FoldPageImages).
        var draw = stencil || SaveOptions?.CustomStrategyOfEmbeddedImagesSaving is not null ? null : new ImageDraw
        {
            Source = xobj, Start = sb.Length, Href = href, Clip = ClipAttribute(gs), Opacity = opacity,
            PixelWidth = (int)xobj.Dict.GetInt("Width"), PixelHeight = (int)xobj.Dict.GetInt("Height"),
        };
        const double eps = 1e-6;
        // The box alone places an image drawn the way the page's flip draws it: its first column on the left, its first
        // row on top. Mirrored either way - drawn upright in a tiling pattern's cell, whose space is not flipped, or
        // turned over by a negative scale - it keeps the matrix, where the box drew the cell's picture upside down.
        if (Math.Abs(m[1]) < eps && Math.Abs(m[2]) < eps && m[0] > 0 && m[3] < 0)
        {
            var lx = Math.Min(x0, x1);
            var ly = Math.Min(y0, y1);
            var w = Math.Abs(x1 - x0);
            var h = Math.Abs(y1 - y0);
            sb.AppendLine($"<image{ClipAttribute(gs)} x=\"{F(lx)}\" y=\"{F(ly)}\" width=\"{F(w)}\" height=\"{F(h)}\" " +
                $"preserveAspectRatio=\"none\"{opacity} xlink:href=\"{href}\" />");
            if (draw is not null) (draw.Box, draw.X, draw.Y, draw.W, draw.H) = (true, lx, ly, w, h);
        }
        else
        {
            // General placement: the unit square flips vertically under the page
            // transform, so fold the flip into the matrix and draw at (0,-1).
            // The clip is in page space: on the <image> it would be read through the image's own
            // transform (a clip-path resolves in the user space of the element it sits on), so it
            // goes on a wrapping group.
            var transform = $"matrix({F(m[0])} {F(m[1])} {F(m[2])} {F(m[3])} {F(m[4])} {F(m[5])})";
            var clip = ClipAttribute(gs);
            if (clip.Length > 0) sb.AppendLine($"<g{clip}>");
            sb.AppendLine($"<image x=\"0\" y=\"-1\" width=\"1\" height=\"1\" " +
                $"preserveAspectRatio=\"none\"{opacity} transform=\"{transform} scale(1,-1)\" xlink:href=\"{href}\" />");
            if (clip.Length > 0) sb.AppendLine("</g>");
            if (draw is not null) draw.Transform = $"{transform} scale(1,-1)";
        }
        if (draw is not null) NoteImageDraw(sb, draw, managedPng);
        if (link is not null) sb.AppendLine("</a>");
    }

    private static string EscapeXml(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            // Drop characters that are illegal in XML 1.0: control chars below 0x20
            // (except tab/LF/CR) and the non-characters U+FFFE/U+FFFF.
            if (ch < 0x20 && ch is not ('\t' or '\n' or '\r')) continue;
            if (ch is '￾' or '￿') continue;
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    private static Dictionary<string, PdfDictionary> ResolveFonts(PdfDictionary? resources, PdfReader reader)
    {
        var result = new Dictionary<string, PdfDictionary>(StringComparer.Ordinal);
        if (resources is null) return result;
        var fontDict = reader.ResolveDict(resources.Get("Font"));
        if (fontDict is null) return result;
        foreach (var key in fontDict.Keys)
        {
            var font = reader.ResolveDict(fontDict.Get(key));
            if (font is not null) result[key] = font;
        }
        return result;
    }

    private static Dictionary<string, PdfDictionary> ResolveExtGStates(PdfDictionary? resources, PdfReader reader)
    {
        var result = new Dictionary<string, PdfDictionary>(StringComparer.Ordinal);
        if (resources is null) return result;
        var gsDict = reader.ResolveDict(resources.Get("ExtGState"));
        if (gsDict is null) return result;
        foreach (var key in gsDict.Keys)
        {
            var entryDict = reader.ResolveDict(gsDict.Get(key));
            if (entryDict is not null) result[key] = entryDict;
        }
        return result;
    }

    private static List<byte[]> GetContentStreams(PdfDictionary pageDict, PdfReader reader)
    {
        var result = new List<byte[]>();
        var obj = reader.Resolve(pageDict.Get("Contents"));
        if (obj is PdfStream stream) result.Add(reader.DecodeStream(stream));
        else if (obj is PdfArray arr)
        {
            foreach (var item in arr)
            {
                var s = reader.ResolveStream(item);
                if (s is not null) result.Add(reader.DecodeStream(s));
            }
        }
        return result;
    }

    /// <summary>The parts of a page's content array joined with a newline between them.</summary>
    private static byte[] JoinContentStreams(List<byte[]> parts)
    {
        if (parts.Count == 1) return parts[0];
        var joined = new byte[parts.Sum(p => p.Length + 1)];
        var at = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, joined, at, part.Length);
            at += part.Length;
            joined[at++] = (byte)'\n';
        }
        return joined;
    }

    private static PdfArray ParseArray(PdfLexer lexer)
    {
        var arr = new PdfArray();
        while (true)
        {
            var t = lexer.NextToken();
            if (t.Kind == TokenKind.ArrayEnd || t.Kind == TokenKind.Eof) break;
            switch (t.Kind)
            {
                case TokenKind.Integer: arr.Add(new PdfInteger(t.IntValue)); break;
                case TokenKind.Real: arr.Add(new PdfReal(t.RealValue)); break;
                case TokenKind.LiteralString: arr.Add(new PdfString(t.BytesValue!)); break;
                case TokenKind.HexString: arr.Add(new PdfString(t.BytesValue!, isHex: true)); break;
                case TokenKind.Name: arr.Add(new PdfName(t.StringValue!)); break;
            }
        }
        return arr;
    }

    private static double Num(PdfObject obj) => obj switch
    {
        PdfInteger i => i.Value, PdfReal r => r.Value, _ => 0,
    };

    /// <summary>The name an inline image is drawn under: it has no resource name of its own.</summary>
    private const string InlineImageName = "inline";

    /// <summary>Draw an inline image (BI ... ID ... EI) as an image XObject of the same entries is drawn, where it was
    /// skipped - a picture, a logo or a bitmap font's glyphs set inline drew nothing.</summary>
    private void RenderInlineImage(SvgRenderState sv, StringBuilder sb, PdfDictionary? resources, PdfReader reader,
        List<LinkRect>? links)
    {
        if (ContentStreamParser.ReadInlineImage(sv.lexer) is not { } image) return;
        var dict = image.Dict;
        // The reader writes out a key and a lone name, not the names inside an array ([/AHx /Fl], [/I /RGB 1 <...>]),
        // and a colour space may name one of the resources: each is stated as an image XObject states it.
        if (dict.Get("Filter") is PdfArray filters) dict.Set("Filter", WrittenOut(filters));
        var space = dict.Get("ColorSpace");
        if (space is PdfName named && reader.ResolveDict(resources?.Get("ColorSpace"))?.Get(named.Value) is { } listed)
            space = reader.Resolve(listed);
        if (space is PdfArray parts) space = WrittenOut(parts);
        if (space is not null) dict.Set("ColorSpace", space);
        EmitImage(InlineImageName, new PdfStream(dict, image.Data), reader, sb, sv.gs, links);
    }

    /// <summary>An array with its abbreviated inline image names written out in full.</summary>
    private static PdfArray WrittenOut(PdfArray items)
    {
        var full = new PdfArray();
        foreach (var item in items)
            full.Add(item is PdfName n ? new PdfName(ContentStreamParser.ExpandInlineImageValue(n.Value)) : item);
        return full;
    }

    /// <summary>
    /// A stencil mask (an image mask, PDF 32000-1 §8.9.6.2) as a PNG of the fill colour at the fill alpha, clear where the
    /// mask leaves the page as it is: a sample of 0 paints, or of 1 under a /Decode of [1 0]. The PNG keeps the mask's one
    /// bit a pixel under a palette of the clear entry and the colour, where it was eight bits a channel. Null when the
    /// samples fall short of the mask's size.
    /// </summary>
    private static byte[]? StencilPng(PdfStream mask, PdfReader reader, (byte R, byte G, byte B, byte A) colour)
    {
        const int BitsPerByte = 8;
        var w = (int)mask.Dict.GetInt("Width");
        var h = (int)mask.Dict.GetInt("Height");
        if (w <= 0 || h <= 0) return null;
        var samples = reader.DecodeStream(mask);
        var rowBytes = (w + BitsPerByte - 1) / BitsPerByte;
        if (samples.Length < (long)rowBytes * h) return null;
        // The PNG paints where its bit is 1: a mask painting where its sample is 0 is turned over.
        var bits = new byte[rowBytes * h];
        var invert = !SoftwarePageRenderer.GrayDecodeInverts(mask.Dict);
        for (var i = 0; i < bits.Length; i++) bits[i] = invert ? (byte)~samples[i] : samples[i];
        return PngEncoder.EncodeStencil(bits, w, h, colour);
    }

    /// <summary>The flat fill colour at the fill alpha, as a stencil paints it.</summary>
    private static (byte R, byte G, byte B, byte A) FillColour(GState gs) =>
        ((byte)ClampByte(gs.FillR), (byte)ClampByte(gs.FillG), (byte)ClampByte(gs.FillB), (byte)ClampByte(gs.FillAlpha));

    /// <summary>The page's masks of stencils painted by a pattern or a shading, one per stencil drawn.</summary>
    private int _stencilMasks;

    /// <summary>A stencil mask whose fill is a pattern or a shading paints that paint through its samples: the image's
    /// unit square, filled with the paint, under a mask of the stencil in white - where the stencil painted the flat
    /// colour the pattern's colour space left behind.</summary>
    private void EmitPaintedStencil(PdfStream xobj, PdfReader reader, StringBuilder sb, GState gs, List<LinkRect>? links)
    {
        const byte Opaque = 255;
        if (StencilPng(xobj, reader, (Opaque, Opaque, Opaque, Opaque)) is not { } png) return;
        var m = gs.Ctm;
        var id = $"stm{++_stencilMasks}";
        _gradientDefs.Append($"<mask id=\"{id}\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"{F(_pageWidth)}\" " +
            $"height=\"{F(_pageHeight)}\"><image x=\"0\" y=\"-1\" width=\"1\" height=\"1\" preserveAspectRatio=\"none\" " +
            $"transform=\"matrix({F(m[0])} {F(m[1])} {F(m[2])} {F(m[3])} {F(m[4])} {F(m[5])}) scale(1,-1)\" " +
            $"xlink:href=\"data:image/png;base64,{Convert.ToBase64String(png)}\" /></mask>").AppendLine();
        var corners = new[] { Apply(m, 0, 0), Apply(m, 1, 0), Apply(m, 1, 1), Apply(m, 0, 1) };
        var d = "M" + string.Join(" L", corners.Select(c => $"{F(c.Item1)} {F(c.Item2)}")) + " Z";
        var link = LinkAt(links, (corners[0].Item1 + corners[2].Item1) / 2.0, (corners[0].Item2 + corners[2].Item2) / 2.0);
        if (link is not null) sb.AppendLine($"<a xlink:href=\"{EscapeXml(link.Uri)}\" target=\"_blank\" >");
        // The page's clip and soft mask go on a group: the path's own mask is the stencil.
        var shading = ClipAttribute(gs);
        if (shading.Length > 0) sb.Append($"<g{shading}>");
        sb.Append($"<path d=\"{d}\" fill=\"{gs.FillPaint}\"");
        if (gs.FillAlpha < 1.0) sb.Append($" fill-opacity=\"{F(gs.FillAlpha)}\"");
        sb.Append($" mask=\"url(#{id})\" />");
        if (shading.Length > 0) sb.Append("</g>");
        sb.AppendLine();
        if (link is not null) sb.AppendLine("</a>");
    }

    // Coordinates are emitted at single-precision round-trip, the expected
    // output shape ("595.32", "-0.9199829") — full double round-trip would
    // append binary-noise tails ("303.05999999999995").
    private static string F(double v) => ((float)v).ToString("R", CultureInfo.InvariantCulture);

    [System.Runtime.Versioning.SupportedOSPlatform("windows6.1")]
    private static byte[] GdiReencodePng(byte[] png)
    {
        using var src = new System.Drawing.Bitmap(new MemoryStream(png));
        using var ms = new MemoryStream();
        src.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        return ms.ToArray();
    }

    /// <summary>Format with a forced decimal part (e.g. <c>266.16667</c>, <c>173.0</c>),
    /// the shape used for text positions.</summary>
    private static string FD(double v) => v.ToString("0.0#####", CultureInfo.InvariantCulture);
}
