using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextReplacer
{
// The stages of the TJ split computation: the advance of one element, the byte offset of a code, and the element walk.
    // Advance of a byte run as originally drawn: glyph widths plus per-glyph Tc
    // and, for single-byte encodings, per-space (byte 0x20) Tw — the PDF text
    // state contributions FontMetrics doesn't know about.
    private static double AdvOf(TjSplitComputeState js, byte[] bytes)
    {
        if (bytes.Length == 0) return 0;
        double w = js.metrics!.MeasureString(bytes, js.fontSize);
        int glyphs = js.isCid ? js.codes?.CountCodes(bytes) ?? bytes.Length / 2 : bytes.Length;
        w += glyphs * js.tc;
        if (!js.isCid && js.tw != 0)
            foreach (var b in bytes.Where(b => b == 0x20))
                w += js.tw;
        return w;
    }

    /// <summary>Leaves the advance of a deleted show operator behind as a move of the pen, when the edit keeps the
    /// rest of the line in place and the next show draws from the pen this one left: dropped without it, every
    /// run after it on the line slides into the deleted span. False when nothing depends on the advance.</summary>
    private bool WriteDeletedAdvance(ReflowReplaceState rr, PdfArray shown, byte[] streamBytes, int endPos, PdfReader reader)
    {
        if (!AnchorTrailingOnReplace || KeepEmptyShowOperator || !PenCarriesOn(streamBytes, endPos)) return false;
        if (rr.currentFontDict is null || rr.currentFontSize <= 0) return false;
        double advance = 0;
        foreach (var element in shown)
        {
            if (element is PdfString s)
            {
                if (ShownAdvance(s.Value, rr.currentFontDict, rr.currentFontSize, rr.tcSpacing, rr.twSpacing, reader) is not { } own) return false;
                advance += own;
            }
            else
                advance += -(element switch { PdfInteger i => i.Value, PdfReal r => r.Value, _ => 0 }) * rr.currentFontSize / 1000.0;
        }
        if (Math.Abs(advance) < 1e-6) return false;
        rr.result.Write(Encoding.ASCII.GetBytes($"[{N(-advance * 1000.0 / rr.currentFontSize)}] TJ"));
        return true;
    }

    /// <summary>The advance of a shown string in the given font and text state; null when the font cannot be measured.</summary>
    private static double? ShownAdvance(byte[] bytes, PdfDictionary? fontDict, double fontSize, double tc, double tw, PdfReader reader)
    {
        if (fontDict is null || fontSize <= 0) return null;
        var js = new TjSplitComputeState { fontSize = fontSize, tc = tc, tw = tw };
        try
        {
            js.metrics = FontMetrics.FromFontDict(fontDict, reader);
            if (js.metrics is null) return null;
            js.isCid = js.metrics.IsCid;
            js.codes = ShowCodespace.OfShown(fontDict, reader);
            return AdvOf(js, bytes);
        }
        catch { return null; }
    }

    // Byte offset of a char offset within element i; -1 when the mapping is
    // ambiguous (the offset falls inside what one code reads as).
    private static int ByteOff(TjSplitComputeState js, int i, int charOff)
    {
        var dec = js.decoded[i]!;
        var bytes = ((PdfString)js.arr[i]).Value;
        if (charOff == 0) return 0;
        if (charOff == dec.Length) return bytes.Length;
        if (bytes.Length == dec.Length) return charOff;          // 1 byte/char
        if (bytes.Length == dec.Length * 2) return charOff * 2;  // 2-byte CID
        int at = 0, read = 0;
        while (at < bytes.Length && read < charOff)
        {
            var length = Math.Max(1, js.codes?.CodeLength(bytes, at) ?? 1);
            read += DecodeString(bytes[at..Math.Min(at + length, bytes.Length)], js.toUnicode, js.fontDict, js.reader).Length;
            at += length;
        }
        return read == charOff ? at : -1;
    }

    /// <summary></summary>
    private static bool MapTjMatchToElements(TjSplitComputeState js)
    {
        js.startEl = -1;
        js.endEl = -1;
        js.startOff = 0;
        js.endOff = 0;
        for (int i = 0; i < js.arr.Count; i++)
        {
            if (js.arr[i] is not PdfString || js.decoded[i] is null) continue;
            int len = js.decoded[i]!.Length;
            if (js.startEl < 0 && js.matchStart >= js.charStart[i] && js.matchStart < js.charStart[i] + len)
            { js.startEl = i; js.startOff = js.matchStart - js.charStart[i]; }
            if (js.matchEnd > js.charStart[i] && js.matchEnd <= js.charStart[i] + len)
            { js.endEl = i; js.endOff = js.matchEnd - js.charStart[i]; }
        }
        if (js.startEl < 0) return false;
        if (js.endEl < 0)
        {
            // Match ends at/after the last text — trailing run is empty only if
            // it really ends past every string element.
            for (int i = js.arr.Count - 1; i >= 0; i--)
                if (js.arr[i] is PdfString && js.decoded[i] is not null)
                {
                    if (js.matchEnd < js.charStart[i] + js.decoded[i]!.Length) return false;
                    js.endEl = i; js.endOff = js.decoded[i]!.Length;
                    break;
                }
            if (js.endEl < 0) return false;
        }
        return true;
    }
}
