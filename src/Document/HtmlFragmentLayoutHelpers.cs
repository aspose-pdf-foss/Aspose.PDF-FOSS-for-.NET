using System.Linq;
using System.Text;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.Forms;
using Aspose.Pdf.IO;
using Aspose.Pdf.IO.Filters;
using Aspose.Pdf.Optimization;
using Aspose.Pdf.Security;
using Aspose.Pdf.Tagged;
using DocumentPrivilege = Aspose.Pdf.Facades.DocumentPrivilege;

namespace Aspose.Pdf;

public sealed partial class Document
{
    /// <summary>The fragment's own top margin is spent once, whichever engine lays the fragment out
    /// (probed: Margin.Top 100 drops the first line 100 pt on every shape - a class-styled paragraph, a
    /// table, inline text - and Margin.Left moves nothing); the flow's y after it is the box's top.</summary>
    private static double SpendFragmentTopMargin(HtmlFragmentLayoutState hl)
    {
        if (hl.html.Margin is { Top: > 0 } mt) hl.flow.AdvanceY(mt.Top);
        return hl.flow.CurrentY;
    }

    /// <summary>The box the fragment reports after Save when its engine reported none: the left content
    /// edge, the bottom it reached, the content width and the height it spent (probed: a block fragment
    /// reports the content width - 415 on the default page - whatever its lines measure); then the
    /// fragment's own bottom margin is spent, once, like the top one.</summary>
    private static void CloseFragmentBox(HtmlFragmentLayoutState hl, double startY)
    {
        var r = hl.html.Rectangle;
        var spent = startY - hl.flow.CurrentY;
        // (a fragment holding a table reports the whole box, not the line a prose piece around the table reported)
        if ((r.Width <= 0 && r.Height <= 0 || Converters.HtmlToPdfConverter.ContainsTable(hl.htmlContent)) && spent > 0)
            hl.html.Rectangle = new System.Drawing.RectangleF((float)hl.marginLeft, (float)hl.flow.CurrentY,
                (float)(hl.page.LayoutFrameWidth - hl.marginLeft - hl.marginRight), (float)spent);
        if (hl.html.Margin is { Bottom: > 0 } mb) hl.flow.AdvanceY(mb.Bottom);
    }

// The framed-block helpers of the HTML fragment layout: opening and closing frame spans.
    // Open every frame that starts inside [from, to) and close every one
    // that ends there. A frame is honoured only when nothing renderable
    // precedes its open tag in its own chunk — the box top is the flow
    // cursor at the chunk boundary, so text before it would sit inside a
    // box that has not begun.
    private static void HtmlFramesOpening(HtmlFragmentLayoutState hl, int from, int to, string chunkText)
    {
        for (var fi = 0; fi < hl.htmlFrames.Count; fi++)
        {
            var f = hl.htmlFrames[fi];
            if (f.Start < from || f.Start >= to) continue;
            var before = hl.htmlContent.Substring(from, f.Start - from);
            if (HtmlFragment.StripHtmlTags(before).Trim().Length > 0) continue;
            _ = chunkText;
            hl.htmlOpenFrames.Add((fi, hl.flow.CurrentSlot, hl.flow.CurrentY));
            // The content starts below the top border and its padding,
            // and clear of the left border.
            hl.flow.AdvanceY(f.BorderWidthPt + f.PadTopPt);
            hl.htmlFrameIndent += f.BorderWidthPt;
        }
    }

    private static void HtmlFramesClosing(HtmlFragmentLayoutState hl, int from, int to)
    {
        for (var oi = hl.htmlOpenFrames.Count - 1; oi >= 0; oi--)
        {
            var open = hl.htmlOpenFrames[oi];
            var f = hl.htmlFrames[open.Index];
            if (f.End <= from || f.End > to) continue;
            // The box's background goes UNDER the content already written inside it, the
            // frame over it (a bordered yellow division fills its box behind its text).
            if (f.BackColor is { } back) hl.flow.QueueBandFill(open.Slot, open.Top, hl.flow.CurrentY, back);
            hl.flow.DrawFrameBox(open.Slot, open.Top, hl.flow.CurrentY,
                f.BorderWidthPt, f.BorderColor);
            hl.htmlFrameIndent -= f.BorderWidthPt;
            hl.htmlOpenFrames.RemoveAt(oi);
        }
        hl.flow.FlushBackgroundFills();
    }
}
