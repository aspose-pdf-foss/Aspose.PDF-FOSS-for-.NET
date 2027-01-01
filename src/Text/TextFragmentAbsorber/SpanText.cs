using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextFragmentAbsorber
{
    /// <summary>Reads the tokens of a marked-content property list written in the content itself for the
    /// text the span is to be read as: the string after the name ActualText, at the list's own level.</summary>
    private static void NoteSpanProperty(ExtractRunsState xr, Token token)
    {
        if (xr.propertyDepth != 1) return;
        if (token.Kind == TokenKind.Name)
        {
            xr.propertyIsActualText = token.StringValue == "ActualText";
            return;
        }
        if (xr.propertyIsActualText) xr.propertyActualText = TextAbsorber.DecodeTextString(token.BytesValue!);
        xr.propertyIsActualText = false;
    }

    /// <summary>
    /// A span that states its text. An Indic or a South-East Asian script
    /// is drawn out of its written order - a vowel sign or a joined RO before its base - or several letters to
    /// a glyph; an Arabic glyph is shared by letters that look alike (the initial yeh and the Farsi one), and the
    /// font's map names one of them. Read as they stand, the glyphs of such a span give other text than was
    /// written: the one run shown inside it reads as the span's text. A span of another script, or round
    /// several runs, is read by its glyphs, and the search reads what it states beside them.
    /// </summary>
    private static void OpenMarkedContent(ExtractRunsState xr)
    {
        xr.markedDepth++;
        if (xr.operands.Count == 2 && xr.operands[1] is PdfName list)
            xr.propertyActualText = TextAbsorber.NamedActualText(xr.resourceDict, xr.reader, list.Value);
        if (xr.propertyActualText is { } text && !string.IsNullOrWhiteSpace(text) && !TextAbsorber.StatesNothing(text))
            xr.openSpans.Push((text, xr.markedDepth, xr.result.Count));
        xr.propertyActualText = null;
    }

    /// <summary>A right-to-left letter, or one of the Indic and South-East Asian blocks (Devanagari to Myanmar, Khmer).</summary>
    private static bool IsReadBySpan(char c) =>
        BidiReorderer.IsRtlChar(c) || c is >= '\u0900' and <= '\u109F' or >= '\u1780' and <= '\u17FF';

    private static void CloseMarkedContent(ExtractRunsState xr)
    {
        if (xr.openSpans.Count > 0 && xr.openSpans.Peek().Depth == xr.markedDepth)
        {
            var (text, _, firstRun) = xr.openSpans.Pop();
            var shown = Enumerable.Range(firstRun, Math.Max(0, xr.result.Count - firstRun))
                .Where(i => Inked(xr.result[i])).ToList();
            if (shown.Count == 1 && text.Any(IsReadBySpan))
                xr.result[shown[0]] = ReadAsStated(xr.result[shown[0]], text, GlyphsOf(xr.result[shown[0]]));
            else if (string.Concat(shown.Select(i => xr.result[i].Text)) != text)
            {
                var span = new StatedSpan(text);
                foreach (var i in shown) xr.result[i] = xr.result[i] with { Span = span };
            }
        }
        if (xr.markedDepth > 0) xr.markedDepth--;
    }

    private static string GlyphsOf(RawTextRun run) => run.Glyphs ?? run.Text;

    /// <summary>The run reading as a stated text. Its characters no longer stand one to a glyph: it is measured as a whole.</summary>
    private static RawTextRun ReadAsStated(RawTextRun run, string text, string glyphs) => run with
    {
        Text = text,
        Drawn = BidiReorderer.ContainsRtl(text) ? BidiReorderer.ToVisualIfRtl(text) : null,
        Glyphs = glyphs,
        CharCumWidths = null,
        CharEndPositions = null,
        InkCharStart = -1,
        InkCharEnd = -1,
    };
}
