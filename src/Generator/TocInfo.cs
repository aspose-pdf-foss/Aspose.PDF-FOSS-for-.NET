using Aspose.Pdf.Text;

namespace Aspose.Pdf;

/// <summary>
/// Table of contents information for a page.
/// When set on a page via <see cref="Page.TocInfo"/>, the page acts as a TOC page.
/// </summary>
public sealed partial class TocInfo
{
    /// <summary>Creates TOC settings that show page numbers with dotted leaders, count the TOC pages in the numbering, and use a default column layout.</summary>
    public TocInfo()
    {
        ColumnInfo = new ColumnInfo();
        IsShowPageNumbers = true;
        IsCountTocPages = true;
        LineDash = TabLeaderType.Dot;
    }

    /// <summary>Title displayed at the top of the TOC page.</summary>
    public TextFragment? Title { get; set; }

    /// <summary>The headers of an authored tagged document that asked for an entry on this
    /// page (<see cref="LogicalStructure.HeaderElement.AddEntryToTocPage"/>), each with the
    /// TOC item that stands for it; the render writes the entries once it knows the pages.</summary>
    internal List<(LogicalStructure.HeaderElement Header, LogicalStructure.StructureElement Item)> TaggedEntries { get; } = new();

    /// <summary>The header bound to this page's title through
    /// <see cref="LogicalStructure.TOCElement.LinkTocPageTitleToHeaderElement"/>: the title's
    /// marked content is that header's content.</summary>
    internal LogicalStructure.HeaderElement? TitleHeader { get; set; }

    /// <summary>Whether page numbers are shown next to each TOC entry.</summary>
    public bool IsShowPageNumbers { get; set; }

    /// <summary>Multi-column layout descriptor for the TOC page. Auto-initialised
    /// so callers can write <c>tocInfo.ColumnInfo.ColumnCount = 2</c> directly.</summary>
    public ColumnInfo? ColumnInfo { get; set; }

    /// <summary>True when the TOC headings should also be appended to the
    /// document's outline tree. Stored only — the FOSS TOC pipeline does not
    /// emit /Outlines entries.</summary>
    public bool CopyToOutlines { get; set; }

    /// <summary>Length of <see cref="FormatArray"/>; setter resizes the array
    /// padding with default <see cref="LevelFormat"/> instances.</summary>
    public int FormatArrayLength
    {
        get => FormatArray?.Length ?? 0;
        set
        {
            if (value <= 0) { FormatArray = Array.Empty<LevelFormat>(); return; }
            var src = FormatArray ?? Array.Empty<LevelFormat>();
            var dst = new LevelFormat[value];
            for (var i = 0; i < value; i++)
                dst[i] = i < src.Length ? src[i] : new LevelFormat();
            FormatArray = dst;
        }
    }

    /// <summary>Per-level format descriptors. Stored only.</summary>
    public LevelFormat[]? FormatArray { get; set; }

    /// <summary>True when the TOC's own page count is included in the
    /// destination page numbers it prints. Stored only.</summary>
    public bool IsCountTocPages { get; set; }

    /// <summary>Tab-leader style between heading text and page number.</summary>
    public TabLeaderType LineDash { get; set; }

    /// <summary>String inserted before each page number ("p. ", "Page ", …).</summary>
    public string? PageNumbersPrefix { get; set; }
}

/// <summary>Per-heading-level TOC formatting descriptor (line-dash style,
/// margins, indent, text state). Stored only by the FOSS TOC pipeline.</summary>
public sealed class LevelFormat
{
    /// <summary>Creates a level format with a dotted leader, an empty margin and a default text state.</summary>
    public LevelFormat() { }

    /// <summary>Leader style for this level's entries. The per-level default
    /// is Dot: once a FormatArray is in play, each level's own LineDash governs
    /// its leader (an explicit None suppresses it) and the TocInfo-level
    /// LineDash is consulted only when no level format exists.</summary>
    public TabLeaderType LineDash { get; set; } = TabLeaderType.Dot;

    /// <summary>Margin for this level's TOC entry. Auto-initialized so callers
    /// can write <c>level.Margin.Left = 0</c> on a fresh instance.</summary>
    public MarginInfo Margin { get; set; } = new MarginInfo();

    /// <summary>Gets or sets the extra indent in points for the second and later lines of a wrapped TOC entry at this level. Defaults to 0.</summary>
    public float SubsequentLinesIndent { get; set; }

