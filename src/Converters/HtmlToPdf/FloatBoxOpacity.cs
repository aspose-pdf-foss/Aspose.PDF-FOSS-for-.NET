using System;

namespace Aspose.Pdf.Converters;

// A BOX'S OPACITY (the column and positioned claims'): `opacity` below 1 paints the box and what it holds
// through a constant alpha - a callout's marker of navy at 0.6 lets the screenshot under it show through.
// Each paint operation takes the alpha on its own (a box's text over its own ground composites twice, where
// a browser composites the box as one group); a picture stamped inside keeps its own paint, and a box that
// spans sheets paints opaque.
internal static partial class HtmlToPdfConverter
{
    /// <summary>The box's `opacity`, a number or a percentage clamped to 0..1; 1 when it states none.</summary>
    private static double FbReadOpacity(FbState fb, HtmlNode el)
    {
        var v = (FbDecl(fb, el, "opacity") ?? "").Trim();
        if (v.Length == 0) return 1;
        var pct = v.EndsWith("%", StringComparison.Ordinal);
        if (FbNumber(pct ? v[..^1] : v) is not { } n) return 1;
        return Math.Max(0, Math.Min(1, pct ? n / 100 : n));
    }

    /// <summary>Open the box's alpha on its sheet for what it paints, or null when it is opaque or spans sheets;
    /// it stays open across a stamp as a clip does (FbSuspendClips).</summary>
    private static FbOpenClip? FbOpenOpacity(FbState fb, FbBox box)
    {
        if (box.P.Opacity >= 1) return null;
        var (page, _) = FbPageOf(fb, box.Y);
        if (fb.paintPage is { } painting) page = painting;
        else if (FbPageOf(fb, box.Y + Math.Max(0, box.H - FbEpsilon)).page != page) return null;
        if (page >= fb.pageObjs.Count) return null;
        var ops = $"q /{FbAlphaGState(fb.pageObjs[page], box.P.Opacity)} gs\n";
        FbOps(fb, page).Append(ops);
        var open = new FbOpenClip(page, ops);
        fb.openClips.Add(open);
        return open;
    }

    /// <summary>The sheet's graphics state of the constant alpha (fill and stroke), one per value.</summary>
    private static string FbAlphaGState(Page page, double alpha)
    {
        var resources = page.Reader.ResolveDict(page.Dict.Get("Resources"));
        if (resources is null)
        {
            resources = new Core.PdfDictionary();
            page.Dict.Set("Resources", resources);
        }
        var states = page.Reader.ResolveDict(resources.Get("ExtGState"));
        if (states is null)
        {
            states = new Core.PdfDictionary();
            resources.Set("ExtGState", states);
        }
        var name = Compat.Format(System.Globalization.CultureInfo.InvariantCulture, $"GSfb{(int)Math.Round(alpha * 1000)}");
        if (states.ContainsKey(name)) return name;
        var gs = new Core.PdfDictionary();
        gs.Set("Type", new Core.PdfName("ExtGState"));
        gs.Set("ca", new Core.PdfReal(alpha));
        gs.Set("CA", new Core.PdfReal(alpha));
        states.Set(name, gs);
        return name;
    }
}
