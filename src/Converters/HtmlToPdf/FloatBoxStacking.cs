using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Converters;

// STACKING (the positioned claim's): the positioned boxes paint over the flow as CSS stacks them. A box with a
// stack level of its own (`z-index` other than auto), one drawn through an opacity, and a transformed one are
// stacking contexts: each paints its positioned boxes of level 0 (or auto) in tree order, then those of a
// positive level, lowest level first and in tree order within a level - its own boxes with them those its
// positioned descendants of no level hand up, for such a box is no context: its boxes of a level other than 0
// stack in the context round it. So a callout's markers of level 1 stand over the screenshot that follows
// them in the callout, and a chart's side column of level 10 still paints before the bars of level 10 its body
// holds further on. A box of a negative level paints over the boxes of level 0, ahead of the positive ones (not
// under the flow).
internal static partial class HtmlToPdfConverter
{
    /// <summary>Does the box stack its positioned boxes on its own: a level of its own, an opacity, a transform?</summary>
    private static bool FbIsStackingContext(FbBox box) => box.P.ZIndex is not null || box.P.Opacity < 1 || box.Xform is not null;

    /// <summary>Paint the positioned boxes the flow of a box passed (in tree order, with the flow clips that cut
    /// them) at their levels: as a stacking context, or handing the levelled ones up to the context round it.</summary>
    private static void FbPaintPositionedUnits(FbState fb, FbBox box, List<(FbBox box, List<FbBox> clips)> units)
    {
        if (fb.hoisted is { } outer && !FbIsStackingContext(box))
        {
            foreach (var u in units)
                if ((u.box.P.ZIndex ?? 0) != 0) outer.Add(u);
                else FbPaintClippedUnit(fb, u.box, u.clips);
            return;
        }
        var saved = fb.hoisted;
        var levelled = new List<(FbBox box, List<FbBox> clips)>();
        fb.hoisted = levelled;
        foreach (var u in units)
            if ((u.box.P.ZIndex ?? 0) == 0) FbPaintClippedUnit(fb, u.box, u.clips);
            else levelled.Add(u);
        fb.hoisted = saved;
        // (a stable order: by level, then by place in the tree)
        foreach (var (k, clips) in levelled.OrderBy(u => u.box.P.ZIndex ?? 0).ThenBy(u => FbTreeOrder(fb, u.box)))
            FbPaintClippedUnit(fb, k, clips);
    }

    /// <summary>The box's place in the box tree's preorder (numbered once per render).</summary>
    private static int FbTreeOrder(FbState fb, FbBox box)
    {
        if (fb.treeOrder is null)
        {
            fb.treeOrder = new Dictionary<FbBox, int>();
            var stack = new Stack<FbBox>();
            stack.Push(fb.root);
            while (stack.Count > 0)
            {
                var b = stack.Pop();
                fb.treeOrder[b] = fb.treeOrder.Count;
                for (var i = b.Kids.Count - 1; i >= 0; i--) stack.Push(b.Kids[i]);
            }
        }
        return fb.treeOrder.TryGetValue(box, out var order) ? order : int.MaxValue;
    }
}
