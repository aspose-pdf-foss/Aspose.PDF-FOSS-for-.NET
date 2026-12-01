using System;
using System.Collections.Generic;

namespace Aspose.Pdf.Converters;

// OVERFLOW CLIPPING (the positioned claim's): a box whose `overflow` (or either axis's) is other than
// visible shows its content only inside its padding box - a chart's scrolling body cut at its own
// width, a bar's label cut at the bar's ends. The box paints its own background and borders, then
// opens the clip on its sheet for what paints after: its flow descendants and the positioned boxes
// whose containing block stands inside it (a relatively positioned descendant, an absolutely
// positioned one under a positioned box inside the clip); an absolutely positioned box whose
// containing block stands above the clipping box is not cut by it. A clip spanning sheets is not
// modelled (the box paints unclipped), and the sheet's ink ends at a clipping box's right edge.
internal static partial class HtmlToPdfConverter
{
    /// <summary>One clip a box opened: the sheet it stands on and its clipping path operators.</summary>
    private sealed record FbOpenClip(int Page, string Ops);

    /// <summary>Does the box clip its content: the positioned claim's box with an overflow other than visible?</summary>
    private static bool FbClips(FbState fb, FbBox box) => fb.positionedClaim && box.P.Bfc && !box.IsTable && box.W > 0 && box.H > 0;

    /// <summary>Open the box's clip on its sheet (its padding box), or null when it clips nothing or
    /// spans sheets.</summary>
    private static FbOpenClip? FbOpenClipOf(FbState fb, FbBox box)
    {
        if (!FbClips(fb, box)) return null;
        double x = box.X + box.P.Border.L, top = box.Y + box.P.Border.T;
        double w = box.W - box.P.Border.H, h = box.H - box.P.Border.V;
        if (w <= 0 || h <= 0) return null;
        var (page, py) = FbPageOf(fb, top);
        if (fb.paintPage is null && FbPageOf(fb, top + h - FbEpsilon).page != page) return null;
        var ops = Compat.Format(fb.invc, $"q {x:0.###} {fb.pageH - py - h:0.###} {w:0.###} {h:0.###} re W n\n");
        FbOps(fb, page).Append(ops);
        var clip = new FbOpenClip(page, ops);
        fb.openClips.Add(clip);
        return clip;
    }

    private static void FbCloseClip(FbState fb, FbOpenClip? clip)
    {
        if (clip is null) return;
        FbOps(fb, clip.Page).Append("Q\n");
        fb.openClips.RemoveAt(fb.openClips.Count - 1);
    }

    /// <summary>The clips open on a sheet close before its ops go down ahead of a stamp, and open
    /// again after it: a stamp may wrap the sheet's content in a save and restore of its own, which
    /// must not cut a clip in two (the stamped picture itself is not clipped).</summary>
    private static void FbSuspendClips(FbState fb, int page, bool reopen)
    {
        foreach (var c in fb.openClips)
            if (c.Page == page) FbOps(fb, page).Append(reopen ? c.Ops : "Q\n");
    }

    /// <summary>Paint the flow descendants of a box of a stacking unit, collecting its positioned
    /// descendants with the clips of the flow boxes between that cut them (a relatively positioned
    /// one only: an absolutely positioned one's containing block stands above those clips).</summary>
    private static void FbPaintFlowKids(FbState fb, FbBox box, List<(FbBox box, List<FbBox> clips)> positioned, List<FbBox> pathClips)
    {
        foreach (var k in box.Kids)
        {
            if (k.P.Positioned) positioned.Add((k, k.P.OutOfFlow ? new List<FbBox>() : pathClips));
            else if (k.Xform is not null) FbPaintTree(fb, k);
            else
            {
                var alpha = FbOpenOpacity(fb, k);
                FbPaintChrome(fb, k);
                var clip = FbOpenClipOf(fb, k);
                FbPaintContent(fb, k);
                FbPaintFlowKids(fb, k, positioned, clip is null ? pathClips : new List<FbBox>(pathClips) { k });
                FbCloseClip(fb, clip);
                FbCloseClip(fb, alpha);
            }
        }
    }

    /// <summary>Paint a positioned box as a unit inside the clips of the flow boxes it is cut by.</summary>
    private static void FbPaintClippedUnit(FbState fb, FbBox box, List<FbBox> clips)
    {
        var opened = new List<FbOpenClip?>();
        foreach (var c in clips) opened.Add(FbOpenClipOf(fb, c));
        FbPaintTree(fb, box);
        for (var i = opened.Count - 1; i >= 0; i--) FbCloseClip(fb, opened[i]);
    }
}
