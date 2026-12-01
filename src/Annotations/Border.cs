namespace Aspose.Pdf.Annotations;

/// <summary>
/// Represents a dash pattern for borders.
/// </summary>
public sealed class Dash
{
    /// <summary>Length of the dash.</summary>
    public int On { get; set; }

    /// <summary>Length of the gap.</summary>
    public int Off { get; set; }

    /// <summary>Raw dash-pattern array (alternating on/off lengths).</summary>
    public int[] Pattern { get; }

    /// <summary>Creates a dash pattern of <c>on</c> units of dash followed by <c>off</c> units of gap.</summary>
    public Dash(int on, int off)
    {
        On = on;
        Off = off;
        Pattern = new[] { on, off };
    }

    /// <summary>Construct from an explicit dash pattern (on/off pairs).</summary>
    public Dash(int[] pattern)
    {
        Pattern = pattern ?? System.Array.Empty<int>();
        On = Pattern.Length > 0 ? Pattern[0] : 0;
        Off = Pattern.Length > 1 ? Pattern[1] : 0;
    }
}

/// <summary>
/// Represents the border of an annotation or field widget.
/// Corresponds to the /BS dictionary entry in PDF spec.
/// </summary>
public sealed class Border
{
    /// <summary>Border width in points. When this border is bound to an annotation
    /// (returned by <c>annotation.Border</c>), reads and writes pass through to the
    /// annotation's /BS and /Border entries so e.g. <c>annot.Border.Width = 0</c> persists.</summary>
    public int Width
    {
        get => Owner is Annotation a ? a.GetBorderWidthValue() : _width;
        set { _width = value; if (Owner is Annotation a) a.SetBorderWidthValue(value); }
    }
    private int _width = 1;

    /// <summary>Dash pattern for dashed borders. Bound to the annotation's /BS /D
    /// entry when this border belongs to an annotation, so a dash set after
    /// <c>annotation.Border = border</c> still persists.</summary>
    public Dash? Dash
    {
        get
        {
            if (Owner is Annotation a) return a.GetBorderDashValue() is { } p ? new Dash(p) : _dash;
            return _dash;
        }
        set { _dash = value; if (Owner is Annotation a) a.SetBorderDashValue(value?.Pattern); }
    }
    private Dash? _dash;

    /// <summary>Border style. Bound to the annotation's /BS /S entry when this border
    /// belongs to an annotation (mirrors <see cref="Width"/>).</summary>
    public BorderStyle Style
    {
        get => Owner is Annotation a ? a.GetBorderStyleValue() : _style;
        set { _style = value; if (Owner is Annotation a) a.SetBorderStyleValue(value); }
    }
    private BorderStyle _style = BorderStyle.Solid;

    /// <summary>Border effect (cloudy, none). Bound to the annotation's /BE /S entry when
    /// this border belongs to an annotation (mirrors <see cref="Width"/>).</summary>
    public BorderEffect Effect
    {
        get => Owner is Annotation a ? a.GetBorderEffectValue() : _effect;
        set { _effect = value; if (Owner is Annotation a) a.SetBorderEffectValue(value, EffectIntensity); }
    }
    private BorderEffect _effect = BorderEffect.None;

    /// <summary>Intensity of the border effect. Bound to the annotation's /BE /I entry when
    /// this border belongs to an annotation.</summary>
    public int EffectIntensity
    {
        get => Owner is Annotation a ? a.GetBorderEffectIntensityValue() : _effectIntensity;
        set { _effectIntensity = value; if (Owner is Annotation a) a.SetBorderEffectValue(Effect, value); }
    }
    private int _effectIntensity;

    /// <summary>Horizontal corner radius for rounded rectangle borders.</summary>
    public double HCornerRadius { get; set; }

    /// <summary>Vertical corner radius for rounded rectangle borders.</summary>
    public double VCornerRadius { get; set; }

    /// <summary>The annotation this border belongs to (may be null).</summary>
    internal object? Owner { get; }

    public Border(object? owner = null) { Owner = owner; }

