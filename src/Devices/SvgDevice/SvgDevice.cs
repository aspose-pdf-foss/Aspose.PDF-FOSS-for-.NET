using System.Globalization;
using System.Text;
using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Devices;

/// <summary>
/// Converts a PDF page to SVG markup.
///
/// Output shape (SVG 1.1): all geometry is emitted flattened into top-down page
/// coordinates (no transform groups). Horizontal text runs are emitted as
/// <c>&lt;text x="x0 x1 …" y="y" style="fill:#rrggbb;…"&gt;</c> with one absolute x
/// position per glyph computed from the font's width table. Rotated/sheared
/// runs fall back to a
/// <c>transform="matrix(…)"</c> placement whose y-column is negated so the glyphs
/// render upright; SvgToPdfConverter negates it back on import.
/// </summary>
public sealed partial class SvgDevice
{
    /// <summary>Save options in force for this conversion (the custom
    /// embedded-image saving strategy lives here). Null for plain use.</summary>
    internal Aspose.Pdf.SvgSaveOptions? SaveOptions;

    /// <summary>Maps a 1-based page number to the file name its SVG is
    /// saved under, so internal GoTo links can point at the sibling page
    /// file. Null when pages aren't being saved as files.</summary>
    internal Func<int, string>? PageLinkTarget;

    // Numbers the images handed to the custom saving strategy across all
    // pages of one conversion.
    private int _imgCounter;

    // The clipPath definitions of the page being processed, and their numbering.
    private readonly StringBuilder _clipDefs = new();
    private int _clipCounter;

    // The gradient definitions of the page's shadings, their numbering, and the page box they fill when
    // nothing clips an sh paint.
    private readonly StringBuilder _gradientDefs = new();
    private int _gradientCounter;
    private double _pageWidth;
    private double _pageHeight;

    // The blend modes other than normal the page's graphics states set, in name order: the page's style sheet
    // declares a class for each.
    private readonly SortedSet<string> _usedBlendModes = new(StringComparer.Ordinal);

    // The page's Type 3 glyph definitions, by font, code, the resources the procedure names and the paint it is
    // shown in (see DrawType3Glyph), and their markup.
    private readonly Dictionary<(Type3Font Font, int Code, PdfDictionary? Resources, string Paint), string> _type3Glyphs = new();
    private readonly StringBuilder _type3GlyphDefs = new();

    /// <summary>The page's style sheet: a class per blend mode the page sets, named for its CSS mode without the
    /// hyphen (<c>.colorburn{ mix-blend-mode:color-burn; }</c>). Nothing when the page sets none.</summary>
    private void AppendBlendModeClasses(StringBuilder sb)
    {
        if (_usedBlendModes.Count == 0) return;
        sb.Append("<style type=\"text/css\">");
        foreach (var mode in _usedBlendModes)
        {
            var css = MapBlendMode(mode);
            if (css == CssNormalBlend) continue;
            sb.Append($".{css.Replace("-", "")}{{ mix-blend-mode:{css}; }}");
        }
        sb.AppendLine("</style>");
    }

