using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextAbsorber
{
    // The lowest code a character can have: a /G<n> name below it cannot name a character code.
    private const int FirstCharacterCode = 32;
    // The first glyph of the standard order that shows a character (.notdef, .null and
    // nonmarkingreturn stand before it), and the codes its ten digits take.
    private const int FirstShownGlyphIndex = 3;
    private const int DigitZeroGlyphIndex = 19;
    private const int DigitNineGlyphIndex = 28;
    // How far the digits' widths may part and still be one figure width (a producer rounds them).
    private const double DigitWidthSpread = 0.03;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PdfDictionary, ParsedDifferences> GlyphIndexNamesByFont = new();

    /// <summary>The code to character map of a font whose /Differences names every glyph
    /// /G&lt;n&gt; by its index in the TrueType face the subset was cut from (n is the code as
    /// well): such a face keeps its first glyphs in the standard Macintosh order, so index 3 is
    /// the space and 36 the letter A. Null for any other font - one that names a glyph otherwise,
    /// has no index below the first character code (there /G65 is the code of A), or whose digits
    /// under this reading have differing widths.</summary>
    internal static Dictionary<int, string>? GlyphIndexDifferences(PdfDictionary? fontDict, PdfDictionary encodingDict, PdfReader reader)
    {
        if (fontDict is null) return null;
        return GlyphIndexNamesByFont.GetValue(fontDict, f => new ParsedDifferences(ReadGlyphIndexNames(f, encodingDict, reader))).Map;
    }

    private static Dictionary<int, string>? ReadGlyphIndexNames(PdfDictionary fontDict, PdfDictionary encodingDict, PdfReader reader)
    {
        if (reader.Resolve(encodingDict.Get("Differences")) is not PdfArray names) return null;
        var map = new Dictionary<int, string>();
        var code = 0;
        var belowCharacters = false;
        foreach (var item in names)
        {
            if (item is PdfInteger start) { code = (int)start.Value; continue; }
            if (item is not PdfName name || GlyphIndexOf(name.Value) != code) return null;
            if (code < FirstShownGlyphIndex || code >= TrueTypeParser.MacGlyphNames.Length) return null;
            belowCharacters |= code < FirstCharacterCode;
            if (GlyphNameToUnicode.TryGetValue(TrueTypeParser.MacGlyphNames[code], out var character))
                map[code] = character;
            code++;
        }
        return belowCharacters && DigitsShareAWidth(fontDict, map, reader) ? map : null;
    }

    private static int GlyphIndexOf(string name)
    {
        if (name.Length < 2 || name[0] != 'G') return -1;
        var index = 0;
        for (var i = 1; i < name.Length; i++)
        {
            if (!Compat.IsAsciiDigit(name[i]) || index > byte.MaxValue) return -1;
            index = index * 10 + (name[i] - '0');
        }
        return index;
    }

    private static bool DigitsShareAWidth(PdfDictionary fontDict, Dictionary<int, string> map, PdfReader reader)
    {
        if (reader.Resolve(fontDict.Get("Widths")) is not PdfArray widths) return true;
        var first = reader.Resolve(fontDict.Get("FirstChar")) is PdfInteger firstChar ? (int)firstChar.Value : 0;
        double narrowest = double.MaxValue, widest = 0;
        for (var code = DigitZeroGlyphIndex; code <= DigitNineGlyphIndex; code++)
        {
            var at = code - first;
            if (!map.ContainsKey(code) || at < 0 || at >= widths.Count) continue;
            var width = reader.Resolve(widths[at]) switch
            {
                PdfInteger whole => whole.Value,
                PdfReal real => real.Value,
                _ => 0d,
            };
            if (width <= 0) continue;
            narrowest = Math.Min(narrowest, width);
            widest = Math.Max(widest, width);
        }
        return widest <= 0 || widest - narrowest <= widest * DigitWidthSpread;
    }
}