    /// <summary>Construct a border bound to <paramref name="parent"/>.</summary>
    public Border(Annotation parent) : this((object?)parent) { }
}

/// <summary>
/// Border style for annotations and fields.
/// </summary>
public enum BorderStyle
{
    Solid,
    Dashed,
    Beveled,
    Inset,
    Underline,
}

/// <summary>
/// Border effect applied to annotations.
/// </summary>
public enum BorderEffect
{
    None,
    Cloudy,
}

/// <summary>The scalloped outline of a cloudy border (PDF 32000 §12.5.4, /BE /S /C): a closed
/// path redrawn as a run of arcs that bulge outward, larger with the effect's intensity.</summary>
internal static class CloudyBorder
{
    /// <summary>The length of one scallop's chord, in points, per unit of intensity.</summary>
    private const double ChordPerIntensity = 7.9;

    /// <summary>How far a scallop rises above its chord, as a share of the chord.</summary>
    private const double RiseShare = 0.27;

    /// <summary>The control-point lift that carries a cubic through a rise of one unit at mid-chord.</summary>
    private const double CubicLift = 4.0 / 3.0;

    /// <summary>The pieces an ellipse is walked in before it is scalloped.</summary>
    private const int EllipseSteps = 72;

    /// <summary>How far, in points, the scallops of this intensity reach outside the path they follow.</summary>
    internal static double Reach(int intensity) => ChordPerIntensity * intensity * RiseShare;

    /// <summary>The corners of the ellipse inscribed in a box, walked counter-clockwise.</summary>
    internal static List<(double X, double Y)> Ellipse(double x, double y, double w, double h)
    {
        var points = new List<(double X, double Y)>(EllipseSteps);
        for (var i = 0; i < EllipseSteps; i++)
        {
            var t = 2 * Math.PI * i / EllipseSteps;
            points.Add((x + w / 2 + w / 2 * Math.Cos(t), y + h / 2 + h / 2 * Math.Sin(t)));
        }
        return points;
    }

    /// <summary>Append the closed path through <paramref name="corners"/> as scallops: every
    /// edge is cut into whole chords of about the intensity's length and each chord becomes
    /// an arc on the outer side of the path.</summary>
    internal static void AppendPath(Content.ContentStreamBuilder b, IReadOnlyList<(double X, double Y)> corners, int intensity)
    {
        if (corners.Count < 2) return;
        var chord = ChordPerIntensity * Math.Max(1, intensity);
        double area = 0;
        for (var i = 0; i < corners.Count; i++)
        {
            var (ax, ay) = corners[i];
            var (bx, by) = corners[(i + 1) % corners.Count];
            area += ax * by - bx * ay;
        }
        // The outer side lies to the right of an edge walked counter-clockwise.
        var side = area >= 0 ? 1.0 : -1.0;
        b.MoveTo(corners[0].X, corners[0].Y);
        var (fromX, fromY) = corners[0];
        for (var i = 0; i < corners.Count; i++)
        {
            var (toX, toY) = corners[(i + 1) % corners.Count];
            double dx = toX - fromX, dy = toY - fromY;
            var length = Math.Sqrt(dx * dx + dy * dy);
            // A short step (an ellipse's) is gathered with the next ones until a chord is full.
            if (length < chord && i < corners.Count - 1) continue;
            if (length <= 0) continue;
            var pieces = Math.Max(1, (int)Math.Round(length / chord));
            double lift = length / pieces * RiseShare * CubicLift;
            double ox = dy / length * side * lift, oy = -dx / length * side * lift;
            for (var k = 1; k <= pieces; k++)
            {
                double sx = fromX + dx * (k - 1) / pieces, sy = fromY + dy * (k - 1) / pieces;
                double ex = fromX + dx * k / pieces, ey = fromY + dy * k / pieces;
                b.CurveTo(sx + ox, sy + oy, ex + ox, ey + oy, ex, ey);
            }
            (fromX, fromY) = (toX, toY);
        }
        b.ClosePath();
    }
}
