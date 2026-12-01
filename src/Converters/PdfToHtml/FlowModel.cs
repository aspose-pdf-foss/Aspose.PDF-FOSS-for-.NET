namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    /// <summary>A box in page space (PDF points, y up): left, bottom, right, top.</summary>
    private readonly record struct FlowBox(double L, double B, double R, double T)
    {
        public double W => R - L;
        public double H => T - B;
        public double Area => Math.Max(0, W) * Math.Max(0, H);
        public double CenterX => (L + R) / 2;
        public double CenterY => (B + T) / 2;

        public static FlowBox Of(Rectangle r) => new(Math.Min(r.LLX, r.URX), Math.Min(r.LLY, r.URY),
            Math.Max(r.LLX, r.URX), Math.Max(r.LLY, r.URY));

        public bool HoldsCenterOf(FlowBox other) =>
            other.CenterX >= L && other.CenterX <= R && other.CenterY >= B && other.CenterY <= T;

        public bool Holds(FlowBox other, double slack) =>
            other.L >= L - slack && other.R <= R + slack && other.B >= B - slack && other.T <= T + slack;

        public bool Touches(FlowBox other, double reach) =>
            other.L <= R + reach && other.R >= L - reach && other.B <= T + reach && other.T >= B - reach;

        public bool Near(FlowBox other, double tolerance) =>
            Math.Abs(L - other.L) <= tolerance && Math.Abs(R - other.R) <= tolerance
            && Math.Abs(B - other.B) <= tolerance && Math.Abs(T - other.T) <= tolerance;

        public FlowBox Union(FlowBox other) =>
            new(Math.Min(L, other.L), Math.Min(B, other.B), Math.Max(R, other.R), Math.Max(T, other.T));

        public FlowBox Inset(double by) => new(L + by, B + by, R - by, T - by);
    }

    /// <summary>What a run of text looks like: the font face the export ships for it, the family and generic
    /// family it falls back to, its size and colour.</summary>
    private sealed record FlowStyle(string Face, string Family, string Generic, double Size, string Color, bool Bold, bool Italic);

    /// <summary>Where a run sits against the baseline of its line.</summary>
    private enum FlowScript { None, Super, Sub }

    /// <summary>One run of text in one style, with the box it occupies on the page.</summary>
    private sealed class FlowRun
    {
        public string Text = "";
        public FlowStyle Style = null!;
        public bool Underline;
        public bool Strike;
        public string? Background;
        public string? Href;
        public FlowScript Script;
        public FlowBox Box;

        /// <summary>The address of a small picture set in the line in place of text.</summary>
        public string? Picture;

        public bool SameLookAs(FlowRun other) =>
            Style == other.Style && Underline == other.Underline && Strike == other.Strike
            && Background == other.Background && Href == other.Href && Script == other.Script
            && Picture is null && other.Picture is null;
    }

    /// <summary>A painted shape of the page: its box and the colours it is filled and stroked in.</summary>
    private sealed class FlowShape
    {
        public FlowBox Box;
        public string? Fill;
        public string? Stroke;
        public double LineWidth;
        public bool Used;

        public bool Thin => Math.Min(Box.W, Box.H) < ThinShapeExtent;
        public string? Paint => Fill ?? Stroke;
        public bool Tinted => Fill is { } fill && !IsWhite(fill);
    }

    /// <summary>A block of the flow: anything that takes its own place in the reading order.</summary>
    private abstract class FlowBlock
    {
        public FlowBox Box;
    }

    /// <summary>One line of text as the page sets it.</summary>
    private sealed class FlowLine : FlowBlock
    {
        public List<FlowRun> Runs { get; } = new();
        public double Size;
        public bool Bold;

        public string Text => string.Concat(Runs.Select(r => r.Text));
    }

    /// <summary>How a paragraph's lines sit between the edges of what holds it.</summary>
    private enum FlowAlign { Left, Center, Right, Justify }

    private sealed class FlowParagraph : FlowBlock
    {
        public List<FlowLine> Lines { get; } = new();
        public List<FlowPicture> Floats { get; } = new();
        public FlowAlign Align;
        public double MarginLeft;
        public double Indent;
        public double LineHeight;
        public bool BreakLines;
    }

    private sealed class FlowPicture : FlowBlock
    {
        public string Src = "";
        public string? Float;
    }

    /// <summary>Pictures that stand side by side.</summary>
    private sealed class FlowPictureRow : FlowBlock
    {
        public List<FlowPicture> Pictures { get; } = new();
    }

    private sealed class FlowRule : FlowBlock
    {
        public string Color = "#000000";
    }

    /// <summary>A filled or outlined box of the page with what it holds.</summary>
    private sealed class FlowFrame : FlowBlock
    {
        public string? Background;
        public string? Border;
        public double BorderWidth;
        public List<FlowBlock> Content = new();
    }

    private sealed class FlowCell
    {
        public FlowBox Box;
        public int ColSpan = 1;
        public string? Background;
        public List<FlowBlock> Content = new();
    }

    private sealed class FlowTable : FlowBlock
    {
        public List<List<FlowCell>> Rows { get; } = new();
        public string? Border;
        public double BorderWidth;
    }

    // The measures of the flow layout, in PDF points unless the name says otherwise. They are judgements of
    // what a reader takes for one edge, one line, one column - set once here, on the row's six documents.

    /// <summary>Two edges nearer than this are one edge: a run that pokes out of its box by a trailing space,
    /// a picture that just touches the end of a line.</summary>
    private const double NearPt = 2.0;

    /// <summary>A border is written no thinner and no thicker than these.</summary>
    private const double MinBorderPt = 0.5;

    private const double MaxBorderPt = 3.0;

    /// <summary>Decimals a length keeps in the stylesheet and the markup.</summary>
    private const int CssDecimals = 2;

    /// <summary>A line a little above the foot of a run, up to this share of its height, underlines it.</summary>
    private const double UnderlineRiseShare = 0.35;

    /// <summary>The thinnest a separator is written.</summary>
    private const double MinRulePt = 0.5;

    /// <summary>A block stands on the axis of what holds it when its centre is within this many points,
    /// or this share of the holder's width, of the holder's centre - and it is set in from the left by more
    /// than the margin, so a full-width block is not called centred.</summary>
    private const double AxisSlackPt = 3.0;

    private const double AxisSlackShare = 0.01;

    private const double CentredMinMarginPt = 12.0;

    /// <summary>A picture is nudged from its neighbour only by more than this.</summary>
    private const double PictureNudgePt = 0.5;

    /// <summary>A gap wider than this share of the font size between two runs is a space.</summary>
    private const double WordGapEm = 0.12;

    /// <summary>Two boxes share a line when they share this much of the lower one's height.</summary>
    private const double SharedLineShare = 0.5;

    /// <summary>The share of its height a block gives up at top and bottom when rows are told apart: line
    /// boxes of tight text overlap by their ascent and descent.</summary>
    private const double RowTrimShare = 0.2;

    /// <summary>A picture wider than this share of the column is a block, never a float.</summary>
    private const double FloatMaxWidthShare = 0.8;

    /// <summary>Lines are centred on one axis when their centres agree within this and their left edges differ by more than that.</summary>
    private const double CentreAxisTolerancePt = 2.5;

    private const double RaggedLeftPt = 4.0;

    /// <summary>A line ended early when the first word of the next one would have fitted with this much of an em to spare.</summary>
    private const double EarlyEndEm = 0.3;

    /// <summary>A single line is right-aligned when it is set in from the left by more than this share of the column.</summary>
    private const double RightAlignedMinIndentShare = 0.3;

    /// <summary>Two lines do not show justification unless they reach the column edge; three do.</summary>
    private const int JustifyMinLines = 3;

    /// <summary>The digits a list number has at most ("12.", "1.10.").</summary>
    private const int MaxMarkerDigits = 3;

    /// <summary>The private-use codes a symbol font draws its bullets from.</summary>
    private const int SymbolBulletFirst = 0xF000;

    private const int SymbolBulletLast = 0xF0FF;

    /// <summary>A shape narrower than this on either side is a rule, not an area.</summary>
    private const double ThinShapeExtent = 2.5;

    private static bool IsWhite(string cssColor) => string.Equals(cssColor, "#FFFFFF", StringComparison.OrdinalIgnoreCase);
}