    /// <summary>Text state for this level's TOC entry. Auto-initialized so
    /// callers can write <c>level.TextState.FontSize = 10</c> directly.</summary>
    public Aspose.Pdf.Text.TextState TextState { get; set; } = new Aspose.Pdf.Text.TextState();
}

/// <summary>
/// Represents a TOC heading entry that links to a destination page.
/// Added to a page's Paragraphs collection.
/// </summary>
public partial class Heading : BaseParagraph
{
    /// <summary>Heading level (1-based).</summary>
    public int Level { get; set; }

    /// <summary>Numbering style used for auto-numbered headings.</summary>
    public NumberingStyle Style { get; set; }

    /// <summary>Text segments of this heading entry.</summary>
    public TextSegmentCollection Segments { get; } = new();

    /// <summary>The TOC page this heading belongs to.</summary>
    public Page? TocPage { get; set; }

    /// <summary>The destination page this heading links to.</summary>
    public Page? DestinationPage { get; set; }

    /// <summary>
    /// Y coordinate (in points) of the destination on
    /// <see cref="DestinationPage"/> that this TOC entry's link points
    /// to. Used by the layout engine when emitting the TOC's link
    /// annotations so the click jumps to the right vertical position.
    /// Stored only; per-entry destination links are not currently emitted.
    /// </summary>
    public double Top { get; set; }

    /// <summary>Whether the heading is inserted into the TOC list.</summary>
    public bool IsInList { get; set; }

    /// <summary>For an entry an authored tagged document asked for (HeaderElement.AddEntryToTocPage):
    /// the header it stands for and the TOC item that carries it in the structure tree; the drawn
    /// entry is then marked content and a link the structure wiring ties to that item.</summary>
    internal (LogicalStructure.StructureElement Header, LogicalStructure.StructureElement Item)? TaggedEntry { get; set; }

    /// <summary>Whether the heading number is auto-incremented.</summary>
    public bool IsAutoSequence { get; set; }

    /// <summary>Default text state applied to the heading text. Stored
    /// only; the heading layout reads font/size from the first segment's
    /// TextState.</summary>
    public Aspose.Pdf.Text.TextState TextState { get; set; } = new();

    /// <summary>Convenience text accessor — sets a single TextSegment as the heading text.</summary>
    public string Text
    {
        get => Segments.Count > 0 ? Segments[1].Text : string.Empty;
        set
        {
            Segments.Clear();
            Segments.Add(new TextSegment(value));
        }
    }

    /// <summary>Creates a heading at the given 1-based level.</summary>
    public Heading(int level) => Level = level;

    /// <summary>Heading auto-sequence start number. Stored only.</summary>
    public int StartNumber { get; set; } = 1;

    /// <summary>Custom user label shown in place of the auto number. Stored only.</summary>
    public TextSegment? UserLabel { get; set; }

    /// <summary>Shallow clone of this heading. Segments list is empty; configure as needed.</summary>
    public override object Clone()
    {
        var copy = new Heading(Level)
        {
            Style = Style,
            TocPage = TocPage,
            DestinationPage = DestinationPage,
            Top = Top,
            IsInList = IsInList,
            IsAutoSequence = IsAutoSequence,
            TextState = TextState,
            StartNumber = StartNumber,
            UserLabel = UserLabel,
        };
        return copy;
    }

    /// <summary>Clone the heading and copy its segments by reference.</summary>
    public object CloneWithSegments()
    {
        var copy = (Heading)Clone();
        foreach (var s in Segments) copy.Segments.Add(s);
        return copy;
    }

    /// <summary>
    /// Build the content stream for this heading entry on the TOC page.
    /// Returns the rendered height in points.
    /// </summary>
    /// <summary>Format <paramref name="n"/> (1-based) for an auto-sequenced
    /// heading according to <paramref name="style"/>. Returns the bare token
    /// (e.g. "iv", "C", "3") with no trailing separator.</summary>
    internal static string FormatNumber(NumberingStyle style, int n)
    {
        switch (style)
        {
            case NumberingStyle.LowerRoman: return ToRoman(n).ToLowerInvariant();
            case NumberingStyle.UpperRoman: return ToRoman(n);
            case NumberingStyle.LowerAlpha: return ToAlpha(n).ToLowerInvariant();
            case NumberingStyle.UpperAlpha: return ToAlpha(n);
            case NumberingStyle.None: return string.Empty;
            default: return n.ToString();
        }
    }

