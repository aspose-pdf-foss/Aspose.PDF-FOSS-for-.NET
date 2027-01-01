using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextAbsorber
{
    /// <summary>Show text: the decoded string measured, clipped and appended to the extraction.</summary>
    private void ShowDecodedText(ExtractState xs, PdfString tjStr)
    {
        var mapped = NormalizeDecoded(DecodeString(tjStr.Value, xs.currentToUnicode, xs.currentFontDict, xs.reader), foldNbsp: xs.searchRect is null);
        var drawn = InDrawnOrder(mapped, tjStr.Value, xs.currentToUnicode, xs.currentFontDict, xs.reader, foldNbsp: xs.searchRect is null);
        var fullDecoded = ReadRun(mapped, drawn);
        if (xs.currentFontNonAgl)
            RecordAglError(xs.currentFontName, fullDecoded,
                xs.tmE + (xs.tx - xs.tlmX) * xs.tmAr, xs.tmY + xs.localCmTy);
        // When a search rectangle is active, clip the run to the
        // glyphs whose advance box falls inside it (page space).
        // Sideways text clips along its advance axis (page Y).
        var clipRot = xs.clipRect is not null && xs.tmRotated && xs.currentMetrics is not null;
        var clipping = clipRot || (xs.clipRect is not null && xs.tmD > 0 && xs.currentMetrics is not null);
        var decoded = fullDecoded;
        // A left-clipped run starts, for layout purposes, at its first
        // surviving glyph — the off-page prefix neither indents the line
        // nor widens the gap to the previous run.
        var txClip = xs.tx;
        if (clipping)
        {
            (decoded, var keptStart) = ClipRun(xs, tjStr.Value, xs.currentToUnicode, clipRot);
            if (!double.IsNaN(keptStart)) txClip = keptStart;
            drawn = DrawnOrderMapOf(xs.currentToUnicode) is { } drawnMap
                ? ClipRun(xs, tjStr.Value, drawnMap, clipRot).Text : decoded;
        }
        var measuredWidth = xs.currentMetrics?.MeasureString(tjStr.Value, xs.fontSize);
        var width = ((measuredWidth ?? (xs.fontSize * 0.5 * fullDecoded.Length))
            + SpacingAdvance(xs, tjStr.Value)) * xs.horizScale;
        if (!clipping || decoded.Length > 0)
        {
            EmitDecodedRun(xs, tjStr, decoded, drawn, fullDecoded, width, txClip, clipping);
        }
        // Capture invisible (Tr 3) runs (with their rendered advance) for
        // hOCR-overlay reconstruction.
        if (_collectOcrRuns && xs.textRenderMode == 3 && fullDecoded.Length > 0)
            _ocrRuns.Add((fullDecoded,
                xs.tmOriginX + (xs.tx - xs.tmOriginX) * xs.tmA + xs.localCmTx, xs.tmY, xs.fontSize, width));
        xs.lastRunEndDevX = xs.tmRotated ? xs.tmOriginX + (xs.tx - xs.tmOriginX) * xs.tmA + xs.localCmTx + width * xs.tmA : double.NaN;
        TrackRunExtent(xs, xs.tmE + (xs.tx - xs.tlmX) * xs.tmAr, xs.tmE + (xs.tx + width - xs.tlmX) * xs.tmAr,
            xs.tx + width * (xs.tmRotated ? xs.tmA : 1.0)); // rotated: advance projects through the axis norm
        xs.lastHadMetrics = measuredWidth.HasValue;
        xs.tx += width;
        // Track rendered Y so subsequent '/"/'Tm' can distinguish
        // same-row column repositioning from real line advances.
        MarkRendered(xs, xs.tmY);
    }

    /// <summary>The glyphs of a shown string that fall inside the clip rectangle, read by <paramref name="toUnicode"/>,
    /// and the pen of the first of them (NaN where it is not known).</summary>
    private (string Text, double KeptStart) ClipRun(ExtractState xs, byte[] bytes, Dictionary<int, string>? toUnicode, bool rotated)
    {
        var clip = new StringBuilder();
        var keptStart = double.NaN;
        if (rotated)
            AppendClippedRunRot(xs, clip, bytes, xs.tx);
        else
            (_, keptStart) = AppendClippedRun(clip, bytes, toUnicode, xs.currentFontDict, xs.reader, xs.currentMetrics, xs.fontSize, xs.horizScale, xs.clipRect!, xs.tmOriginX, xs.tmA, xs.localCmTx, xs.cmLa, xs.tx, xs.charSpacing, xs.wordSpacing, xs.blankClip, dropLeadingSpaces: xs.searchRect is not null && !xs.blankClip
                    && (_text.Length == 0 || _text[^1] == '\n'));
        return (clip.ToString(), keptStart);
    }
}
