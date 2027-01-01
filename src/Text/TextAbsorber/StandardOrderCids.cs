using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextAbsorber
{
    // Digits and letters whose widths a font states before its CIDs count as the standard order's.
    private const int StandardOrderDigitsLeast = 4;
    private const int StandardOrderLettersLeast = 10;
    private const int CapitalAGlyphIndex = 36;
    private const int SmallZGlyphIndex = 93;
    private const string IdentityOrdering = "Identity";

    /// <summary>Reads the CIDs of an identity-encoded font that has no character map anywhere - no /ToUnicode, a
    /// program with no cmap (a CID-keyed CFF cut from a TrueType face keeps that face's glyph ids as its CIDs), no
    /// installed face proven to be its own - by the standard order a TrueType face keeps its first glyphs in: 3 the
    /// space, 19 to 28 the digits, 36 the letter A (see <see cref="GlyphIndexDifferences"/>, the same reading of a
    /// simple font). Only when the font's /W bears the reading out: the space, letters, and digits which all share
    /// one width, as a face's figures do. A font whose CIDs are another numbering - a subset renumbered, character
    /// codes kept as CIDs - states no such widths there and keeps its codes. Adds nothing otherwise.</summary>
    private static void AddStandardOrderCids(PdfDictionary descendant, PdfReader reader, Dictionary<int, int> map)
    {
        if (descendant.Get("CIDToGIDMap") is { } cidToGid && reader.Resolve(cidToGid) is not PdfName) return;
        if (reader.ResolveDict(descendant.Get("CIDSystemInfo")) is { } system
            && (reader.Resolve(system.Get("Ordering")) switch { PdfString s => s.ToText(), PdfName n => n.Value, _ => IdentityOrdering }) != IdentityOrdering)
            return;
        var widths = TrueTypeAdvances.CidWidths(reader.Resolve(descendant.Get("W")) as PdfArray, reader);
        if (!widths.ContainsKey(FirstShownGlyphIndex)) return;
        var letters = 0;
        for (var cid = CapitalAGlyphIndex; cid <= SmallZGlyphIndex; cid++)
            if (widths.ContainsKey(cid) && TrueTypeParser.MacGlyphNames[cid].Length == 1) letters++;
        int digits = 0;
        double narrowest = double.MaxValue, widest = 0;
        for (var cid = DigitZeroGlyphIndex; cid <= DigitNineGlyphIndex; cid++)
        {
            if (!widths.TryGetValue(cid, out var width) || width <= 0) continue;
            digits++;
            narrowest = Math.Min(narrowest, width);
            widest = Math.Max(widest, width);
        }
        if (letters < StandardOrderLettersLeast || digits < StandardOrderDigitsLeast || widest - narrowest > widest * DigitWidthSpread) return;
        for (var cid = FirstShownGlyphIndex; cid < TrueTypeParser.MacGlyphNames.Length; cid++)
            if (GlyphNameToUnicode.TryGetValue(TrueTypeParser.MacGlyphNames[cid], out var character) && character.Length > 0)
                map[cid] = char.ConvertToUtf32(character, 0);
    }
}
