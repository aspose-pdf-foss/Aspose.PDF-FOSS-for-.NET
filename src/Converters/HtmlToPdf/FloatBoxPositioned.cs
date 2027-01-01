using System;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

// THE POSITIONED DOCUMENT: the column claim's formatter also lays out a page whose text stands in
// boxes placed by their offsets - `position: absolute` or `fixed` with a `top` or a `bottom` - such as
// a page export's line boxes on their page background, a print form's head and detail blocks seated in
// millimetres, or a certificate's page boxes - or a block moved down or up off its place by `position:
// relative`. (A box offset only across keeps its place down the flow, which the flow already seats - a
// column of values set `left: 400px` beside its labels.) No flow seats a box by its offsets (the plain one stacks such
// boxes where they stand in the markup), so the claim takes the document whichever flow or calibrated
// dialect it would otherwise ride; the formatter places each out-of-flow box against the padding box
// of its nearest positioned ancestor (FbPlaceOutOfFlow) and moves a relative block after its place in
// the flow is taken (FbApplyRelativeOffset). Under this claim the formatter also paints positioned
// boxes over the flow (FbPaintStack), breaks sheets where a block asks (FbForcedBreak) and draws
// installed families in their own programs (FloatBoxSystemFaces.cs).
internal static partial class HtmlToPdfConverter
{
    private static readonly Regex FbPositionedTriggerRx = new(@"position\s*:\s*(?:absolute|fixed|relative)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexLimits.Timeout);

    // (a box offset only across keeps its place down the flow - the flow already seats it there)
    private static readonly string[] FbOffsetProps = { "top", "bottom" };

    // The physical units of CSS, at its 96 px to the inch: a print form seats its blocks in millimetres.
    private const double FbPxPerInch = 96.0;
    private const double FbPicasPerInch = 6.0;
    private const double FbCmPerInch = 2.54;
    private const double FbMmPerInch = 25.4;
    private const double FbQuartersPerInch = 101.6;

    /// <summary>Whether the markup or its sheet takes any box out of the flow at all (the cheap test
    /// ahead of the cascade's).</summary>
    private static bool FbMayPosition(string html) => SafeRegex.IsMatch(FbPositionedTriggerRx, html);

    /// <summary>Whether a box placed by its offsets holds text: an absolutely or fixed positioned
    /// element that declares an offset and is displayed, with text inside it.</summary>
    private static bool FbHasPositionedBox(FbState fb, HtmlNode node)
    {
        foreach (var c in node.Children)
        {
            if (c.Tag.Length == 0 || FbDisplayOf(fb, c) == "none") continue;
            if (FbPlacedByOffsets(fb, c) && FbHoldsText(c)) return true;
            if (FbPaintedShape(fb, c)) return true;
            if (FbHasPositionedBox(fb, c)) return true;
        }
        return false;
    }

    /// <summary>Is the element positioned (out of the flow, or a block relatively moved off its place)
    /// with a vertical offset (top or bottom) that is a length - non-zero for a relative block?</summary>
    private static bool FbPlacedByOffsets(FbState fb, HtmlNode el)
    {
        var position = (FbDecl(fb, el, "position") ?? "").Trim().ToLowerInvariant();
        if (position is not ("absolute" or "fixed" or "relative")) return false;
        // (a relatively nudged inline - a superscript's lift - is the flow's own business, not a placed box)
        if (position == "relative" && !FbLaysOutAsBlock(fb, el)) return false;
        foreach (var prop in FbOffsetProps)
        {
            var v = (FbDecl(fb, el, prop) ?? "").Trim();
            if (v.Length == 0 || v.Equals("auto", StringComparison.OrdinalIgnoreCase)) continue;
            // (a relative box moved by nothing stays where it stands - the common `top: 0` reset)
            if (position == "relative" && FbSizePt(v, 0, FbDefaultFontPx, allowNegative: true) is null or 0) continue;
            return true;
        }
        return false;
    }

    /// <summary>Is the element an item of a flex container the column claim lays out (a block box,
    /// whatever its own display says)?</summary>
    private static bool FbIsFlexItem(FbState fb, HtmlNode el)
        => fb.columns && el.Parent is { Tag.Length: > 0 } parent && (FbDecl(fb, parent, "display") ?? "").Trim().ToLowerInvariant() is "flex" or "inline-flex";

    /// <summary>Does the element lay out as a block-level box (its display, else its tag)?</summary>
    private static bool FbLaysOutAsBlock(FbState fb, HtmlNode el)
    {
        var display = FbDisplayOf(fb, el);
        if (display is "block" or "table" or "flex" or "grid" or "list-item") return true;
        if (display is "inline" or "inline-block" or "inline-flex" or "inline-table") return false;
        return FbIsBlockTag(el.Tag);
    }

    /// <summary>A relatively positioned block moves by its offsets after its place in the flow is
    /// taken: left (else minus right) and top (else minus bottom), a vertical percentage of the
    /// container's declared height (<paramref name="cbH"/>, 0 when it has none); a translation its
    /// transform adds moves it on (a vertical centring: `top: 50%; transform: translateY(-50%)`). The
    /// flow around it stays. The column claim moves a flex item so as well (<paramref name="flexItem"/>):
    /// a label of a leader row lowered onto its dotted line.</summary>
    private static void FbApplyRelativeOffset(FbState fb, FbBox box, HtmlNode el, double cbW, double cbH, bool flexItem = false)
    {
        if (!(fb.positionedClaim || (flexItem && fb.columns)) || !(FbDecl(fb, el, "position") ?? "").Trim().Equals("relative", StringComparison.OrdinalIgnoreCase)) return;
        var px = box.St.Px;
        var dx = FbOffsetPt(fb, el, "left", cbW, px) ?? -(FbOffsetPt(fb, el, "right", cbW, px) ?? 0);
        var dy = FbOffsetPt(fb, el, "top", cbH, px) ?? -(FbOffsetPt(fb, el, "bottom", cbH, px) ?? 0);
        if (FbDecl(fb, el, "transform") is { } t && FbAxisAlignedTransform(t, px, box.W, box.H) is var (sx, sy, tx, ty)
            && Math.Abs(sx - 1) < FbEpsilon && Math.Abs(sy - 1) < FbEpsilon)
        {
            dx += tx;
            dy += ty;
        }
        if (Math.Abs(dx) > FbEpsilon || Math.Abs(dy) > FbEpsilon) FbShift(box, dx, dy);
    }

    /// <summary>Does the column claim (the positioned one with it) break the sheet before / after this
    /// block: `page-break-*: always` (or left / right / page), `break-*: page` (or left / right)? A page
    /// export puts every source page on its own sheets this way, inside its absolutely positioned page
    /// container too, and a report each of its sections.</summary>
    private static bool FbForcedBreak(FbState fb, HtmlNode el, string side)
    {
        if (!fb.columns) return false;
        var legacy = (FbDecl(fb, el, "page-break-" + side) ?? "").Trim().ToLowerInvariant();
        var modern = (FbDecl(fb, el, "break-" + side) ?? "").Trim().ToLowerInvariant();
        return legacy is "always" or "left" or "right" or "page" || modern is "page" or "left" or "right";
    }

    /// <summary>Is the block the document's first content: nothing but white space, and elements that draw
    /// nothing, stands before it or before any element it is in? A break asked for before such a block opens no
    /// sheet - the margins above it may have moved the cursor, but a browser prints no empty sheet ahead of it.</summary>
    private static bool FbLeadsTheDocument(HtmlNode el)
    {
        for (var node = el; node.Parent is { } parent; node = parent)
            foreach (var sibling in parent.Children)
            {
                if (ReferenceEquals(sibling, node)) break;
                if (sibling.Tag.Length == 0 ? !string.IsNullOrWhiteSpace(sibling.Text) : !FbDrawsNothing(sibling.Tag)) return false;
            }
        return true;
    }

    /// <summary>An element of the document's head, or a script: it puts nothing on a sheet.</summary>
    private static bool FbDrawsNothing(string tag) =>
        tag is "head" or "title" or "meta" or "link" or "style" or "script" or "base" or "noscript";

    /// <summary>Does the column claim keep this block on one sheet: `page-break-inside: avoid`,
    /// `break-inside: avoid` (or avoid-page)? A block no taller than a sheet then moves whole.</summary>
    private static bool FbAvoidsBreakInside(FbState fb, HtmlNode el)
    {
        if (!fb.columns) return false;
        var legacy = (FbDecl(fb, el, "page-break-inside") ?? "").Trim().ToLowerInvariant();
        var modern = (FbDecl(fb, el, "break-inside") ?? "").Trim().ToLowerInvariant();
        return legacy == "avoid" || modern is "avoid" or "avoid-page";
    }

    /// <summary>Move the cursor to the next sheet's band top (none when it already stands at one); the
    /// margin pending across the break is truncated.</summary>
    private static void FbBreakToNextSheet(FbState fb, ref double cursor, FbFlow flow)
    {
        var page = FbPageOf(fb, cursor - FbEpsilon).page;
        var sheetBandTop = page == 0 ? fb.bandTop : FbSheetBandBottom(fb, page - 1);
        if (cursor <= sheetBandTop + FbEpsilon) return;
        cursor = FbSheetBandBottom(fb, page);
        flow.PendingMb = 0;
        flow.Collapsed = 0;
    }

    /// <summary>An out-of-flow box placed before its containing block's height was known: its parent
    /// box, element and style, and the containing width and static top it was placed with.</summary>
    private sealed record FbPendingPlacement(FbBox Parent, HtmlNode El, FbStyle St, double Cx, double Cw, double StaticTop);

    /// <summary>Does the out-of-flow element need its containing block's height: a percentage height,
    /// a percentage top, or a bottom offset with no top?</summary>
    private static bool FbNeedsContainingHeight(FbState fb, HtmlNode el, double? top)
    {
        if ((FbDecl(fb, el, "height") ?? "").Trim().EndsWith('%') || (FbDecl(fb, el, "top") ?? "").Trim().EndsWith('%')) return true;
        var bottom = (FbDecl(fb, el, "bottom") ?? "").Trim();
        return top is null && bottom.Length > 0 && !bottom.Equals("auto", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Once a containing block's height is known, place again the out-of-flow boxes that
    /// needed it (a column line `height: 100%` of a chart body as tall as its rows), each in its first
    /// place among its parent's boxes.</summary>
    private static void FbSettlePendingPlacements(FbState fb, FbBox cb)
    {
        if (cb.Pending is not { } pending || cb.H <= 0) return;
        cb.Pending = null;
        fb.positioned.Push(cb);
        try
        {
            foreach (var pp in pending)
            {
                var at = pp.Parent.Kids.FindIndex(k => ReferenceEquals(k.Node, pp.El));
                if (at < 0) continue;
                var p = FbPropsOf(fb, pp.El, pp.Cw, 0, pp.St.Px);
                FbPlaceOutOfFlow(fb, pp.Parent, pp.El, pp.St, p, pp.Cx, pp.Cw, pp.StaticTop);
                var placed = pp.Parent.Kids[^1];
                pp.Parent.Kids.RemoveAt(pp.Parent.Kids.Count - 1);
                pp.Parent.Kids[at] = placed;
            }
        }
        finally { fb.positioned.Pop(); }
    }

    /// <summary>Is the element a painted shape out of the flow that only the formatter draws: absolutely
    /// or fixed positioned, of a stated width and height, filled with a colour, holding no text, and
    /// rounded, turned or cut - a pie chart's disc and its half discs (a plain coloured pane out of
    /// the flow, a dashboard's empty side panel, stays with the flow that draws it)?</summary>
    private static bool FbPaintedShape(FbState fb, HtmlNode el)
    {
        if ((FbDecl(fb, el, "position") ?? "").Trim().ToLowerInvariant() is not ("absolute" or "fixed") || FbHoldsText(el)) return false;
        if (FbSizePt(FbDecl(fb, el, "width") ?? "", 0) is not > 0 || FbSizePt(FbDecl(fb, el, "height") ?? "", 0) is not > 0) return false;
        var bg = FbDecl(fb, el, "background-color") ?? FbDecl(fb, el, "background") ?? "";
        if (FbRgb(bg.Contains('(') ? bg : bg.Split(' ')[0]) is null) return false;
        var rounded = FbReadRadii(fb, el, FbDefaultFontPx) is not null;
        var turned = (FbDecl(fb, el, "transform") ?? "").IndexOf("rotate", StringComparison.OrdinalIgnoreCase) >= 0;
        var cut = (FbDecl(fb, el, "clip") ?? "").TrimStart().StartsWith("rect(", StringComparison.OrdinalIgnoreCase);
        return rounded || turned || cut;
    }

    /// <summary>Does the element hold text that is not blank?</summary>
    private static bool FbHoldsText(HtmlNode el)
    {
        foreach (var c in el.Children)
        {
            if (c.Tag.Length == 0 ? c.Text.Trim().Length > 0 : FbHoldsText(c)) return true;
        }
        return false;
    }
}