    private static string ToRoman(int n)
    {
        if (n <= 0) return n.ToString();
        var map = new (int v, string s)[]
        {
            (1000,"M"),(900,"CM"),(500,"D"),(400,"CD"),(100,"C"),(90,"XC"),
            (50,"L"),(40,"XL"),(10,"X"),(9,"IX"),(5,"V"),(4,"IV"),(1,"I"),
        };
        var sb = new System.Text.StringBuilder();
        foreach (var (v, s) in map) { while (n >= v) { sb.Append(s); n -= v; } }
        return sb.ToString();
    }

    private static string ToAlpha(int n)
    {
        // 1->A, 26->Z, 27->AA, ...
        var sb = new System.Text.StringBuilder();
        while (n > 0) { n--; sb.Insert(0, (char)('A' + n % 26)); n /= 26; }
        return sb.ToString();
    }

    internal (byte[] content, double height) Build(Page page, double x, double y, string fontName)
        => Build(page, x, y, fontName, "");

    /// <summary>The height <see cref="Build(Page, double, double, string, string)"/> takes at
    /// <paramref name="x"/> on <paramref name="page"/>, without drawing it.</summary>
    internal double MeasureHeight(Page page, double x, double rightMargin = DefaultHeadingRightMargin)
    {
        var tb = WrapLines(page, x, rightMargin);
        return tb.fontSize + (tb.lines.Count - 1) * tb.lineSpacing;
    }

    /// <summary>The right margin a heading wraps against when its caller names none.</summary>
    internal const double DefaultHeadingRightMargin = 72;

    /// <summary>The distance from a numbered heading's label start to its text: a tab stop
    /// the text starts at, or the label's own end when the label is wider.</summary>
    private const double LabelTabPt = 20;

    /// <summary>The face a content heading is set in: its own font, else its first segment's;
    /// Helvetica when neither names one. It was always Helvetica.</summary>
    private Document.TocEntryFace HeadingFace()
    {
        var font = TextState.ExplicitFont ?? Segments.FirstOrDefault(s => !string.IsNullOrEmpty(s.Text))?.TextState.ExplicitFont;
        return font is not null && Document.TocEntryFace.Of(font, Color.Black) is { } face
            ? face : Document.TocEntryFace.Standard("Helvetica", Color.Black);
    }

    /// <summary>The heading's size, line pitch and its text wrapped to the page width.</summary>
    private TocBuildState WrapLines(Page page, double x, double rightMargin)
    {
        var tb = new TocBuildState();
        tb.face = HeadingFace();
        tb.totalText = string.Join("", Segments.Select(s => s.Text));
        // Real Helvetica advances for the wrap: the crude half-em estimate
        // under-fills typical lines (breaking ~10 chars early); each line
        // must fill to the real measured width.
        static double MeasureHelv(string s, double fs)
        {
            double w = 0;
            foreach (var c in s)
            {
                var cw = Aspose.Pdf.Text.Standard14Fonts.GetWidth("Helvetica", c < 256 ? c : '?');
                if (cw < 0) cw = 500;
                w += cw * fs / 1000.0;
            }
            return w;
        }
        if (TextState.FontSizeTouched) tb.fontSize = TextState.FontSize;
        else
            tb.fontSize = Segments.FirstOrDefault(s => s.TextState.FontSizeTouched)?.TextState.FontSize
                ?? (Segments.Count > 0 ? Segments[1].TextState.FontSize : 12);
        // Wrapped lines pitch one font size apart, as a text fragment's do (a 10 pt heading
        // steps 10, where it stepped 12), unless the segment sets its own leading.
        tb.lineSpacing = Segments.Count > 0 && Segments[1].TextState.LineSpacing > 0
            ? Segments[1].TextState.LineSpacing
            : tb.fontSize;

        // The text wraps at the page's right margin (it wrapped 72 pt from the edge whatever
        // the margin), measured in the face it is drawn in.
        tb.availWidth = page.LayoutFrameWidth - x - rightMargin;
        var face = tb.face;
        var helvetica = face.Program is null && face.Std14 == "Helvetica";
        var size = tb.fontSize;
        tb.measure = s => helvetica ? MeasureHelv(s, size) : face.Measure(s, size);

        tb.lines = new List<string>();
        tb.cur = new System.Text.StringBuilder();
        foreach (var word in tb.totalText.Split(' '))
        {
            var trial = tb.cur.Length == 0 ? word : tb.cur + " " + word;
            if (tb.measure(trial) <= tb.availWidth || tb.cur.Length == 0)
            {
                if (tb.cur.Length > 0) tb.cur.Append(' ');
                tb.cur.Append(word);
            }
            else
            {
                tb.lines.Add(tb.cur.ToString());
                tb.cur.Clear();
                tb.cur.Append(word);
            }
        }
        if (tb.cur.Length > 0 || tb.lines.Count == 0) tb.lines.Add(tb.cur.ToString());
        return tb;
    }

