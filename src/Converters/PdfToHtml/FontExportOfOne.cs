using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    /// <summary>The program a document embeds for <paramref name="font"/> as a TrueType file a consumer of Unicode text
    /// can use: a TrueType program with a Unicode character map added from the PDF's own mapping where it has none, a
    /// bare CFF or a Type 1 program converted to TrueType outlines, each with the tables a font loader asks for. Null
    /// when the font embeds no program, or one that does not convert (an OpenType program of CFF outlines).</summary>
    internal static byte[]? UnicodeTrueTypeOf(PdfDictionary font, PdfReader reader)
    {
        var ttf = GetEmbeddedTtf(font, reader) ?? GetEmbeddedOpenType(font, reader);
        if (ttf is not null && font.GetName("Subtype") is "Type0" or "TrueType") ttf = EnsureUnicodeCmap(ttf, font, reader) ?? ttf;
        if (ttf is null && GetEmbeddedBareCff(font, reader) is { } cff)
        {
            var simple = font.GetName("Subtype") != "Type0";
            try
            {
                ttf = Text.CffToTrueType.Convert(cff, simple ? EncodedGlyphNames(font, reader) : null, simple ? SingleCharToUnicode(font, reader) : null);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                ttf = null;
            }
            if (ttf is not null && !simple)
                ttf = EnsureUnicodeCmap(ttf, font, reader, Text.CffGlyphSource.TryLoad(cff) is { IsCidKeyed: true } program ? program.CidToGid : null) ?? ttf;
        }
        if (ttf is null && GetEmbeddedType1(font, reader) is { } type1)
        {
            try
            {
                ttf = Text.CffToTrueType.ConvertType1(type1.Data, type1.Length1, type1.Length2, RawDifferencesNames(font, reader), SingleCharToUnicode(font, reader));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                ttf = null;
            }
        }
        // (TrueType outlines only: an "OTTO" program draws with CFF outlines)
        const int trueTypeVersion = 0x00010000, appleTrueType = 0x74727565;
        if (ttf is not { Length: >= 4 } || ((ttf[0] << 24) | (ttf[1] << 16) | (ttf[2] << 8) | ttf[3]) is not (trueTypeVersion or appleTrueType)) return null;
        // (and what Windows asks of a face a document carries: the version number, a map for its platform, a stated coverage)
        ttf = Text.CffToTrueType.WithAWindowsCharacterMap(Text.CffToTrueType.MakeShippable(ttf));
        return Text.CffToTrueType.UnderTheTrueTypeVersion(Text.CffToTrueType.StatingLatinCoverage(ttf));
    }
}
