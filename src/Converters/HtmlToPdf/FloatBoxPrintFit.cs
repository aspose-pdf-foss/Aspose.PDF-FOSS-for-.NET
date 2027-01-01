using System;
using System.Collections.Generic;
using System.Text;

namespace Aspose.Pdf.Converters;

// THE PRINT FIT: a page the positioned claim lays out on the caller's own sheet whose boxes reach past the
// sheet's content box is shrunk onto it, as Chrome prints - probed with a box of 700 to 2000 px on a Letter
// sheet of 72 / 90 pt margins: a 700 px box is drawn at 432 / 525 = 0.823, its full width on the content box,
// a box of 900 px and every wider one at 2/3 - Chrome shrinks a page at most by a half again of the sheet - and
// what still overflows is cut at the content box's edge. The page is laid out on a sheet 1/s the size,
// margins and all, and each finished sheet is drawn at s.
internal static partial class HtmlToPdfConverter
{
    private const double FbPrintLeastShrink = 2.0 / 3.0;       // Chrome's print fit shrinks no further (probed)
    private const double FbPrintFitSlackPt = 0.5;               // an overflow under half a point is no overflow

    /// <summary>The print fit of the laid-out page on a sheet of <paramref name="sheetW"/>: 1 when its ink stays on
    /// the content box, else the content box's width over the ink's, never under 2/3.</summary>
    /// <remarks>A caller who asks for the page scaled to the sheet's width (<paramref name="wholeWidth"/>) gets
    /// the whole of it: the content box's width over the ink's, however small - probed with a box of 1190 px
    /// on an A4 sheet of 0, 36 and 90 pt margins, drawn at 595 / 892.5, 523 / 892.5 and 415 / 892.5, each sheet
    /// holding its content height over that scale of the page.</remarks>
    private static double FbPrintFitScale(FbState fb, double sheetW, bool wholeWidth = false)
    {
        var avail = sheetW - fb.marginLeft - fb.marginRight;
        var widest = FbInkRight(fb, fb.root) - fb.marginLeft;
        if (avail <= 0 || widest <= avail + FbPrintFitSlackPt) return 1;
        return wholeWidth ? avail / widest : Math.Max(avail / widest, FbPrintLeastShrink);
    }

    /// <summary>A page of whole page boxes - a box kept whole on a sheet that is taller than the band a sheet holds,
    /// such as a converted document's pages of 816 x 1056 pt - prints as Chrome prints it: on the caller's sheet
    /// under the page's own `@page` margins, shrunk to fit, one box a sheet, where a sheet grown to its ink cut each
    /// box over two. True for such a page, its margins then the page rule's and its layout on the base width laid;
    /// any other page keeps its margins.</summary>
    private static bool FbPrintsWholePageBoxes(FbState fb, double baseW)
    {
        if (fb.sheet?.PageDecls is not { } page) return false;
        var kept = (fb.marginLeft, fb.marginRight, fb.marginTop, fb.marginBottom);
        fb.marginTop = FbPageMarginPt(page, 0, fb.marginTop);
        fb.marginRight = FbPageMarginPt(page, 1, fb.marginRight);
        fb.marginBottom = FbPageMarginPt(page, 2, fb.marginBottom);
        fb.marginLeft = FbPageMarginPt(page, 3, fb.marginLeft);
        FbSetBands(fb);
        FbLayoutDocument(fb, baseW);
        if (FbHasWholeBoxPastBand(fb, fb.root)) return true;
        (fb.marginLeft, fb.marginRight, fb.marginTop, fb.marginBottom) = kept;
        return false;
    }

    private static readonly string[] FbPageSides = { "top", "right", "bottom", "left" };

    /// <summary>A side's margin of the `@page` rule, in pt: its longhand, else its value of the 1-to-4-value
    /// shorthand (a missing right copies the top, a missing bottom the top, a missing left the right), else
    /// <paramref name="kept"/>.</summary>
    private static double FbPageMarginPt(Dictionary<string, string> page, int side, double kept)
    {
        if (page.TryGetValue("margin-" + FbPageSides[side], out var own)) return FbLengthPx(own, FbRootFontPx) * FbPxPt;
        if (!page.TryGetValue("margin", out var all)) return kept;
        var values = all.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (values.Length is 0 or > 4) return kept;
        var pick = values.Length switch { 1 => 0, 2 => side % 2, 3 => side == 3 ? 1 : side, _ => side };
        return FbLengthPx(values[pick], FbRootFontPx) * FbPxPt;
    }

    private static bool FbHasWholeBoxPastBand(FbState fb, FbBox box)
    {
        foreach (var kid in box.Kids)
        {
            if (kid.Node is not null && kid.H > fb.laterPageStep + FbPrintFitSlackPt && FbAvoidsBreakInside(fb, kid.Node)) return true;
            if (FbHasWholeBoxPastBand(fb, kid)) return true;
        }
        return false;
    }

    /// <summary>The sheet the fit lays out on: the caller's sheet, its margins with it, 1/s the size.</summary>
    private static void FbEnlargeSheetForFit(FbState fb, double s)
    {
        fb.pageH /= s;
        fb.marginLeft /= s;
        fb.marginRight /= s;
        fb.marginTop /= s;
        fb.marginBottom /= s;
    }

    /// <summary>Each sheet drawn at s onto the caller's sheet, cut at the content box's right edge, its fields and
    /// links scaled with it.</summary>
    private static void FbDrawSheetsAtFit(FbState fb, double s, double reqW, double reqH)
    {
        var clipW = fb.pageW - fb.marginRight;
        var open = Compat.Format(fb.invc, $"q {s:0.#####} 0 0 {s:0.#####} 0 0 cm 0 0 {clipW:0.###} {fb.pageH:0.###} re W n\n");
        foreach (var page in fb.pageObjs)
        {
            page.PrependContentStream(Encoding.ASCII.GetBytes(open));
            page.AddContentStream(Encoding.ASCII.GetBytes("Q\n"));
            page.MediaBox = new Rectangle(0, 0, reqW, reqH);
            ScaleAnnotations(fb.doc.Reader, page, s);
        }
        fb.pageW = reqW;
        fb.pageH = reqH;
    }
}
