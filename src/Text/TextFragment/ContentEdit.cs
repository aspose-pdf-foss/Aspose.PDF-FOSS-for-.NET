
namespace Aspose.Pdf.Text;

public partial class TextFragment
{
    /// <summary>
    /// Remove this fragment's text from the page content stream. Used when a
    /// fragment is removed from an absorber's result collection: the producing
    /// text-showing operator is dropped so the next save no longer renders it.
    /// Matches the operator whose entire shown text equals this fragment's text
    /// (scoped to the fragment's page-space Y) so deleting a short fragment such
    /// as "$" does not corrupt a longer one such as "$ 200.00" on the same row.
    /// </summary>
    internal void DeleteFromContent()
    {
        if (SourcePage is null || string.IsNullOrEmpty(_text))
            return;

        // The replacer scopes by the Tm-origin (baseline) Y; Position.YIndent is
        // often the rect bottom (a full descent below the baseline — exactly at
        // the scoping tolerance for a 24 pt font), so try the baseline-corrected
        // candidate first and the raw position second, same as the Text setter.
        var targetYs = new List<double?>();
        if (_position is { } pos)
        {
            var baseY = (BaselinePosition ?? pos).YIndent;
            targetYs.Add(baseY);
            if (Math.Abs(pos.YIndent - baseY) > 0.01)
                targetYs.Add(pos.YIndent);
        }
        else
            targetYs.Add(null);

        foreach (var targetY in targetYs)
        {
            var replacer = new TextReplacer { MatchWholeOperator = true, TargetY = targetY };
            // An invisible (Tr 3) fragment is typically the OCR/searchable twin of a
            // visible copy drawn at nearly the same spot (a scanned-invoice text layer).
            // Deleting it must not strip the visible copy, which Y/X scoping alone would
            // hit first — restrict the match to the invisible render mode.
            if (TextState is { RenderingMode: TextRenderingMode.Invisible })
                replacer.RequiredRenderMode = 3;
            replacer.Replace(SourcePage, _text, string.Empty);
            if (replacer.ReplacementCount > 0) break;

            // Fall back to substring replacement for fragments whose text spans only
            // part of an operator (or multiple operators) and so was not removed by
            // the exact whole-operator pass. The rest of the operator's text survives
            // the deletion, so it must keep its exact position: anchor the trailing
            // run at its original absolute Tm instead of letting it slide left into
            // the deleted span.
            var fallback = new TextReplacer { AnchorTrailingOnReplace = true, TargetY = targetY };
            if (TextState is { RenderingMode: TextRenderingMode.Invisible })
                fallback.RequiredRenderMode = 3;
            fallback.Replace(SourcePage, _text, string.Empty);
            if (fallback.ReplacementCount > 0) break;
        }

        _text = string.Empty;
        _segments.Clear();
    }

    private void DeleteReflowSource(Page page, string oldText)
    {
        var deleted = 0;
        // Counted PER SEGMENT, not summed: one call can remove two runs when the segment's
        // text repeats on the line, and a sum then reads "all gone" while other segments
        // matched nothing at all. The caller only needs to know whether ANY segment was
        // left behind, so record the segments that resolved, not the runs removed.
        _unresolvedSegments = 0;
        foreach (var seg in _segments)
        {
            if (string.IsNullOrEmpty(seg.Text)) continue;
            var r = new TextReplacer();
            if (seg.Position is { } sp) r.TargetY = sp.YIndent;
            r.Replace(page, seg.Text, string.Empty);
            if (r.ReplacementCount == 0) _unresolvedSegments++;
            deleted += r.ReplacementCount;
        }
        if (deleted == 0 && !string.IsNullOrEmpty(oldText))
        {
            var r = new TextReplacer();
            if (_position is { } pos) r.TargetY = pos.YIndent;
            r.ReplaceWithCrossOperator(page, oldText, string.Empty);
        }
    }