    /// <summary>
    /// Convert a page to SVG string.
    /// </summary>
    public string Process(Page page)
    {
        ImageDevice.LayOutPendingParagraphs(page);
        // The canvas is the VISIBLE page: a distinct /CropBox sizes the SVG and
        // anchors its coordinates (a cropped page round-trips at its
        // crop size; sizing from the MediaBox inflated the canvas by the cropped-away
        // margins and shifted every coordinate by the crop offset).
        var mb = page.CropBox;
        var body = new StringBuilder();

        var reader = page.Reader;
        var contentStreams = GetContentStreams(page.Dict, reader);
        var resources = SoftwarePageRenderer.ResolveInheritedPageResources(page.Dict, reader);

        // Map PDF user space (origin bottom-left, y up) onto SVG page space
        // (origin top-left, y down): x' = x - LLX, y' = URY - y.
        var gs = new GState { Ctm = new[] { 1.0, 0, 0, -1, -mb.LLX, mb.URY } };
        gs.PatternBase = gs.Ctm;
        var links = ResolveLinkRects(page, mb);
        _clipDefs.Clear();
        _clipCounter = 0;
        _gradientDefs.Clear();
        _masks.Clear();
        _stencilMasks = 0;
        _gradientCounter = 0;
        _pageWidth = mb.Width;
        _pageHeight = mb.Height;
        _faces.BeginPage();
        _usedBlendModes.Clear();
        _type3Glyphs.Clear();
        _type3GlyphDefs.Clear();
        BeginPageImages(body);

        // The parts of a /Contents array are one stream: a text object or a graphics state opened in
        // one part carries into the next, so they are drawn as one.
        RenderToSvg(JoinContentStreams(contentStreams), resources, reader, body, 0, gs.Clone(), links);
        RenderAnnotations(page, reader, body, gs, links);
        FoldPageImages(body);

        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\"?>");
        sb.AppendLine("<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\">");
        // width/height are CSS pixels (1px = 0.75pt) so an importer applying the
        // standard px→pt factor recovers the original page size; the viewBox keeps
        // the content coordinates in points.
        sb.AppendLine($"<svg version=\"1.1\" xmlns=\"http://www.w3.org/2000/svg\" " +
            $"xmlns:xlink=\"http://www.w3.org/1999/xlink\" " +
            $"width=\"{F(mb.Width / 0.75)}\" height=\"{F(mb.Height / 0.75)}\" " +
            $"viewBox=\"0 0 {F(mb.Width)} {F(mb.Height)}\">");
        AppendBlendModeClasses(sb);
        var fontFaces = _faces.Css();
        if (_clipDefs.Length > 0 || _gradientDefs.Length > 0 || fontFaces.Length > 0 || _type3GlyphDefs.Length > 0
            || _imageDefs.Length > 0)
        {
            sb.AppendLine("<defs>");
            sb.Append(_clipDefs);
            sb.Append(_gradientDefs);
            sb.Append(_type3GlyphDefs);
            sb.Append(_imageDefs);
            if (fontFaces.Length > 0)
                sb.Append("<style type=\"text/css\"><![CDATA[\n").Append(fontFaces).AppendLine("]]></style>");
            sb.AppendLine("</defs>");
        }
        sb.Append(body);
        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    /// <summary>
    /// Convert a page to SVG and write to stream.
    /// </summary>
    public void Process(Page page, Stream output)
    {
        var svg = Process(page);
        output.Write(Encoding.UTF8.GetBytes(svg));
    }

    /// <summary>
    /// Convert a page to SVG and write to a file.
    /// </summary>
    public void Process(Page page, string outputFileName)
    {
        using var fs = new FileStream(outputFileName, FileMode.Create, FileAccess.Write);
        Process(page, fs);
    }

    /// <summary>
    /// Holds the mutable graphics state for rendering.
    /// </summary>
    private sealed class GState
    {
        public double FillR, FillG, FillB;
        public double StrokeR, StrokeG, StrokeB;
        public double FillAlpha = 1.0;
        public double StrokeAlpha = 1.0;
        public string BlendMode = "Normal";
        public double FontSize = 12;
        public string FontName = "sans-serif";
        // Font descriptor + ToUnicode CMap for the current font, so show-text
        // byte strings (which for embedded/subset fonts are glyph codes, not
        // Latin1 text) are decoded to real Unicode instead of garbage.
        public PdfDictionary? FontDict;
        public Dictionary<int, string>? ToUnicode;
        public Text.FontMetrics? Metrics;
        // The page's web font for the current font, when it embeds a program.
        public SvgFontFace? Face;
        public double LineWidth = 1.0;
        public int LineCap; // 0=butt, 1=round, 2=square
        public int LineJoin; // 0=miter, 1=round, 2=bevel
        public double[] DashArray = Array.Empty<double>();
        public double DashPhase;
        public double TextLeading;
        public double CharSpacing;   // Tc
        public double WordSpacing;   // Tw
        public double HorizScale = 1.0; // Tz / 100
        public double TextRise;      // Ts
        public int RenderMode;       // Tr
        // The id of the clipPath in force (null: unclipped); each element drawn under it refers to it.
        public string? ClipId;
        // The id of the soft mask in force (null: none), the SVG mask each element drawn under it refers to.
        public string? MaskId;

