using System.Globalization;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Text;
using Aspose.Pdf.Vector;

namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    /// <summary>What a page holds, as the flow layout reads it: its text runs, painted shapes,
    /// placed images and ruled tables, all in page space.</summary>
    private sealed class FlowPage
    {
        public FlowPage(Page page) { Page = page; Box = FlowBox.Of(page.Rect); }

        public Page Page { get; }
        public FlowBox Box { get; }
        public List<FlowRun> Runs { get; } = new();
        public List<FlowShape> Shapes { get; } = new();
        public List<(FlowBox Box, ImagePlacement Placement)> Images { get; } = new();
        public List<AbsorbedTable> Tables { get; } = new();
        public RgbaBuffer? Raster;
        public bool RasterTried;
    }

    /// <summary>The resolution a figure is cut from the page render at.</summary>
    private const int FlowFigureDpi = 144;

    private const int CmykComponents = 4;

    private const int RgbChannels = 3;

    private const int RgbaChannels = 4;

    private const int FullTurnDegrees = 360;

    /// <summary>"#RRGGBB".</summary>
    private const int HexColourLength = 7;

    private const int ChannelMax = 255;

    /// <summary>A subset tag is six letters and a plus sign before the font name ("ABCDEF+Arial").</summary>
    private const int SubsetTagLength = 6;

    /// <summary>A name keeps at least this many characters when a style or PostScript tail is cut from it.</summary>
    private const int MinFamilyStem = 2;

    /// <summary>The two bytes a JPEG file opens with.</summary>
    private const byte JpegOpen0 = 0xFF;

    private const byte JpegOpen1 = 0xD8;

    /// <summary>How far the shape of an image box may depart from the shape of the image and still show it whole.</summary>
    private const double ShapeTolerance = 0.05;

    private static FlowPage CollectFlowPage(Page page, HtmlSaveOptions options)
    {
        var fp = new FlowPage(page);
        CollectFlowRuns(fp, options);
        CollectFlowShapes(fp);
        if (options.RasterImagesSavingMode != HtmlSaveOptions.RasterImagesSavingModes.DontSave)
        {
            try
            {
                var images = new ImagePlacementAbsorber();
                images.Visit(page);
                foreach (var placement in images.ImagePlacements)
                    if (placement.Rectangle is { } r) fp.Images.Add((FlowBox.Of(r), placement));
            }
            catch { /* a page whose images cannot be read keeps its text */ }
        }
        try
        {
            var tables = new TableAbsorber();
            tables.Visit(page);
            foreach (var table in tables.TableList)
                if (table.Rect is not null) fp.Tables.Add(table);
        }
        catch { /* a page whose rules cannot be read has no tables */ }
        LinkFlowRuns(fp);
        return fp;
    }

    private static void CollectFlowRuns(FlowPage fp, HtmlSaveOptions options)
    {
        var absorber = new TextFragmentAbsorber();
        absorber.Visit(fp.Page);
        foreach (var fragment in absorber.TextFragments)
        {
            var segments = fragment.Segments;
            var bySegment = segments.Count > 1;
            if (bySegment)
                foreach (var segment in segments)
                    if (segment.Rectangle is null) { bySegment = false; break; }
            if (bySegment)
            {
                foreach (var segment in segments)
                    AddFlowRun(fp, segment.Text, segment.Rectangle, segment.TextState, options);
            }
            else
            {
                AddFlowRun(fp, fragment.Text, fragment.Rectangle, fragment.TextState, options);
            }
        }
    }

    private static void AddFlowRun(FlowPage fp, string? text, Rectangle? rect, TextState state, HtmlSaveOptions options)
    {
        if (rect is null || string.IsNullOrWhiteSpace(text)) return;
        if (state.Invisible && !options.SaveTransparentTexts) return;
        var name = state.Font?.FontName ?? "";
        var (family, generic) = FlowFamily(name);
        var styles = state.FontStyle;
        var bold = (styles & FontStyles.Bold) != 0 || name.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0;
        var italic = (styles & FontStyles.Italic) != 0 || name.IndexOf("Italic", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Oblique", StringComparison.OrdinalIgnoreCase) >= 0;
        var size = Math.Round(state.FontSize, CssDecimals);
        var background = FlowCss(state.BackgroundColor);
        fp.Runs.Add(new FlowRun
        {
            Text = text!,
            Style = new FlowStyle(FlowFace(state.Font), family, generic, size, FlowCss(state.ForegroundColor) ?? "#000000", bold, italic),
            Underline = state.Underline,
            Strike = state.StrikeOut,
            Background = background is null || IsWhite(background) ? null : background,
            Script = state.Superscript ? FlowScript.Super : state.Subscript ? FlowScript.Sub : FlowScript.None,
            Box = FlowBox.Of(rect),
        });
    }

    /// <summary>The family name the font export gives the face of this font.</summary>
    private static string FlowFace(Text.Font? font)
    {
        if (font is null) return "";
        string? name = null;
        try { name = font.BaseFont; }
        catch { /* a font without a dictionary has only its name */ }
        if (string.IsNullOrEmpty(name)) name = font.FontName;
        return string.IsNullOrEmpty(name) ? "" : CssFaceFamily(name!);
    }

    private static string? FlowCss(Color? color)
    {
        var text = color?.ToString();
        return text is { Length: HexColourLength } && text[0] == '#' ? text : null;
    }

    private static string FlowCss((double R, double G, double B) c)
    {
        static int Byte(double v) => (int)Math.Round(Math.Min(1, Math.Max(0, v)) * ChannelMax);
        return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", Byte(c.R), Byte(c.G), Byte(c.B));
    }

    /// <summary>The family a font name stands for, and the generic family a page falls back to:
    /// the subset tag, the style suffix and the PostScript tail of the name are dropped.</summary>
    private static (string Family, string Generic) FlowFamily(string fontName)
    {
        var name = fontName;
        if (name.Length > SubsetTagLength + 1 && name[SubsetTagLength] == '+') name = name.Substring(SubsetTagLength + 1);
        var cut = name.IndexOfAny(new[] { ',', '-' });
        if (cut > 0) name = name.Substring(0, cut);
        foreach (var tail in new[] { "PSMT", "PS", "MT" })
            if (name.Length > tail.Length + MinFamilyStem && name.EndsWith(tail, StringComparison.Ordinal))
            {
                name = name.Substring(0, name.Length - tail.Length);
                break;
            }
        foreach (var style in new[] { "BoldItalic", "BoldOblique", "Bold", "Italic", "Oblique", "Regular" })
            if (name.Length > style.Length + MinFamilyStem && name.EndsWith(style, StringComparison.Ordinal))
            {
                name = name.Substring(0, name.Length - style.Length);
                break;
            }
        var spaced = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (c is '"' or '\\' or ';' or '{' or '}' or '<' or '>') continue;
            if (i > 0 && char.IsUpper(c) && char.IsLower(name[i - 1])) spaced.Append(' ');
            spaced.Append(c);
        }
        var family = spaced.ToString().Trim();
        string generic;
        if (ContainsAny(family, "Courier", "Consolas", "Mono", "Lucida Console")) generic = "monospace";
        else if (ContainsAny(family, "Times", "Georgia", "Garamond", "Cambria", "Serif", "Roman", "Palatino", "Book"))
            generic = family.IndexOf("Sans", StringComparison.OrdinalIgnoreCase) >= 0 ? "sans-serif" : "serif";
        else generic = "sans-serif";
        return (family, generic);
    }

    private static bool ContainsAny(string text, params string[] parts)
    {
        foreach (var part in parts)
            if (text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    private static void CollectFlowShapes(FlowPage fp)
    {
        try
        {
            using var absorber = new GraphicsAbsorber();
            absorber.Visit(fp.Page);
            foreach (var element in absorber.Elements)
            {
                if (element.Rectangle is not { } r) continue;
                var shape = new FlowShape { Box = FlowBox.Of(r) };
                if (element is SubPath path)
                {
                    var style = path.Style;
                    if (style.Fill is { } fill) shape.Fill = FlowCss(fill);
                    if (style.Stroke is { } stroke) shape.Stroke = FlowCss(stroke);
                    shape.LineWidth = style.LineWidth;
                    if (shape.Fill is null && shape.Stroke is null) continue;
                }
                fp.Shapes.Add(shape);
            }
        }
        catch { /* a page whose paths cannot be read keeps its text and images */ }
    }

    /// <summary>A run that lies on a link annotation with a web address carries that address.</summary>
    private static void LinkFlowRuns(FlowPage fp)
    {
        try
        {
            foreach (var annotation in fp.Page.Annotations)
            {
                if (annotation is not LinkAnnotation { Uri: { Length: > 0 } uri, Rect: { } rect }) continue;
                var box = FlowBox.Of(rect);
                foreach (var run in fp.Runs)
                    if (box.HoldsCenterOf(run.Box)) run.Href = uri;
            }
        }
        catch { /* links are an extra: the text stands without them */ }
    }

    /// <summary>The pixels of the page render a box covers (RGB, top row first) and the box they
    /// stand for; null when the page cannot be rendered or is turned.</summary>
    private static (byte[] Rgb, int W, int H, FlowBox Shown)? FlowPixels(FlowPage fp, FlowBox box)
    {
        if (fp.Page.RotateDegrees % FullTurnDegrees != 0) return null;
        if (!fp.RasterTried)
        {
            fp.RasterTried = true;
            try { fp.Raster = new SoftwarePageRenderer().RenderPage(fp.Page, FlowFigureDpi); }
            catch { fp.Raster = null; }
        }
        if (fp.Raster is not { } raster) return null;
        var crop = FlowBox.Of(SoftwarePageRenderer.EffectiveCropRect(fp.Page));
        if (crop.W <= 0 || crop.H <= 0) return null;
        double sx = raster.Width / crop.W, sy = raster.Height / crop.H;
        var x0 = Math.Max(0, (int)Math.Floor((box.L - crop.L) * sx));
        var x1 = Math.Min(raster.Width, (int)Math.Ceiling((box.R - crop.L) * sx));
        var y0 = Math.Max(0, (int)Math.Floor((crop.T - box.T) * sy));
        var y1 = Math.Min(raster.Height, (int)Math.Ceiling((crop.T - box.B) * sy));
        int w = x1 - x0, h = y1 - y0;
        if (w <= 0 || h <= 0) return null;
        var rgb = new byte[w * h * RgbChannels];
        var data = raster.Data;
        for (var y = 0; y < h; y++)
        {
            var src = ((y0 + y) * raster.Width + x0) * RgbaChannels;
            var dst = y * w * RgbChannels;
            for (var x = 0; x < w; x++, src += RgbaChannels, dst += RgbChannels)
            {
                rgb[dst] = data[src]; rgb[dst + 1] = data[src + 1]; rgb[dst + 2] = data[src + 2];
            }
        }
        var shown = new FlowBox(crop.L + x0 / sx, crop.T - y1 / sy, crop.L + x1 / sx, crop.T - y0 / sy);
        return (rgb, w, h, shown);
    }

    /// <summary>A channel may differ from the ground by this much and still be ground.</summary>
    private const int GroundTolerance = 8;

    /// <summary>The pixel rectangle that holds everything that is not the colour of the first pixel;
    /// null when all of it is that colour.</summary>
    private static (int X0, int Y0, int X1, int Y1)? InkBounds(byte[] rgb, int w, int h)
    {
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var at = (y * w + x) * RgbChannels;
                if (Math.Abs(rgb[at] - rgb[0]) <= GroundTolerance && Math.Abs(rgb[at + 1] - rgb[1]) <= GroundTolerance
                    && Math.Abs(rgb[at + 2] - rgb[2]) <= GroundTolerance) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        return maxX < 0 ? null : (minX, minY, maxX + 1, maxY + 1);
    }

    /// <summary>The part of the page render a box covers, as a PNG; null when the page cannot be
    /// rendered, is turned, or shows nothing but one flat colour there.</summary>
    private static byte[]? CutFlowFigure(FlowPage fp, FlowBox box)
    {
        if (FlowPixels(fp, box) is not { } px || InkBounds(px.Rgb, px.W, px.H) is null) return null;
        return IO.PngEncoder.Encode(px.Rgb, px.W, px.H);
    }

    /// <summary>What the page render shows inside a box, cut down to its ink, with the box that ink
    /// occupies; null when there is none.</summary>
    private static (byte[] Png, FlowBox Box)? CutFlowInk(FlowPage fp, FlowBox box)
    {
        if (FlowPixels(fp, box) is not { } px || InkBounds(px.Rgb, px.W, px.H) is not { } ink) return null;
        int w = ink.X1 - ink.X0, h = ink.Y1 - ink.Y0;
        var rgb = new byte[w * h * RgbChannels];
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(px.Rgb, ((ink.Y0 + y) * px.W + ink.X0) * RgbChannels, rgb, y * w * RgbChannels, w * RgbChannels);
        double sx = px.Shown.W / px.W, sy = px.Shown.H / px.H;
        var shown = new FlowBox(px.Shown.L + ink.X0 * sx, px.Shown.T - ink.Y1 * sy, px.Shown.L + ink.X1 * sx, px.Shown.T - ink.Y0 * sy);
        return (IO.PngEncoder.Encode(rgb, w, h), shown);
    }

    /// <summary>The image as the file holds it, when the page shows it upright and whole: a JPEG
    /// stays a JPEG, anything else is a PNG. Null for an image the page turns, mirrors or masks.</summary>
    private static (byte[] Bytes, string Extension)? NativeFlowImage(ImagePlacement placement)
    {
        var m = placement.Matrix;
        if (placement.Image is not { } image || m is null) return null;
        if (Math.Abs(m.B) > UprightTolerance || Math.Abs(m.C) > UprightTolerance || m.A <= 0 || m.D <= 0) return null;
        if (image.ImageMask || image.ContainsTransparency) return null;
        // A box of another shape than the image is the image clipped or stretched: the page render shows it as drawn.
        var box = FlowBox.Of(placement.Rectangle);
        if (image.Width <= 0 || image.Height <= 0 || box.H <= 0
            || Math.Abs(box.W / box.H - (double)image.Width / image.Height) > ShapeTolerance * image.Width / image.Height) return null;
        try
        {
            // A JPEG of three inks or one is taken as it is; anything else is a PNG of the image's own samples.
            if (image.IsJpeg && image.ComponentCount != CmykComponents)
            {
                using var ms = new MemoryStream();
                placement.Save(ms);
                var bytes = ms.ToArray();
                if (bytes.Length > 1 && bytes[0] == JpegOpen0 && bytes[1] == JpegOpen1) return (bytes, "jpg");
            }
            if (image.RgbSamples(image.Width, image.Height) is { } rgb && rgb.Length >= image.Width * image.Height * RgbChannels)
                return (IO.PngEncoder.Encode(rgb, image.Width, image.Height), "png");
        }
        catch { /* fall back to the page render */ }
        return null;
    }
}
