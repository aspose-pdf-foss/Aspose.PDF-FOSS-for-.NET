using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextReplacer
{
    /// <summary>Cross-operator replace: one match rewritten in place.</summary>
    private bool ReplaceNextMatch(CrossReplaceState cx)
    {
        if (ReplaceFirstOnly && cx.replaced) return false;

        var rm = new ReplaceMatchState();
        rm.msIdx = cx.searchIdx;
        rm.meIdx = cx.searchIdx + cx.searchLen - 1;
        while (rm.msIdx < rm.meIdx && rm.msIdx < cx.charToOp.Count && cx.charToOp[rm.msIdx] < 0) rm.msIdx++;
        while (rm.meIdx > rm.msIdx && rm.meIdx < cx.charToOp.Count && cx.charToOp[rm.meIdx] < 0) rm.meIdx--;
        rm.firstOp = rm.msIdx < cx.charToOp.Count ? cx.charToOp[rm.msIdx] : -1;
        rm.lastOp = rm.meIdx < cx.charToOp.Count ? cx.charToOp[rm.meIdx] : -1;

        rm.inTarget = rm.firstOp < 0 ||
            (IsAtTargetY(cx.textOps[rm.firstOp].TmTx, cx.textOps[rm.firstOp].TmTy,
                         cx.textOps[rm.firstOp].CtmB, cx.textOps[rm.firstOp].CtmD, cx.textOps[rm.firstOp].CtmTy)
             && IsAtTargetX(cx.textOps[rm.firstOp].TmTx, cx.textOps[rm.firstOp].TmTy,
                            cx.textOps[rm.firstOp].CtmA, cx.textOps[rm.firstOp].CtmC, cx.textOps[rm.firstOp].CtmTx));

        if (rm.inTarget && rm.firstOp >= 0 && OnTargetBaseline && TargetLine is { Offset: { } offset })
            rm.inTarget = Math.Abs(BaselineOffset(cx.textOps[rm.firstOp]) - offset) <= SameBaselineTolerance;

        // Of the places on the line that read the same, the one that starts where the text asked for does.
        if (rm.inTarget && rm.firstOp >= 0 && OccurrenceX is { } startX)
        {
            var first = cx.textOps[rm.firstOp];
            var lead = LeadBytes(cx, first, rm.msIdx - first.CharStart);
            var along = ShownAdvance(first.Bytes[..lead], first.FontDict, first.FontSize, first.Tc, first.Tw, cx.reader)
                ?? Adv(cx, first, first.Bytes[..lead], own: false);
            if (first.KernAt is { } kerns) along -= kerns.Where(k => k.byteIndex <= lead).Sum(k => k.amount) / 1000.0 * first.FontSize;
            var (x, y) = (first.TmTx + along * first.TmA, first.TmTy + along * first.TmB);
            rm.inTarget = Math.Abs(first.CtmA * x + first.CtmC * y + first.CtmTx - startX) <= TargetXTolerance;
        }

        // Matches inside ONE operator belong to the per-op pass; cross-op only adds
        // value for spans covering multiple operators.
        if (rm.inTarget && rm.firstOp >= 0 && rm.lastOp >= 0 && rm.firstOp != rm.lastOp)
        {
            RewriteMatchedOps(cx, rm);
        }

        // Advance past the matched span (skipped single-op matches still advance
        // to avoid an infinite loop on regex zero-width corner cases).
        (cx.searchIdx, cx.searchLen) = NextMatch(cx, cx.searchIdx + Math.Max(cx.searchLen, 1));
        return true;
    }
}
