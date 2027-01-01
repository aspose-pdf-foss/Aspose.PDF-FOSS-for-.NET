namespace Aspose.Pdf.Text;

public sealed partial class TextFragment
{
    /// <summary>
    /// Rewrites the fragment's text on its page, from the surest reading of its place to the loosest: the run on the very
    /// baseline it was read on; a run near its position; the text drawn over several operators that starts at its X; and
    /// only then text of the line that reads the same, for a fragment whose X drifted from what the page states. At each
    /// place an operator that shows the whole text comes before a part of one: emptying a heading must not eat the same
    /// words inside a longer run, nor a blank fragment the spaces of its neighbours. Returns the replacer that made the
    /// edit, and whether it spans operators.
    /// </summary>
    private (TextReplacer replacer, bool acrossRuns) RewriteRun(TextReplacer replacer, string oldText, string drawn, List<double?> targetYs)
    {
        var x = _position?.XIndent;
        // The absorber joins a producer's one-letter operators into a single segment, so the count of segments says nothing
        // of the operators; a right-to-left text of several runs is rewritten run by run.
        var mayCross = (_segments.Count > 1 || oldText.Length > 1) && !(ReadsRightToLeft && _segments.Count > 1);
        var near = replacer.TargetXTolerance;
        // The baseline's height is worked out for level text; a turned one is met at the position itself.
        if (_position is { } position && TextState.SourceLine is { IsTurned: true }) targetYs = [position.YIndent];

        if (x is not null)
        {
            if (TextState.SourceLine?.Offset is not null && RewriteOnBaseline(replacer, oldText, drawn, targetYs[0], x)) return (replacer, false);
            if (RewriteNear(replacer, oldText, drawn, targetYs, x)) return (replacer, false);
            if (mayCross && (RewriteAcrossRuns(replacer, oldText, drawn, targetYs, x, TextReplacer.SamePlaceTolerance)
                    ?? RewriteAcrossRuns(replacer, oldText, drawn, targetYs, x, near)) is { } atPlace)
                return (atPlace, true);
        }
        if (RewriteNear(replacer, oldText, drawn, targetYs, null)) return (replacer, false);
        return mayCross && RewriteAcrossRuns(replacer, oldText, drawn, targetYs, null, near) is { } onLine ? (onLine, true) : (replacer, false);
    }

    /// <summary>Rewrites the run on the baseline the fragment was read on: at its very X first, for a text may be drawn twice
    /// a hair apart.</summary>
    private bool RewriteOnBaseline(TextReplacer replacer, string oldText, string drawn, double? y, double? x)
    {
        var near = replacer.TargetXTolerance;
        (replacer.OnTargetBaseline, replacer.TargetY, replacer.TargetXTolerance) = (true, y, TextReplacer.SamePlaceTolerance);
        var done = RewriteAt(replacer, oldText, drawn, whole: true, x, null)
            || RewriteAt(replacer, oldText, drawn, whole: false, null, x);
        replacer.TargetXTolerance = near;
        done = done || RewriteAt(replacer, oldText, drawn, whole: false, null, x);
        replacer.OnTargetBaseline = false;
        return done;
    }

    /// <summary>Rewrites the run near the fragment's position, or with no X given the one of its line that reads the same.
    /// Such a line-wide try edits a single whole operator: an earlier edit of the line may have shifted the fragment's own
    /// run off its X, and every other cell of the row that reads the same stands at another.</summary>
    private bool RewriteNear(TextReplacer replacer, string oldText, string drawn, List<double?> targetYs, double? x)
    {
        replacer.ReplaceFirstOnly = x is null && _position is not null;
        var done = targetYs.Exists(y =>
        {
            replacer.TargetY = y;
            return RewriteAt(replacer, oldText, drawn, whole: true, x, null);
        });
        replacer.ReplaceFirstOnly = false;
        return done || targetYs.Exists(y =>
        {
            replacer.TargetY = y;
            return RewriteAt(replacer, oldText, drawn, whole: false, null, x);
        });
    }

    private bool RewriteAt(TextReplacer replacer, string oldText, string drawn, bool whole, double? operatorX, double? occurrenceX)
    {
        if (!whole && oldText.Trim().Length == 0) return false;
        (replacer.MatchWholeOperator, replacer.TargetX, replacer.OccurrenceX) = (whole, operatorX, occurrenceX);
        replacer.Replace(SourcePage!, oldText, drawn);
        (replacer.TargetX, replacer.OccurrenceX) = (null, null);
        return replacer.ReplacementCount > 0;
    }