    /// <summary>Widen every clip rectangle (<c>re</c> followed by <c>W</c>/<c>W*</c>)
    /// that contains the point (x, y) but is too narrow to fit <paramref name="neededWidth"/>
    /// of text starting at x. Used by <see cref="Text"/> under
    /// <see cref="TextEditOptions.ClippingPathsProcessingMode.Expand"/>.</summary>
    private static void ExpandTightClipsAround(Page page, double x, double y, double neededWidth)
    {
        var ops = page.Contents;
        // Materialize first: a plain enumeration yields throw-away parses whose
        // mutations never reach the stream.
        ops.EnsureMaterialized();
        Aspose.Pdf.Operator? prev = null;
        var changed = false;
        foreach (var op in ops)
        {
            if (op is Aspose.Pdf.Operators.Clip or Aspose.Pdf.Operators.EOClip
                && prev is Aspose.Pdf.Operators.Re re
                && re.X <= x + 0.5 && re.X + re.Width >= x - 0.5
                && re.Y <= y + 0.5 && re.Y + re.Height >= y - 0.5
                && re.X + re.Width < x + neededWidth - 0.25)
            {
                re.Width = x + neededWidth + 0.75 - re.X;
                changed = true;
            }
            prev = op;
        }
        if (changed) ops.FlushToPage();
    }

    /// <summary>The move of a fragment's only segment, which stands for the whole run: the
    /// fragment moves by the same displacement (see <see cref="TryMoveSourceRun"/>).</summary>
    internal bool TryMoveSoleSegment(TextSegment segment, Position from, Position to)
    {
        if (_segments.Count != 1 || !ReferenceEquals(_segments[1], segment) || _position is not { } own) return false;
        return TryMoveSourceRun(new Position(own.XIndent + to.XIndent - from.XIndent, own.YIndent + to.YIndent - from.YIndent));
    }

    /// <summary>How far, in points, a run's origin may stand from the fragment's position and still be its run.</summary>
    private const double RunOriginTolerance = 1.0;

    /// <summary>The most a face's descent takes of its size: how far above a fragment's position its baseline may stand.</summary>
    private const double DescentRoomEm = 0.35;

    /// <summary>The size a run that states none is taken to have.</summary>
    private const double DefaultRunSize = 12;

    /// <summary>Whether a move this small leaves the run where it is, in points.</summary>
    private const double PositionMoveTolerance = 1e-6;

    /// <summary>A position given to a fragment read off a page moves its run there, in the
    /// page content: the show operator that draws the run is given a text matrix of its own,
    /// displaced by the move, and the matrix it stood under is set again after it, so the
    /// text round it stays where it was. Returns false - the content untouched - for a
    /// fragment that is not such a run, one that does not move, or one whose run does not
    /// open at a text position of its own (it continues another run's line).</summary>
    private bool TryMoveSourceRun(Position value)
    {
        if (!_readOffPage || SourcePage is not { } page || AttachedSegment is not null || SourceXObjStream is not null) return false;
        if (_position is not { } from || string.IsNullOrEmpty(_text)) return false;
        double dx = value.XIndent - from.XIndent, dy = value.YIndent - from.YIndent;
        if (Math.Abs(dx) < PositionMoveTolerance && Math.Abs(dy) < PositionMoveTolerance) return false;

        var ops = page.Contents;
        ops.EnsureMaterialized();
        var baselineY = (BaselinePosition ?? from).YIndent;
        var descentRoom = (TextState.FontSize > 0 ? TextState.FontSize : DefaultRunSize) * DescentRoomEm;
        var walk = new RunWalk();
        foreach (var op in ops)
        {
            if (!walk.Step(op) || op is not Aspose.Pdf.Operators.TextShowOperator) continue;
            if (op is Aspose.Pdf.Operators.MoveToNextLineShowText or Aspose.Pdf.Operators.SetSpacingMoveToNextLineShowText) continue;
            var (x, y) = walk.Origin();
            // The run's baseline stands at the fragment's position or above it by the face's
            // descent, which a fragment whose text was replaced no longer reports.
            if (Math.Abs(x - from.XIndent) > RunOriginTolerance || y < from.YIndent - RunOriginTolerance
                || y > Math.Max(baselineY, from.YIndent + descentRoom) + RunOriginTolerance) continue;
            if (walk.Displaced(dx, dy) is not { } moved) return false;
            var at = op.Index;
            ops.Insert(at + 1, new Aspose.Pdf.Operators.SetTextMatrix(walk.Tm[0], walk.Tm[1], walk.Tm[2], walk.Tm[3], walk.Tm[4], walk.Tm[5]));
            ops.Insert(at, new Aspose.Pdf.Operators.SetTextMatrix(moved[0], moved[1], moved[2], moved[3], moved[4], moved[5]));
            ops.FlushToPage();
            SetPositionModel(value);
            return true;
        }
        return false;
    }

