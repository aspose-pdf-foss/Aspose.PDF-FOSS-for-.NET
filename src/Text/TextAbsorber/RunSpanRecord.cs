using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextAbsorber
{
    /// <summary>Show text: the run's span recorded for the page's row rebuild.</summary>
    private void RecordRunSpan(ExtractState xs, PdfString tjStr, string decoded, string drawn, string fullDecoded, double txClip, bool clipping)
    {
        if (decoded.Length > 0)
        {
            var reversed = !clipping && IsPureRtlRun(decoded);
            var spanScale = xs.horizScale * Math.Abs(xs.tmRotated ? xs.tmA : xs.tmAr);
            _pageRunSpans.Add(new RunSpan(_text.Length, decoded.Length,
                xs.tmRotated ? RotatedRunX(xs)
                          : xs.tmE + (txClip - xs.tlmX) * xs.tmAr,
                (xs.currentMetrics?.MeasureString(tjStr.Value, xs.fontSize)
                 ?? (xs.fontSize * 0.5 * fullDecoded.Length)) * spanScale,
                reversed,
                clipping ? null : BuildCharXs(tjStr.Value, xs.currentMetrics, xs.fontSize,
                    spanScale, decoded.Length, xs.charSpacing, xs.wordSpacing),
                Drawn: DrawnBeside(decoded, drawn, reversed)));
        }
    }

    /// <summary>The drawing-order text a run's span carries: none for a run the extraction turned round (its text
    /// turned back is the drawing order) or for one whose text is the same in both orders.</summary>
    private static string? DrawnBeside(string text, string drawn, bool reversed) =>
        reversed || drawn == text || drawn.Length != text.Length ? null : drawn;

    /// <summary>A show inside a span that states its text: the span's place in the row, from its first glyph's
    /// start to the furthest end of its glyphs, for the RTL row rebuild - a row rebuilt from the other runs
    /// alone lost the stated text.</summary>
    private void RecordStatedSpan(ExtractState xs, int offset, double startTx, double advance)
    {
        var length = _text.Length - offset;
        var x = xs.tmRotated ? RotatedRunX(xs) : xs.tmE + (startTx - xs.tlmX) * xs.tmAr;
        var width = Math.Abs(advance * (xs.tmRotated ? xs.tmA : xs.tmAr));
        if (length > 0)
        {
            var text = _text.ToString(offset, length);
            // (a stated tab or space places no letter: the row keeps the spaces its gap was given)
            if (string.IsNullOrWhiteSpace(text)) return;
            var reversed = IsPureRtlRun(text);
            _pageRunSpans.Add(new RunSpan(offset, length, x, width, reversed, null,
                Drawn: DrawnBeside(text, BidiReorderer.ToVisualIfRtl(text), reversed), Stated: true));
        }
        else if (_pageRunSpans.Count > 0 && _pageRunSpans[^1] is { Stated: true } span && span.Offset + span.Len == offset)
        {
            var start = Math.Min(span.X, x);
            _pageRunSpans[^1] = span with { X = start, Width = Math.Max(span.X + span.Width, x + width) - start };
        }
    }

    /// <summary>Show text: the run's page-space X captured and the line's grid origin tracked.</summary>
    private double TrackRunLineStart(ExtractState xs, double txClip)
    {
        // In Pure mode, capture the current run's page-space X and keep the
        // per-line grid origin up to date before computing spacing.
        double runPageX = 0;
        if (_pageCellWidth > 0)
        {
            // Upright: composed device X (identical to the raw
            // expression under an identity CTM/Tm, correct under
            // scaled ones). Rotated keeps its projection frame on a
            // rotated-dominant page; a minority rotated run on an
            // upright page grids at its DEVICE x — the horizontal
            // position of its vertical baseline.
            if (xs.tmRotated)
                runPageX = _pageRotDominant
                    ? xs.tmOriginX + (xs.tx - xs.tmOriginX) * xs.tmA + xs.localCmTx
                    : xs.tmE;
            else runPageX = xs.tmE + (txClip - xs.tlmX) * xs.tmAr;
            // An upside-down line (negative advance) reads from its RIGHT edge: its start
            // is tracked mirrored, so the leftmost-run rule finds the reading-order start
            // and the negative-origin rule gives it no leading grid column (the reference
            // extracts a 180-degree stamp's rows with no indent).
            if (!xs.tmRotated && xs.tmAr < 0) runPageX = -runPageX;
            TrackLineStart(runPageX);
        }
        return runPageX;
    }
}