    /// <summary>Rewrites text drawn over several show operators; null when the line holds none.</summary>
    private TextReplacer? RewriteAcrossRuns(TextReplacer like, string oldText, string drawn, List<double?> targetYs, double? x, double tolerance)
    {
        var replacer = new TextReplacer
        {
            ForcedCidFallbackFamily = like.ForcedCidFallbackFamily, PreferredSubstituteFamily = like.PreferredSubstituteFamily,
            AllowSubsetGlyphFallback = like.AllowSubsetGlyphFallback, ReflowLineOnReplace = like.ReflowLineOnReplace,
            AnchorTrailingOnReplace = like.AnchorTrailingOnReplace, RequiredRenderMode = like.RequiredRenderMode,
            ShiftFollowersByAdvance = like.ShiftFollowersByAdvance, OccurrenceX = x, TargetXTolerance = tolerance,
            TargetLine = like.TargetLine, OnTargetBaseline = tolerance <= TextReplacer.SamePlaceTolerance && like.TargetLine?.Offset is not null,
        };
        foreach (var y in targetYs)
        {
            replacer.TargetY = y;
            replacer.ReplaceWithCrossOperator(SourcePage!, oldText, drawn);
            if (replacer.ReplacementCount > 0) return replacer;
        }
        return null;
    }

    /// <summary>Writes the fragment's new text over its segments, each found on the page by itself: the first one the page
    /// shows receives the text and the others are cleared. They are cleared before it is written, for its width may carry
    /// the runs after it along the line.</summary>
    private void RewritePieceByPiece(string drawn, int? renderMode, bool allowGlyphFallback)
    {
        TextReplacer? Edit(TextSegment piece, string text, bool findOnly) =>
            EditPiece(piece, text, renderMode, allowGlyphFallback, findOnly);

        var pieces = _segments.Where(s => !string.IsNullOrWhiteSpace(s.ContentText)).ToList();
        var receiver = pieces.Find(s => Edit(s, "", findOnly: true) is not null);
        if (receiver is null) return;
        for (var i = pieces.Count - 1; i >= 0; i--)
            if (!ReferenceEquals(pieces[i], receiver)) Edit(pieces[i], "", findOnly: false);
        Edit(receiver, drawn, findOnly: false);
    }

    /// <summary>Rewrites - or only looks for - the run of one segment. Each try is held to the segment's own place: unscoped,
    /// a segment of one letter would take that letter from every operator of the page. The whole operator comes first, for a
    /// segment maps to a run; then a part of one; the line alone last, as X drifts under a scaled matrix. Null when no try
    /// met it.</summary>
    private TextReplacer? EditPiece(TextSegment piece, string text, int? renderMode, bool allowGlyphFallback, bool findOnly)
    {
        var ys = new[] { TextState.SourceLine is { IsTurned: true } ? null : piece.BaselinePosition?.YIndent, piece.Position?.YIndent }.Where(v => v is not null).Distinct().DefaultIfEmpty(null).ToList();
        var x = piece.Position?.XIndent;
        var line = piece.TextState.SourceLine ?? TextState.SourceLine;
        foreach (var (targetX, whole, onBaseline, occurrenceX) in new (double?, bool, bool, double?)[]
                 { (x, true, true, null), (null, false, true, x), (x, true, false, null), (null, false, false, x), (x, false, false, null), (null, false, false, null) })
        {
            if (onBaseline && line?.Offset is null) continue;
            foreach (var y in ys)
            {
                var replacer = new TextReplacer
                {
                    TargetY = y, TargetX = targetX, OccurrenceX = occurrenceX, TargetLine = line, OnTargetBaseline = onBaseline,
                    MatchWholeOperator = whole, RequiredRenderMode = renderMode, AllowSubsetGlyphFallback = allowGlyphFallback,
                    AnchorTrailingOnReplace = true, FindOnly = findOnly, ReplaceFirstOnly = targetX is null && occurrenceX is null,
                };
                if (onBaseline) replacer.TargetXTolerance = TextReplacer.SamePlaceTolerance;
                replacer.Replace(SourcePage!, piece.ContentText, text);
                if (replacer.Found || replacer.ReplacementCount > 0) return replacer;
            }
            if (ys[0] is null) break; // no geometry at all: a single unscoped try
        }
        return null;
    }
}