        // CTM as 6-element matrix [a b c d e f]; includes the page's PDF→SVG flip.
        public double[] Ctm = { 1, 0, 0, 1, 0, 0 };

        // The space a pattern matrix maps into: the page's default space, or the form's at its invocation.
        public double[] PatternBase = { 1, 0, 0, 1, 0, 0 };
        // Whether cs selected the Pattern space, and the gradient paint a shading pattern then set as the
        // fill (null: the flat fill colour).
        public bool FillIsPattern;
        public string? FillPaint;

        // The colorspaces cs/CS selected, resolved to their tint machinery — a
        // /Separation spot colour must go through its tint transform, not the
        // operand-count gray inference (a "1 scn" full tint otherwise paints WHITE).
        public SoftwarePageRenderer.ImageColorSpaceInfo? FillCs;
        public SoftwarePageRenderer.ImageColorSpaceInfo? StrokeCs;
        // The named colour space's components -> RGB as the renderers paint them (see ColorMapOf).
        public Func<double[], (double r, double g, double b)>? FillColorMap;
        public Func<double[], (double r, double g, double b)>? StrokeColorMap;

        public GState Clone()
        {
            return new GState
            {
                FillR = FillR, FillG = FillG, FillB = FillB,
                StrokeR = StrokeR, StrokeG = StrokeG, StrokeB = StrokeB,
                FillCs = FillCs, StrokeCs = StrokeCs,
                FillColorMap = FillColorMap, StrokeColorMap = StrokeColorMap,
                FillAlpha = FillAlpha, StrokeAlpha = StrokeAlpha,
                BlendMode = BlendMode,
                FontSize = FontSize, FontName = FontName,
                FontDict = FontDict, ToUnicode = ToUnicode, Metrics = Metrics, Face = Face,
                LineWidth = LineWidth,
                LineCap = LineCap, LineJoin = LineJoin,
                DashArray = (double[])DashArray.Clone(),
                DashPhase = DashPhase,
                TextLeading = TextLeading,
                CharSpacing = CharSpacing, WordSpacing = WordSpacing,
                HorizScale = HorizScale, TextRise = TextRise, RenderMode = RenderMode,
                ClipId = ClipId, MaskId = MaskId,
                Ctm = (double[])Ctm.Clone(),
                PatternBase = PatternBase, FillIsPattern = FillIsPattern, FillPaint = FillPaint,
            };
        }

        /// <summary>Uniform scale factor of the CTM, for stroke widths and dashes.</summary>
        public double CtmScale
        {
            get
            {
                var det = Math.Abs(Ctm[0] * Ctm[3] - Ctm[1] * Ctm[2]);
                return det > 0 ? Math.Sqrt(det) : 1.0;
            }
        }
    }

    /// <summary>Guard against pathological or self-referential Form XObject nesting.</summary>
    private const int MaxXObjectDepth = 12;

    // The forms being written now, outermost first: one that draws itself, directly or through
    // another, is written once, not inside itself.
    private readonly HashSet<PdfStream> _openForms = new();

    /// <summary>A URI-link annotation's active area in top-down page coordinates.
    /// Content elements whose bounding-box centre falls inside the area are
    /// emitted wrapped in an <c>&lt;a xlink:href&gt;</c> anchor.</summary>
    private sealed record LinkRect(double X0, double Y0, double X1, double Y1, string Uri)
    {
        public bool Contains(double x, double y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;
    }

