using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Text;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>A line with no room left under the flow cursor opens the next page and re-seats on it; inside a float column it is clipped instead, and the caller stops. False means the caller writes no line.</summary>
    /// <summary>The line box, in ems, a page's first line drops by under a zero top margin before its baseline.</summary>
    private const double ZeroTopMarginLineBoxEm = 1.15;

    private static bool SeatLineOnPage(BlockTextState bt, double needRoom)
    {
        if (bt.flow.columns is { } run && NextColumn(bt, run, needRoom)) return true;
        if (bt.flow.y - needRoom < bt.marginBottom)
        {
            // Inside a float column the overflow is clipped, not paginated.
            if (bt.profile.floatBandDoc && bt.bandStack.Count > 0) { bt.flow.bandColClipped = true; return false; }
            bt.flow.page = bt.doc.Pages.Add(bt.pageWidth, bt.pageHeight);
            EnsureFonts(bt.flow.page, bt.docFontDict);
            bt.flow.y = FreshPageTopY(bt.profile, bt.pageHeight, bt.marginTop); bt.flow.pendingTopDrop = bt.profile.hasZeroTopMargin;
            // UA flow: a block pushed to a fresh page re-applies its margin-top at
            // the new page top (a continuation page's first paragraph baseline
            // = topMargin + p-gap + ascent, not topMargin + ascent).
            if (bt.uaFlow && bt.metrics.firstLineOfBlock) bt.flow.y -= bt.block.MarginTop;
            // (...and its top padding, which is the box's and goes over with it - Chrome: an invoice line's italic
            //  heading opens a continuation page 15px under the page box, as it opens one mid-page)
            if (bt.uaFlow && bt.metrics.firstLineOfBlock && bt.block.PadTop > 0) bt.flow.y -= bt.block.PadTop;
            // The sheet-typography flow's continuation line hangs its box from the content top.
            if (bt.profile.sheetBoxFlow && bt.block.FontFamily is { Length: > 0 } contFace
                && WinMetricsFor(contFace) is not null && bt.metrics.blockFontSize > 0)
                bt.flow.y -= LineBoxAbove(contFace, bt.metrics.blockFontSize, bt.metrics.lineHeight);
            // A zero top margin: this line is the fresh page's first and drops by its line box now, as a block
            // opening a page does, or its baseline would stand on the page edge with its glyphs above it.
            else if (bt.flow.pendingTopDrop && !bt.profile.metricFlow)
                bt.flow.y -= bt.metrics.blockFontSize * ZeroTopMarginLineBoxEm;
            bt.flow.pendingTopDrop = false;
            bt.flow.columns?.OpenPage(bt.flow.page, bt.flow.y);
        }
        return true;
    }
}
