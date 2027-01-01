using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextReplacer
{
    /// <summary>A baseline whose rise on the page is under this share of its run is level.</summary>
    private const double LevelLineRise = 1e-3;

    /// <summary>How far the direction of a line may differ from the one asked for, in degrees.</summary>
    private const double RotationTolerance = 1;

    /// <summary>How far off the baseline of a turned line a fragment's position may stand, in heights of its text: it is
    /// given at the descent, and the next line begins a whole height away.</summary>
    private const double OffBaselineShare = 0.5;

    /// <summary>How far from the baseline asked for, in points, that of a turned line may run: the rounding of its numbers.</summary>
    private const double SameBaselineTolerance = 0.1;

    /// <summary>How far along a turned line a shown text may start from the place asked for, in heights of the text: less
    /// than the narrowest letter takes, so that of two equal letters shown one by one only the one asked for is met.</summary>
    private const double AlongLineShare = 0.2;

    /// <summary>The metrics of the fonts met, kept for the passes one edit makes over the page.</summary>
    private readonly Dictionary<PdfDictionary, FontMetrics?> _penMetrics = new();

    /// <summary>What a show operator has shown and the text state it was shown in, kept until its advance is asked for.</summary>
    private readonly record struct ShownText(PdfObject Shown, PdfDictionary Font, double FontSize, double CharSpacing,
        double WordSpacing, double HorizontalScale);

    private bool IsScopedToAPlace => TargetX is not null || TargetY is not null || OccurrenceX is not null;

    /// <summary>
    /// Moves the pen past what a show operator has shown: a show that no move operator precedes stands where those
    /// before it left the pen, at an X of its own - and on a turned line at a Y of its own - by which an edit scoped to
    /// one place tells it from the others. The advance is measured when a line's place is asked for (see PenOf).
    /// </summary>
    private void AdvancePen(ReflowReplaceState rr)
    {
        rr.penMoved = true;
        if (IsScopedToAPlace && ShownNow(rr) is { } shown) rr.shownBefore.Add(shown);
    }

    private static void SeatPen(ReflowReplaceState rr)
    {
        (rr.penMoved, rr.pen) = (false, 0);
        rr.shownBefore.Clear();
    }

    private static ShownText? ShownNow(ReflowReplaceState rr) => rr.operands.Count == 0 || rr.currentFontDict is not { } font ? null
        : new ShownText(rr.operands[0].obj, font, rr.currentFontSize, rr.tcSpacing, rr.twSpacing, rr.horizontalScale);

    /// <summary>How far the pen stands along the line from the text position last set, in text space.</summary>
    private double PenOf(ReflowReplaceState rr, PdfReader reader)
    {
        foreach (var shown in rr.shownBefore) rr.pen += AdvanceOf(shown, reader);
        rr.shownBefore.Clear();
        return rr.pen;
    }

    /// <summary>The advance of a shown string or kerned array; 0 where its font has no metrics.</summary>
    private double AdvanceOf(ShownText shown, PdfReader reader)
    {
        if (!_penMetrics.TryGetValue(shown.Font, out var metrics))
        {
            try { metrics = FontMetrics.FromFontDict(shown.Font, reader); }
            catch { metrics = null; /* a font program that does not parse leaves the pen where it was */ }
            _penMetrics[shown.Font] = metrics;
        }
        if (metrics is null) return 0;
        var measure = new TjSplitComputeState { metrics = metrics, isCid = metrics.IsCid, codes = ShowCodespace.OfShown(shown.Font, reader), fontSize = shown.FontSize, tc = shown.CharSpacing, tw = shown.WordSpacing };
        IEnumerable<PdfObject> items = shown.Shown is PdfArray array ? array : [shown.Shown];
        return shown.HorizontalScale
            * items.Sum(item => item is PdfString text ? AdvOf(measure, text.Value) : -ToDouble(item) * shown.FontSize / 1000.0);
    }

    /// <summary>The page's step for a unit of text space along the baseline.</summary>
    private static (double run, double rise) LineStep(ReflowReplaceState rr) =>
        (rr.ctmA * rr.tmA + rr.ctmC * rr.tmB, rr.ctmB * rr.tmA + rr.ctmD * rr.tmB);

    private static bool IsLevel((double run, double rise) step) => Math.Abs(step.rise) <= LevelLineRise * Math.Abs(step.run);

    /// <summary>
    /// Whether the operator at hand shows its text at the place the edit is scoped to. A level line is told by its Y. On a
    /// turned line the place is measured along the line and across it: a part of a shown text may lie anywhere along what
    /// is shown. Across it the baselines are compared, or where the one asked for is not known the position, which stands off
    /// the baseline by a part of the text's height. An edit that does not say how its line is turned reaches a turned line only at the point it is scoped to.
    /// </summary>
    private bool IsAtTarget(ReflowReplaceState rr, PdfReader reader)
    {
        if (!IsScopedToAPlace) return true;
        var step = LineStep(rr);
        if (TargetLine is { Rotation: var rotation }
            && Math.Abs(Math.IEEERemainder(Math.Atan2(step.rise, step.run) * 180 / Math.PI - rotation, 360)) > RotationTolerance) return false;
        if (IsLevel(step))
        {
            if (OnTargetBaseline && TargetLine is { Offset: { } level })
            {
                if (Math.Abs(BaselineOffset(rr) - level) > SameBaselineTolerance) return false;
            }
            else if (!IsAtTargetY(rr.tmTx, rr.tmTy, rr.ctmB, rr.ctmD, rr.ctmTy)) return false;
            return TargetX is null || IsAtTargetX(rr.tmTx + PenOf(rr, reader) * rr.tmA, rr.tmTy + rr.pen * rr.tmB, rr.ctmA, rr.ctmC, rr.ctmTx);
        }
        var (x, y) = (rr.tmTx + PenOf(rr, reader) * rr.tmA, rr.tmTy + rr.pen * rr.tmB);
        var atStart = IsAtTargetY(x, y, rr.ctmB, rr.ctmD, rr.ctmTy) && IsAtTargetX(x, y, rr.ctmA, rr.ctmC, rr.ctmTx);
        if (TargetY is not { } targetY || (TargetX ?? OccurrenceX) is not { } targetX || TargetLine is not { } line) return atStart;
        var (along, across) = FromPenToPlace(rr, rr.pen, targetX, targetY);
        var textHeight = rr.currentFontSize * Math.Sqrt(Math.Pow(rr.ctmA * rr.tmC + rr.ctmC * rr.tmD, 2) + Math.Pow(rr.ctmB * rr.tmC + rr.ctmD * rr.tmD, 2));
        if (line.Offset is { } offset ? Math.Abs(BaselineOffset(rr) - offset) > SameBaselineTolerance : Math.Abs(across) > textHeight * OffBaselineShare) return false;
        var length = MatchWholeOperator || OccurrenceX is null || ShownNow(rr) is not { } shown ? 0
            : AdvanceOf(shown, reader) * Math.Sqrt(step.run * step.run + step.rise * step.rise);
        var slack = OnTargetBaseline && MatchWholeOperator ? TargetXTolerance : textHeight * AlongLineShare;
        return along >= -slack && along <= length + slack;
    }

    private static double BaselineOffset(ReflowReplaceState rr)
    {
        var (run, rise) = LineStep(rr);
        return SourceLine.OffsetOf(rr.ctmA * rr.tmTx + rr.ctmC * rr.tmTy + rr.ctmTx, rr.ctmB * rr.tmTx + rr.ctmD * rr.tmTy + rr.ctmTy, run, rise);
    }

    /// <summary>The way on the page from a point of the line to the place the edit is scoped to: along the line, by the slant
    /// its text stands at, and across it.</summary>
    private static (double along, double across) FromPenToPlace(ReflowReplaceState rr, double pen, double targetX, double targetY)
    {
        var (x, y) = (rr.tmTx + pen * rr.tmA, rr.tmTy + pen * rr.tmB);
        var dx = targetX - (rr.ctmA * x + rr.ctmC * y + rr.ctmTx);
        var dy = targetY - (rr.ctmB * x + rr.ctmD * y + rr.ctmTy);
        var (run, rise) = LineStep(rr);
        var unit = Math.Sqrt(run * run + rise * rise);
        var across = (dy * run - dx * rise) / unit;
        // The place is given at the descent, which a slanted text has off to the side of its baseline.
        var (upRun, upRise) = (rr.ctmA * rr.tmC + rr.ctmC * rr.tmD, rr.ctmB * rr.tmC + rr.ctmD * rr.tmD);
        var height = run * upRise - rise * upRun;
        var slant = height == 0 ? 0 : (upRun * run + upRise * rise) / height;
        return ((dx * run + dy * rise) / unit - across * slant, across);
    }

    /// <summary>How far along the line a point of it stands from the place the edit is scoped to.</summary>
    private double DistanceAlongLine(ReflowReplaceState rr, double pen, double targetX)
    {
        if (TargetY is { } targetY && !IsLevel(LineStep(rr))) return Math.Abs(FromPenToPlace(rr, pen, targetX, targetY).along);
        return Math.Abs(rr.ctmA * (rr.tmA * pen + rr.tmTx) + rr.ctmC * (rr.tmB * pen + rr.tmTy) + rr.ctmTx - targetX);
    }
}