    /// <summary>The graphics and text matrices of a content stream as its operators are walked,
    /// enough to say where each show operator's run opens on the page.</summary>
    private sealed class RunWalk
    {
        private readonly Stack<double[]> _saved = new();
        private double[] _ctm = [1, 0, 0, 1, 0, 0];
        private double[] _line = [1, 0, 0, 1, 0, 0];
        private double _leading;
        private bool _placed;

        /// <summary>The text matrix the next show operator draws under.</summary>
        public double[] Tm { get; private set; } = [1, 0, 0, 1, 0, 0];

        /// <summary>Take one operator; true when the text position it leaves was stated by a
        /// positioning operator - false after a show, whose advance is not known here.</summary>
        public bool Step(Operator op)
        {
            switch (op)
            {
                case Aspose.Pdf.Operators.GSave: _saved.Push(_ctm); break;
                case Aspose.Pdf.Operators.GRestore: if (_saved.Count > 0) _ctm = _saved.Pop(); break;
                case Aspose.Pdf.Operators.ConcatenateMatrix cm when cm.Matrix is { } m:
                    _ctm = Multiply([m.A, m.B, m.C, m.D, m.E, m.F], _ctm);
                    break;
                case Aspose.Pdf.Operators.BT: SetLine([1, 0, 0, 1, 0, 0]); break;
                case Aspose.Pdf.Operators.SetTextMatrix tm: SetLine([tm.A, tm.B, tm.C, tm.D, tm.E, tm.F]); break;
                case Aspose.Pdf.Operators.MoveTextPosition td: SetLine(Multiply([1, 0, 0, 1, td.X, td.Y], _line)); break;
                case Aspose.Pdf.Operators.MoveTextPositionSetLeading tdl:
                    _leading = -tdl.Y;
                    SetLine(Multiply([1, 0, 0, 1, tdl.X, tdl.Y], _line));
                    break;
                case Aspose.Pdf.Operators.SetTextLeading tl: _leading = tl.Leading; break;
                case Aspose.Pdf.Operators.MoveToNextLine: SetLine(Multiply([1, 0, 0, 1, 0, -_leading], _line)); break;
                case Aspose.Pdf.Operators.TextShowOperator:
                    var placed = _placed;
                    _placed = false;
                    return placed;
            }
            return _placed;
        }

        private void SetLine(double[] matrix)
        {
            _line = matrix;
            Tm = matrix;
            _placed = true;
        }

        /// <summary>Where the run under the current text matrix opens, in page space.</summary>
        public (double X, double Y) Origin() =>
            (Tm[4] * _ctm[0] + Tm[5] * _ctm[2] + _ctm[4], Tm[4] * _ctm[1] + Tm[5] * _ctm[3] + _ctm[5]);

        /// <summary>The current text matrix with its origin moved by a page-space displacement;
        /// null under a graphics matrix that cannot be undone.</summary>
        public double[]? Displaced(double dx, double dy)
        {
            var det = _ctm[0] * _ctm[3] - _ctm[1] * _ctm[2];
            if (Math.Abs(det) < double.Epsilon) return null;
            var u = (dx * _ctm[3] - dy * _ctm[2]) / det;
            var v = (dy * _ctm[0] - dx * _ctm[1]) / det;
            return [Tm[0], Tm[1], Tm[2], Tm[3], Tm[4] + u, Tm[5] + v];
        }

        private static double[] Multiply(double[] m, double[] n) =>
        [
            m[0] * n[0] + m[1] * n[2], m[0] * n[1] + m[1] * n[3],
            m[2] * n[0] + m[3] * n[2], m[2] * n[1] + m[3] * n[3],
            m[4] * n[0] + m[5] * n[2] + n[4], m[4] * n[1] + m[5] * n[3] + n[5],
        ];
    }
}
