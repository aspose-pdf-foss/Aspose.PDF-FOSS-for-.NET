using System.Globalization;
using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    /// <summary>One arm of the enclosing token loop, verbatim; an
    /// arm-level continue/break became a return.</summary>
    private static void ShowTextOp(ContentRenderState ct)
    {
        if (ct.operands.Count >= 1 && ct.operands[0] is PdfString s)
        {
            if (VerticalFontOf(ct) is { } vertical)
            {
                ShowVerticalText(ct, vertical, new PdfObject[] { s });
                return;
            }
            var text = DecodeString(s, ct.currentFontKey, ct.fonts);
            var pc = new List<(double pen, double glyph)>();
            var pcodes = new List<int>();
            var (adv, ext) = StringAdvance(ct, s, pc, pcodes);
            var ok = pc.Count == text.Length;
            if (!ok && pc.Count > 0 && DecodeAligned(ct, s, text) is { } al)
            { pc = al.perChar; pcodes = al.perCode; ok = pc.Count == text.Length; }
            text = FoldZeroWidthSpaces(text, ok ? pc : null, ok ? pcodes : null);
            ShowRun(ct, ct.fonts, ct.sb, ct.pageHeight, ct.pageWidth, ct.saveTransparentTexts, ct.emCompensation, ct.textOnly, ct.styleReg, ct.classNamer, ct.linkTargets, ct.rotReg, ct.pageLLX, ct.yTopRef, ct.zCounter, ct.pageTurnedOver, text, adv, ext, ok ? pc : null, ok ? pcodes : null);
            if (!double.IsNaN(adv))
            { ct.tm.Concat(1, 0, 0, 1, adv, 0); }
        }
    }

    /// <summary>One arm of the enclosing token loop, verbatim; an
    /// arm-level continue/break became a return.</summary>
    private static void ShowTextArrayOp(ContentRenderState ct)
    {
        if (ct.operands.Count < 1 || ct.operands[0] is not PdfArray arr) return;
        if (VerticalFontOf(ct) is { } vertical)
        {
            ShowVerticalText(ct, vertical, arr);
            return;
        }
        // An array that draws its own space glyphs gets no synthesized ones: its deep
        // kerns are tracking (a producer quantising glyph positions to a sixteenth of an
        // em writes kerns of up to three steps inside its words), not word gaps.
        var texts = new string?[arr.Count];
        var run = new TjRunState();
        for (var ai = 0; ai < arr.Count; ai++)
        {
            if (arr[ai] is not PdfString ps0) continue;
            texts[ai] = DecodeString(ps0, ct.currentFontKey, ct.fonts);
            run.DrawsSpace |= texts[ai]!.Contains(' ');
        }
        for (var ai = 0; ai < arr.Count; ai++)
        {
            var item = arr[ai];
            if (item is PdfString ts) AppendTjString(ct, run, ts, texts[ai]!);
            else if (item is PdfInteger ti) TjKern(ct, run, ti.Value);
            else if (item is PdfReal tr) TjKern(ct, run, tr.Value);
        }
        FlushTjRun(ct, run);
    }

    /// <summary>The text a show array has drawn since its last flush: the characters, their pens and glyphs, the codes,
    /// and the advance (pen) and extent (glyphs) of the whole, NaN when unknown.</summary>
    private sealed class TjRunState
    {
        public readonly StringBuilder Text = new();
        public readonly List<(double pen, double glyph)> Chars = new();
        public readonly List<int> Codes = new();
        public double Adv, Ext;
        public bool DrawsSpace;
    }

    /// <summary>One string of a show array joins the run, its per-character pens kept aligned with its text.</summary>
    private static void AppendTjString(ContentRenderState ct, TjRunState run, PdfString ts, string itemText)
    {
        var t0 = run.Text.Length;
        run.Text.Append(itemText);
        var itemChars = new List<(double pen, double glyph)>();
        var itemCodes = new List<int>();
        var (a, e) = StringAdvance(ct, ts, itemChars, itemCodes);
        // keep the pens aligned with the text even when a decode expands/contracts the char count
        if (itemChars.Count != itemText.Length && itemChars.Count > 0
            && DecodeAligned(ct, ts, itemText) is { } alItem)
        {
            itemChars = alItem.perChar;
            itemCodes = alItem.perCode;
        }
        if (itemChars.Count == run.Text.Length - t0)
        {
            run.Chars.AddRange(itemChars);
            run.Codes.AddRange(itemCodes);
        }
        else
        {
            for (var fill = t0; fill < run.Text.Length; fill++)
            {
                run.Chars.Add((double.NaN, double.NaN));
                run.Codes.Add(-1);
            }
        }
        run.Adv = double.IsNaN(run.Adv) || double.IsNaN(a) ? double.NaN : run.Adv + a;
        run.Ext = double.IsNaN(run.Ext) || double.IsNaN(e) ? double.NaN : run.Ext + e;
    }

    /// <summary>A kern of a show array: a column jump flushes the run and moves the pen, a deep kern is a synthesized
    /// word space whose advance is its gap, and a small one moves the pen after the preceding glyph.</summary>
    private static void TjKern(ContentRenderState ct, TjRunState run, double num)
    {
        var d = -num / 1000.0 * ct.fontSize * ct.horizScale;
        if (-num >= ColumnKernMilli && run.Text.ToString().Trim().Length > 0)
        {
            // (where the text before the jump ends is known only when its advance is)
            var placed = !double.IsNaN(run.Adv);
            FlushTjRun(ct, run);
            if (placed) ct.tm.Concat(1, 0, 0, 1, d, 0);
            return;
        }
        ct.pendingTjNum += num;
        if (!double.IsNaN(run.Adv)) run.Adv += d;
        if (!double.IsNaN(run.Ext)) run.Ext += d;
        if (num < -100 && !run.DrawsSpace)
        {
            run.Text.Append(' ');
            run.Chars.Add((d, d));
            run.Codes.Add(-1);
        }
        else if (run.Chars.Count > 0)
        {
            // a small kern moves the pen after the preceding glyph, not the glyph: the glyph is drawn
            // as wide as it is, and the gap to the next one is what the kern leaves - folded into the
            // glyph, a kern that takes back a wide tracking left the tracking's gap, read as a word space
            var lastC = run.Chars[^1];
            run.Chars[^1] = (lastC.pen + d, num > 0 ? lastC.glyph : lastC.glyph + d);
        }
    }

    /// <summary>Show what the array has drawn since its last flush, move the pen past it, and start over.</summary>
    private static void FlushTjRun(ContentRenderState ct, TjRunState run)
    {
        if (run.Text.Length > 0)
        {
            var pcOk = !double.IsNaN(run.Adv) && run.Chars.Count == run.Text.Length;
            if (pcOk && run.Chars.Any(e2 => double.IsNaN(e2.pen))) { pcOk = false; }
            var tjRun = FoldZeroWidthSpaces(run.Text.ToString(), pcOk ? run.Chars : null, pcOk ? run.Codes : null);
            ShowRun(ct, ct.fonts, ct.sb, ct.pageHeight, ct.pageWidth, ct.saveTransparentTexts, ct.emCompensation, ct.textOnly, ct.styleReg, ct.classNamer, ct.linkTargets, ct.rotReg, ct.pageLLX, ct.yTopRef, ct.zCounter, ct.pageTurnedOver, tjRun, run.Adv, run.Ext,
                pcOk ? run.Chars : null, pcOk ? run.Codes : null);
        }
        if (!double.IsNaN(run.Adv))
        { ct.tm.Concat(1, 0, 0, 1, run.Adv, 0); }
        run.Text.Clear(); run.Chars.Clear(); run.Codes.Clear();
        run.Adv = 0; run.Ext = 0;
    }

    /// <summary>A kern (thousandths of an em, negative to the right) this deep is no word gap but a jump to another
    /// column: the array's text on either side of it is two shows, each at its own place.</summary>
    private const double ColumnKernMilli = 3000;

    /// <summary>One arm of the enclosing token loop, verbatim; an
    /// arm-level continue/break became a return.</summary>
    private static void NextLineShowTextOp(ContentRenderState ct)
    {
        // Move to next line and show string
        ct.tlm.Concat(1, 0, 0, 1, 0, -(ct.hasLeading ? ct.leading : ct.fontSize * 1.2));
        ct.tm.CopyFrom(ct.tlm);

        if (ct.operands.Count >= 1 && ct.operands[0] is PdfString qs)
        {
            var text = DecodeString(qs, ct.currentFontKey, ct.fonts);
            var qc = new List<(double pen, double glyph)>();
            var qcodes = new List<int>();
            var (adv, ext) = StringAdvance(ct, qs, qc, qcodes);
            var qok = qc.Count == text.Length;
            if (!qok && qc.Count > 0 && DecodeAligned(ct, qs, text) is { } alq)
            { qc = alq.perChar; qcodes = alq.perCode; qok = qc.Count == text.Length; }
            text = FoldZeroWidthSpaces(text, qok ? qc : null, qok ? qcodes : null);
            ShowRun(ct, ct.fonts, ct.sb, ct.pageHeight, ct.pageWidth, ct.saveTransparentTexts, ct.emCompensation, ct.textOnly, ct.styleReg, ct.classNamer, ct.linkTargets, ct.rotReg, ct.pageLLX, ct.yTopRef, ct.zCounter, ct.pageTurnedOver, text, adv, ext, qok ? qc : null, qok ? qcodes : null);
            if (!double.IsNaN(adv))
            { ct.tm.Concat(1, 0, 0, 1, adv, 0); }
        }
    }
}
