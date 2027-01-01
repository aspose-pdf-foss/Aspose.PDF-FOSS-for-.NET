using System.Runtime.CompilerServices;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextAbsorber
{
    // Per ToUnicode map: the map with the right-to-left texts of several characters turned round.
    private static readonly ConditionalWeakTable<Dictionary<int, string>, Dictionary<int, string>> _drawnOrderMaps = new();

    /// <summary>
    /// The text of a shown string in the order it is drawn, left to right. A map gives a glyph of several
    /// right-to-left characters - the word Allah, a Hebrew letter with its point - in reading order, while the
    /// glyphs beside it stand in drawing order: with such a text turned round, turning the whole run (or row)
    /// character by character gives every glyph's characters back in the order of the map. Always as long as
    /// <paramref name="decoded"/>, the same string read as it is mapped.
    /// </summary>
    internal static string InDrawnOrder(string decoded, byte[] bytes, Dictionary<int, string>? toUnicode,
        PdfDictionary? fontDict, PdfReader reader, bool foldNbsp)
    {
        if (decoded.Length < 2 || !BidiReorderer.ContainsRtl(decoded)) return decoded;
        if (DrawnOrderMapOf(toUnicode) is not { } drawnMap) return decoded;
        var drawn = DecodeStringPublic(bytes, drawnMap, fontDict, reader, foldNbsp);
        return drawn.Length == decoded.Length ? drawn : decoded;
    }

    /// <summary>The map a string is read by in drawing order; null where the font's own map reads it so.</summary>
    private static Dictionary<int, string>? DrawnOrderMapOf(Dictionary<int, string>? toUnicode)
    {
        if (toUnicode is null) return null;
        var drawnMap = _drawnOrderMaps.GetValue(toUnicode, DrawnOrderMap);
        return ReferenceEquals(drawnMap, toUnicode) ? null : drawnMap;
    }

    /// <summary>The map itself where no glyph of it stands for several right-to-left characters.</summary>
    private static Dictionary<int, string> DrawnOrderMap(Dictionary<int, string> map)
    {
        if (!map.Values.Any(IsRtlCluster)) return map;
        return map.ToDictionary(entry => entry.Key, entry => IsRtlCluster(entry.Value) ? Reversed(entry.Value) : entry.Value);
    }

    private static bool IsRtlCluster(string text) => text.Length > 1 && text.All(BidiReorderer.IsRtlChar);

    private static string Reversed(string text)
    {
        var characters = text.ToCharArray();
        Array.Reverse(characters);
        return new string(characters);
    }

    /// <summary>Whether a span's /ActualText holds a replacement character: its producer did not know the text either,
    /// and the glyphs say more.</summary>
    internal static bool StatesNothing(string actualText) => actualText.IndexOf('\uFFFD') >= 0;

    /// <summary>A run's text for the extraction: a purely right-to-left run is turned from drawing to reading order,
    /// any other stays as it is mapped - its text in drawing order is then kept beside it for the row rebuild.</summary>
    private static string ReadRun(string decoded, string drawn) => IsPureRtlRun(decoded) ? Reversed(drawn) : decoded;
}
