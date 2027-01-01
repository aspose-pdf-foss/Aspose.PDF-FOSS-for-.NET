namespace Aspose.Pdf.Text;

/// <summary>The line of a page a text is drawn on: its direction, in degrees, and how far its baseline runs from the
/// page's origin, in points across that direction - null where the text was moved since it was read.</summary>
internal readonly record struct SourceLine(double Rotation, double? Offset)
{
    /// <summary>How far from level, in degrees, a line still counts as level text.</summary>
    private const double LevelTolerance = 0.1;

    /// <summary>Whether the line is turned off the level, either way up.</summary>
    internal bool IsTurned => Math.Abs(Math.IEEERemainder(Rotation, 180)) > LevelTolerance;

    /// <summary>The line through a point of the page in the direction of a step along it.</summary>
    internal static double OffsetOf(double x, double y, double run, double rise) => (y * run - x * rise) / Math.Sqrt(run * run + rise * rise);

    /// <summary>Whether a run that opens at one point of the page is, on this line, the text that stands at another: the
    /// baselines are the same and the two points lie side by side along it.</summary>
    internal bool Opens(double x, double y, Position text, double tolerance)
    {
        var (sin, cos) = (Math.Sin(Rotation * Math.PI / 180), Math.Cos(Rotation * Math.PI / 180));
        return Offset is { } offset && Math.Abs(OffsetOf(x, y, cos, sin) - offset) <= tolerance
            && Math.Abs((x - text.XIndent) * cos + (y - text.YIndent) * sin) <= tolerance;
    }

    /// <summary>The line once its text was moved with its run by a step on the page.</summary>
    internal SourceLine MovedBy(double dx, double dy) =>
        this with { Offset = Offset + OffsetOf(dx, dy, Math.Cos(Rotation * Math.PI / 180), Math.Sin(Rotation * Math.PI / 180)) };

    /// <summary>The line once its text stands elsewhere: turned as before, its baseline no longer known.</summary>
    internal SourceLine Moved() => this with { Offset = null };
}
