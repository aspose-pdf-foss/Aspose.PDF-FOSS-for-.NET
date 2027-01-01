using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The ellipsis span closes: its text, measured in its block's face and size, keeps the longest start that
    /// fits its width with the ellipsis after it. A span that held another span, or text a run already marks, keeps its
    /// text whole (the runs count characters of it).</summary>
    private static void CloseEllipsisSpan(ParseBlocksState pb)
    {
        if (pb.ellipsisSpans.Count == 0 || pb.ellipsisSpans.Peek().depth != pb.spanDepth) return;
        var (_, start, widthPt, spansBefore) = pb.ellipsisSpans.Pop();
        if (pb.spansOpened != spansBefore || start >= pb.currentText.Length || RunsReachPast(pb, start)) return;
        var host = pb.styleStack.Peek();
        var size = pb.openSizeRuns.Count > 0 && pb.openSizeRuns.Peek().depth == pb.spanDepth ? pb.openSizeRuns.Peek().pt : host.FontSize;
        var face = string.IsNullOrEmpty(host.FontFamily) ? "Times New Roman"
            : IsDrawableFace(host.FontFamily) ? host.FontFamily : ResolvableFamily(host.FontFamilyStack) ?? host.FontFamily;
        if (host.FontRes == "F2") face += " Bold";
        var text = pb.currentText.ToString(start, pb.currentText.Length - start);
        if (size <= 0 || MeasureFaceText(face, text, size) <= widthPt) return;
        const string Ellipsis = "\u2026";
        var keep = 0;
        for (int lo = 0, hi = text.Length; lo <= hi;)
        {
            var mid = (lo + hi) / 2;
            if (MeasureFaceText(face, text[..mid] + Ellipsis, size) <= widthPt) { keep = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        pb.currentText.Length = start;
        pb.currentText.Append(text[..keep]).Append(Ellipsis);
    }

    /// <summary>A run some element already recorded ends past the text position (its characters would move).</summary>
    private static bool RunsReachPast(ParseBlocksState pb, int at)
        => pb.rawAnchors.Any(r => r.end > at) || pb.isolateRanges.Any(r => r.End > at) || pb.rawBolds.Any(r => r.end > at)
            || pb.rawUnders.Any(r => r.end > at) || pb.rawStrikes.Any(r => r.end > at) || pb.rawItalics.Any(r => r.end > at)
            || pb.rawColorRuns.Any(r => r.end > at) || pb.rawUnderColors.Any(r => r.end > at) || pb.rawSizeRuns.Any(r => r.end > at)
            || pb.rawRiseRuns.Any(r => r.end > at)
            || pb.rawFamilyRuns.Any(r => r.end > at) || pb.rawDecorRuns.Any(r => r.end > at);

    /// <summary>A closing span gives back the typography, background and emphasis run it opened.</summary>
    private static void CloseSpanTypography(ParseBlocksState pb)
    {
        CloseEllipsisSpan(pb);
        // A sized span's close hands the replaced size to the next flush: the
        // span's own line keeps its size, the lines after it return to the base.
        RestoreEmptyWordMailSpan(pb);
        if (pb.uaSpanSizeSaves.Count > 0 && pb.uaSpanSizeSaves.Peek().Depth == pb.spanDepth)
            pb.uaSpanSizeRestorePt = pb.uaSpanSizeSaves.Pop().Fs;
        CloseSpanEmphasisRuns(pb);
        if (pb.isolateSpanOpen.Count > 0 && pb.isolateSpanOpen.Peek().Depth == pb.spanDepth)
            pb.isolateRanges.Add((pb.isolateSpanOpen.Pop().Start, pb.currentText.Length));
        if (pb.blockSpanDepths.Count > 0 && pb.blockSpanDepths.Peek() == pb.spanDepth)
        {
            pb.blockSpanDepths.Pop();
            if (pb.floatRightSpanDepths.Count > 0 && pb.floatRightSpanDepths.Peek() == pb.spanDepth)
            {
                pb.floatRightSpanDepths.Pop();
                pb.floatRightFlush = true;
            }
            Flush(pb, pb.controlBoxes, pb.uaBlockRhythm, pb.articleRhythm, pb.spanPtTypography, pb.styleStack.Peek());
            pb.floatRightFlush = false;
            RestoreContextBlockSpanStyle(pb);
        }
        // The ledger's absolute column closes: its text flushes as its
        // own block at the column x. position:absolute anchors at the
        // page margin box — one UA body margin OUTSIDE the flow's
        // content origin (probed: label 96 + margin-left, value
        // 90 + left, on one line).
        if (pb.absSpanLeftPt >= 0)
        {
            var lgTop = pb.styleStack.Peek();
            var lgSavLi = lgTop.LeftIndent;
            var lgSavTi = lgTop.TextInsetPt;
            var lgBefore = pb.blocks.Count;
            lgTop.LeftIndent = Math.Max(0, pb.absSpanLeftPt - UaBodyMarginPt);
            lgTop.TextInsetPt = 0;
            Flush(pb, pb.controlBoxes, pb.uaBlockRhythm, pb.articleRhythm, pb.spanPtTypography, lgTop);
            lgTop.LeftIndent = lgSavLi;
            lgTop.TextInsetPt = lgSavTi;
            // An EMPTY column emitted nothing — the label must advance
            // the row itself, or the next row overprints it.
            if (pb.blocks.Count == lgBefore && pb.absSpanLabelIdx >= 0
                && pb.absSpanLabelIdx < pb.blocks.Count)
                pb.blocks[pb.absSpanLabelIdx].NoAdvanceY = false;
            pb.absSpanLeftPt = -1;
            pb.absSpanLabelIdx = -1;
        }
        // The title column closes: its text is its own run that gives the
        // row back — the value that follows seats at the column's edge.
        if (pb.titleColSpanDepth == pb.spanDepth && (pb.openTitleColW > 0 || pb.openTitleColFrac > 0))
        {
            // (a field label ends in its `:after` suffix)
            if (pb.fieldLabelOpen && pb.cv?.profile.fieldLabelSuffix is { Length: > 0 } labelSuffix)
                pb.currentText.Append(labelSuffix);
            Flush(pb, pb.controlBoxes, pb.uaBlockRhythm, pb.articleRhythm, pb.spanPtTypography, pb.styleStack.Peek());
            if (pb.blocks.Count > 0 && !pb.blocks[^1].IsHardBreak
                && pb.blocks[^1].Text.Length > 0)
            {
                pb.blocks[^1].NoAdvanceY = true;
                pb.pendingColIndent = pb.openTitleColW;
                pb.pendingColIndentFrac = pb.openTitleColFrac;
                if (pb.fieldLabelOpen)
                {
                    pb.blocks[^1].FieldLabel = true;
                    pb.blocks[^1].FieldColumnFrac = pb.openTitleColFrac;
                    pb.blocks[^1].FontRes = "F2";
                }
            }
            pb.openTitleColW = 0;
            pb.openTitleColFrac = 0;
            pb.titleColSpanDepth = -1;
            pb.fieldLabelOpen = false;
        }
        // Close this span's colour run and restore the frame's ink.
        while (pb.openDecorRuns.Count > 0 && pb.openDecorRuns.Peek().depth == pb.spanDepth)
        {
            var (_, drs, drk, drc) = pb.openDecorRuns.Pop();
            if (pb.currentText.Length > drs)
                pb.rawDecorRuns.Add((drs, pb.currentText.Length, drk, drc));
        }
        if (pb.openColorRuns.Count > 0 && pb.openColorRuns.Peek().depth == pb.spanDepth)
        {
            var (_, crs, crc, crPrev) = pb.openColorRuns.Pop();
            if (pb.currentText.Length > crs)
                pb.rawColorRuns.Add((crs, pb.currentText.Length, crc));
            pb.styleStack.Peek().ForeColor = crPrev;
        }
        if (pb.openSizeRuns.Count > 0 && pb.openSizeRuns.Peek().depth == pb.spanDepth)
        {
            var (_, szs, szPt) = pb.openSizeRuns.Pop();
            if (pb.currentText.Length > szs)
                pb.rawSizeRuns.Add((szs, pb.currentText.Length, szPt));
        }
        if (pb.openFamilyRuns.Count > 0 && pb.openFamilyRuns.Peek().depth == pb.spanDepth)
        {
            var (_, fms, fmFam) = pb.openFamilyRuns.Pop();
            if (pb.currentText.Length > fms)
                pb.rawFamilyRuns.Add((fms, pb.currentText.Length, fmFam));
        }
        if (pb.spanDepth > 0) pb.spanDepth--;
    }
}