    /// <summary>Collect the page's URI-link annotation rectangles, mapped into
    /// top-down page coordinates.</summary>
    private List<LinkRect> ResolveLinkRects(Page page, Rectangle mb)
    {
        var links = new List<LinkRect>();
        var reader = page.Reader;
        var annots = reader.Resolve(page.Dict.Get("Annots")) as PdfArray;
        if (annots is null) return links;
        foreach (var item in annots)
        {
            var annot = reader.ResolveDict(item);
            if (annot is null || annot.GetName("Subtype") != "Link") continue;
            var action = reader.ResolveDict(annot.Get("A"));
            string? uri = null;
            if (action is not null && action.GetName("S") == "URI")
            {
                uri = reader.Resolve(action.Get("URI")) switch
                {
                    PdfString us => us.ToText(),
                    PdfName un => un.Value,
                    _ => null,
                };
            }
            else if (PageLinkTarget is not null)
            {
                // Internal GoTo links point at the sibling page's SVG file.
                var dest = action is not null && action.GetName("S") == "GoTo"
                    ? action.Get("D")
                    : annot.Get("Dest");
                var target = ResolveDestPage(reader, dest);
                if (target > 0) uri = PageLinkTarget(target);
            }
            if (string.IsNullOrEmpty(uri)) continue;
            if (reader.Resolve(annot.Get("Rect")) is not PdfArray rect || rect.Count < 4) continue;
            var x0 = Math.Min(Num(rect[0]), Num(rect[2])) - mb.LLX;
            var x1 = Math.Max(Num(rect[0]), Num(rect[2])) - mb.LLX;
            var y0 = mb.URY - Math.Max(Num(rect[1]), Num(rect[3]));
            var y1 = mb.URY - Math.Min(Num(rect[1]), Num(rect[3]));
            links.Add(new LinkRect(x0, y0, x1, y1, uri));
        }
        return links;
    }

    /// <summary>The 1-based page number an explicit destination points at, or
    /// 0 when it cannot be resolved. Handles a direct destination array, a
    /// named destination, and a page-object first element.</summary>
    private static int ResolveDestPage(PdfReader reader, PdfObject? dest)
    {
        var resolved = reader.Resolve(dest);
        // Named destination: look it up through the document.
        var name = resolved switch { PdfString ps => ps.ToText(), PdfName pn => pn.Value, _ => null };
        if (name is not null)
        {
            var doc = reader.OwnerDocument;
            if (doc is null || string.IsNullOrEmpty(name)) return 0;
            foreach (var nd in doc.NamedDestinations)
                if (nd.Name == name)
                    return nd.PageNumber;
            return 0;
        }
        if (resolved is not PdfArray arr || arr.Count == 0) return 0;
        if (dest is null) return 0;
        var pageObj = reader.Resolve(arr[0]);
        if (reader.Resolve(arr[0]) is PdfInteger pi) return (int)pi.Value + 1;
        if (pageObj is not PdfDictionary pageDict) return 0;
        var ownerDoc = reader.OwnerDocument;
        if (ownerDoc is null) return 0;
        var pages = ownerDoc.Pages;
        for (var i = 1; i <= pages.Count; i++)
            if (ReferenceEquals(pages[i].Dict, pageDict)) return i;
        return 0;
    }

    /// <summary>The link area covering the given device point, if any.</summary>
    private static LinkRect? LinkAt(List<LinkRect>? links, double x, double y)
    {
        if (links is null) return null;
        return links.FirstOrDefault(l => l.Contains(x, y));
    }

    /// <summary>
    /// Define the clip a W or W* set on a painted path: the path itself, intersected with the
    /// clip already in force by referring to it from the definition. Returns the new clip's id.
    /// </summary>
    private string AddClipPath(string d, bool evenOdd, string? outer)
    {
        var id = $"clip{++_clipCounter}";
        _clipDefs.Append($"<clipPath id=\"{id}\"");
        if (outer is not null) _clipDefs.Append($" clip-path=\"url(#{outer})\"");
        _clipDefs.Append($"><path d=\"{d}\"");
        if (evenOdd) _clipDefs.Append(" clip-rule=\"evenodd\"");
        _clipDefs.AppendLine(" /></clipPath>");
        return id;
    }

    /// <summary>The clip-path and mask attributes of an element drawn under the state's clip and soft mask, or
    /// nothing. Both are in page space, so an element with a transform of its own carries them on a group.</summary>
    private static string ClipAttribute(GState gs) =>
        (gs.ClipId is null ? "" : $" clip-path=\"url(#{gs.ClipId})\"") + (gs.MaskId is null ? "" : $" mask=\"url(#{gs.MaskId})\"");

    /// <summary>Transform a point by an affine matrix.</summary>
    private static (double x, double y) Apply(double[] m, double x, double y) =>
        (m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]);

}