    internal (byte[] content, double height) Build(Page page, double x, double y,
        string fontName, string numberPrefix, double rightMargin = DefaultHeadingRightMargin)
    {
        var tb = WrapLines(page, x, rightMargin);
        tb.builder = new Content.ContentStreamBuilder();
        // The heading's own face, when it names one: a Standard-14 font by its resource, a
        // TrueType face embedded and shown by glyph id.
        var face = tb.face;
        var faceFont = face.Std14 == "Helvetica" ? fontName : Table.RegisterFont(page, face.Std14);
        byte[]? Glyphs(string s)
        {
            if (face.Program is not { } program || s.Length == 0) return null;
            var (res, hex) = Aspose.Pdf.Text.Type0FontEmbedder.Embed(Table.ResolvePageFontDict(page), program,
                face.Name, Aspose.Pdf.Text.BidiReorderer.HebrewToVisual(s), stripSpacesInBaseFont: true);
            faceFont = res;
            return hex;
        }
        var lineGlyphs = tb.lines.Select(Glyphs).ToList();
        var prefixGlyphs = Glyphs(numberPrefix);

        tb.capHeight = Aspose.Pdf.Text.Standard14Fonts.GetCapHeight("Helvetica");
        tb.ascent = tb.capHeight > 0 ? tb.capHeight / 1000.0 * tb.fontSize : tb.fontSize * 0.7;
        tb.baseline = y - tb.ascent;

        // Every content heading opens with an EMPTY text show at
        // the line start in the auto-created first segment's own size (so
        // extraction reports an empty 10 pt fragment before a 12 pt heading).
        if (Segments.Count > 1 && string.IsNullOrEmpty(Segments[1].Text))
            tb.builder.BeginText().SetFont(fontName, Segments[1].TextState.FontSize > 0
                    ? (double)Segments[1].TextState.FontSize : 10)
                .SetFillColor(0, 0, 0)
                .MoveTextPosition(x, tb.baseline).ShowText(string.Empty).EndText();

        tb.textX = x;
        if (numberPrefix.Length > 0)
        {
            tb.builder.BeginText().SetFont(faceFont, tb.fontSize).SetFillColor(0, 0, 0)
                .MoveTextPosition(x, tb.baseline);
            if (prefixGlyphs is not null) tb.builder.ShowTextHex(prefixGlyphs);
            else tb.builder.ShowText(numberPrefix);
            tb.builder.EndText();
            // The text starts at the label's tab stop, or where a label wider than the stop
            // ends ("1.1.1.1  " runs past it): it used to start at the stop and overprint.
            tb.textX = x + System.Math.Max(LabelTabPt, tb.measure(numberPrefix));
        }

        tb.builder.BeginText();
        tb.builder.SetFont(faceFont, tb.fontSize);
        tb.builder.SetFillColor(0, 0, 0);
        tb.builder.MoveTextPosition(tb.textX, tb.baseline);

        for (var i = 0; i < tb.lines.Count; i++)
        {
            // Continuation lines return to the heading's left edge (the
            // number-tab indent applies to the FIRST line only —
            // "b.a  the value…" wraps back to the margin).
            if (i == 1)
                tb.builder.MoveTextPosition(x - tb.textX, -tb.lineSpacing);
            else if (i > 1)
                tb.builder.MoveTextPosition(0, -tb.lineSpacing);
            if (lineGlyphs[i] is { } glyphs) tb.builder.ShowTextHex(glyphs);
            else tb.builder.ShowText(tb.lines[i]);
        }
        tb.builder.EndText();

        tb.height = tb.fontSize + (tb.lines.Count - 1) * tb.lineSpacing;
        return (tb.builder.Build(), tb.height);
    }
}
