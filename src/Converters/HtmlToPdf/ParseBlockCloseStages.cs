using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The background span the closing block opened is closed and its box drawn.</summary>
    private static void CloseBackgroundSpanBox(ParseBlocksState pb)
    {
        if (pb.bgSpans.Count > 0 && pb.bgSpans.Peek().depth > pb.styleStack.Count)
        {
            var (bgIdx, bgFill, bgW, bgFrac, bgPadT, bgPadB, bgPadL, _) = pb.bgSpans.Pop();
            // "Its own line" means a line carrying THIS fill, not merely any fill: a child
            // with a background of its own paints that child, and says nothing about whether
            // the container ever painted. Compared by component - two Color instances of the
            // same ink are not the same object.
            var ownLine = false;
            for (var bi = bgIdx; bi < pb.blocks.Count && !ownLine; bi++)
                ownLine = pb.blocks[bi].Text.Length > 0
                    && pb.blocks[bi].BackgroundColor is { } bgSeen
                    && bgSeen.R == bgFill.R && bgSeen.G == bgFill.G && bgSeen.B == bgFill.B;
            if (!ownLine && pb.blocks.Count > bgIdx)
            {
                // (the styled flow's filled container is its own box: see LayoutBackgroundSpanMarker)
                // (...one that states a percent width or its paddings by longhands keeps the span law)
                var ownBox = pb.popped.UaPadBox && bgFrac <= 0 && bgPadT <= 0 && bgPadB <= 0 && bgPadL <= 0;
                pb.blocks.Insert(bgIdx, ownBox ? UaContainerBoxMarker(pb.popped, bgFill) : new Block
                {
                    Text = "", IsHardBreak = true, BgSpan = 1,
                    BackgroundColor = bgFill, BgBoxWidthPt = bgW, BgSpanWidthFrac = bgFrac,
                    BgPadTopPt = bgPadT, BgPadBottomPt = bgPadB, BgPadLeftPt = bgPadL,
                });
                // (the box's bottom margin stands under its fill: the close spends it - Chrome: a filled section's
                //  `margin-bottom: 20px` is white between it and the next one)
                pb.blocks.Add(new Block { Text = "", IsHardBreak = true, BgSpan = -1, MarginBottom = ownBox ? Math.Max(0, pb.popped.MarginBottom) : 0 });
            }
        }
    }

    /// <summary>The framed element of the styled flow closes: one block of its own text keeps the frame it carries;
    /// anything more - child blocks, or its text broken over blocks - is one box round all of them (Chrome: a framed
    /// section round its heading and paragraph, a framed div round two lines a break divides), its blocks set in by the
    /// frame and its own blocks drawing none. A frame of some sides only is always the box's.</summary>
    private static void CloseFrameSpanBox(ParseBlocksState pb)
    {
        if (pb.frameSpans.Count == 0 || pb.frameSpans.Peek().depth <= pb.styleStack.Count) return;
        var (idx, _, id) = pb.frameSpans.Pop();
        var own = pb.popped;
        if (pb.blocks.Count <= idx) return;
        if (own.FrameSides is null && pb.blocks.Count - idx == 1 && pb.blocks[idx].FrameSpanId == id) return;
        var widths = own.FrameSides ?? new[] { own.BorderWidth, own.BorderWidth, own.BorderWidth, own.BorderWidth };
        var colors = own.FrameSideColors ?? new[] { own.BorderColor, own.BorderColor, own.BorderColor, own.BorderColor };
        for (var bi = idx; bi < pb.blocks.Count; bi++)
        {
            var b = pb.blocks[bi];
            b.LeftIndent += widths[3];
            b.RightInsetPt += widths[1];
            if (b.FrameSpanId != id) continue;
            b.BorderColor = null;
            b.BorderWidth = 0;
        }
        // (the element's own top margin rides its first block of text: it stands outside the frame, so the open marker
        //  spends it - a child's margin stays inside, where the frame keeps it from collapsing through)
        // (a box whose first block is a child's has its own top margin still on its style - Chrome: an invoice sheet's
        //  `margin: 20px 0 50px` stands 20px under the title and 50px over the next sheet)
        var marginTop = own.MarginTopAuthored ? Math.Max(0, own.MarginTop) : 0.0;
        for (var bi = idx; bi < pb.blocks.Count; bi++)
        {
            if (pb.blocks[bi].HeightFloorStart) continue;
            if (pb.blocks[bi].FrameSpanId == id) { marginTop = pb.blocks[bi].MarginTop; pb.blocks[bi].MarginTop = 0; }
            break;
        }
        pb.blocks.Insert(idx, new Block
        {
            Text = "", IsHardBreak = true, FrameSpan = 1, FrameSides = widths, FrameSideColors = colors, MarginTop = marginTop,
            LeftIndent = own.LeftIndent - own.BgPadLeftPt, RightInsetPt = own.RightInsetPt - own.BgPadRightPt,
            BgBoxWidthPt = own.WidthOwn ? own.WidthPx * PxPt + own.BgPadLeftPt + own.BgPadRightPt + widths[1] + widths[3] : 0,
        });
        // (a filled framed box's bottom margin stands outside its frame: the fill's close hands it to the frame's)
        var closeMarginBottom = 0.0;
        if (pb.blocks[^1] is { BgSpan: -1, MarginBottom: > 0 } fillClose)
            (closeMarginBottom, fillClose.MarginBottom) = (fillClose.MarginBottom, 0);
        pb.blocks.Add(new Block { Text = "", IsHardBreak = true, FrameSpan = -1, FrameSides = widths, FrameSideColors = colors, MarginBottom = closeMarginBottom });
    }

    /// <summary>The marker that opens a filled container's box on the styled flow: the box starts at the padding's
    /// left edge and is the stated width plus the side paddings wide - or, with no width stated, ends at the
    /// container's right inset.</summary>
    private static Block UaContainerBoxMarker(BlockStyle own, Color fill) => new Block
    {
        Text = "", IsHardBreak = true, BgSpan = 1, BackgroundColor = fill, UaPadBox = true,
        LeftIndent = own.LeftIndent - own.BgPadLeftPt, RightInsetPt = own.RightInsetPt - own.BgPadRightPt,
        BgBoxWidthPt = own.WidthOwn ? own.WidthPx * PxPt + own.BgPadLeftPt + own.BgPadRightPt : 0,
    };

    /// <summary>A banded div's background closes over the lines it wrapped, or over its own padding when it flushed none.</summary>
    private static void CloseDivBandBackground(ParseBlocksState pb, string tag)
    {
        if (pb.divBandBg && tag.Equals("div", StringComparison.OrdinalIgnoreCase)
            && pb.emptyDivDepthMark == pb.styleStack.Count + 1
            && pb.blocks.Count == pb.emptyDivBlocksAt
            && pb.currentText.Length == pb.emptyDivTextAt
            && pb.css is not null && pb.css.TryGetValue("div", out var edR)
            && edR.TryGetValue("padding", out var edP)
            && TryParseLength(edP) is { } edPt && edPt > 0)
        {
            pb.blocks.Add(new Block
            {
                Text = "", IsHardBreak = true,
                FontSize = pb.popped.FontSize,
                ExplicitHeight = 2 * edPt,
            });
            pb.emptyDivDepthMark = -1;
        }
        // A CHILDLESS element that closes empty spends its own
        // padding-top longhand as real box space (probed, bench d1). A
        // wrapper whose subtree emitted anything skips this — its pad
        // either went with its direct text under the dialect's own rules
        // or is dropped, which is the expected behaviour for a padded
        // container (a print-grid sheet).
        else if (pb.popped.OwnPadTopPt > 0 && pb.popped.BlocksAtOpen >= 0
            && pb.blocks.Count == pb.popped.BlocksAtOpen)
        {
            pb.blocks.Add(new Block
            {
                Text = "", IsHardBreak = true,
                FontSize = pb.popped.FontSize,
                FontRes = pb.popped.FontRes,
                LeftIndent = pb.popped.LeftIndent,
                ExplicitHeight = pb.popped.OwnPadTopPt,
            });
        }
    }
}
