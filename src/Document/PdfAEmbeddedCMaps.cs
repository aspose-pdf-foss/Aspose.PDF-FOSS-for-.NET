using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.Text;

namespace Aspose.Pdf;

public sealed partial class Document
{
    private const int VerticalWritingMode = 1;

    /// <summary>
    /// ISO 19005-1 clause 6.3.3.3: every CMap a file uses is embedded, Identity-H and Identity-V
    /// apart - a predefined name alone will not do in part 1. A composite font declared with a
    /// predefined CMap the library has the table of is given that CMap as a stream, its writing
    /// mode stated alike in the stream's dictionary and in its CMap file. A vertical CMap is
    /// written from its horizontal table, under a name that says so, and the glyphs of the face this conversion embedded
    /// are turned to their vertical forms through the face's own substitutions - so only a font
    /// whose program is new is restated that way; one the source embedded keeps its name and
    /// stays reported.
    /// </summary>
    private void EmbedPredefinedCMaps(PdfFormatConversionOptions options)
    {
        var streams = new Dictionary<string, PdfIndirectRef>(StringComparer.Ordinal);
        var verticalFonts = new Dictionary<PdfDictionary, PdfIndirectRef>(ReferenceEqualityComparer.Instance);
        foreach (var (objectNumber, font, pageNumber) in DocumentFonts())
        {
            if (font.GetName("Subtype") != "Type0" || font.GetName("Encoding") is not { } name
                || name is IdentityHorizontal or IdentityVertical || DescendantOf(font) is not { } cidFont) continue;
            var vertical = name.EndsWith(VerticalCMapSuffix, StringComparison.Ordinal);
            var written = vertical
                ? name[..^VerticalCMapSuffix.Length] + HorizontalCMapSuffix + PredefinedCMap.VerticalCopySuffix
                : name;
            var table = PredefinedCMap.TryGet(vertical ? written[..^PredefinedCMap.VerticalCopySuffix.Length] : name);
            if (table is null) continue;
            if (vertical)
            {
                if (!verticalFonts.TryGetValue(cidFont, out var upright))
                {
                    if (VerticalCidFont(cidFont) is not { } made) continue;
                    verticalFonts[cidFont] = upright = made;
                }
                var descendants = new PdfArray();
                descendants.Add(upright);
                font.Set("DescendantFonts", descendants);
            }
            if (!streams.TryGetValue(written, out var stream))
                streams[written] = stream = CMapStream(table, written, cidFont, vertical);
            font.Set("Encoding", stream);
            options.ConversionLog.Add(new Optimization.PdfAViolation
            {
                Rule = "FontCMapEmbedding",
                Clause = "6.3.3.3",
                Description = $"CMap '{name}' of font '{font.GetName("BaseFont") ?? "Unknown"}' is not embedded",
                PageNumber = pageNumber,
                ObjectId = objectNumber == 0 ? null : objectNumber.ToString(),
            });
        }
    }

    private PdfIndirectRef CMapStream(PredefinedCMap table, string name, PdfDictionary cidFont, bool vertical)
    {
        var info = _reader.ResolveDict(cidFont.Get("CIDSystemInfo"));
        string Stated(string key, string fallback) => info?.Get(key) switch
        {
            PdfString s => s.ToText(),
            PdfName n => n.Value,
            _ => fallback,
        };
        var registry = Stated("Registry", "Adobe");
        var ordering = Stated("Ordering", "Identity");
        var supplement = (int)(info?.GetInt("Supplement") ?? 0);
        var mode = vertical ? VerticalWritingMode : 0;

        var dictionary = new PdfDictionary();
        dictionary.Set("Type", new PdfName("CMap"));
        dictionary.Set("CMapName", new PdfName(name));
        var collection = new PdfDictionary();
        collection.Set("Registry", new PdfString(Encoding.ASCII.GetBytes(registry)));
        collection.Set("Ordering", new PdfString(Encoding.ASCII.GetBytes(ordering)));
        collection.Set("Supplement", new PdfInteger(supplement));
        dictionary.Set("CIDSystemInfo", collection);
        dictionary.Set("WMode", new PdfInteger(mode));
        var number = AllocateObjectNumber();
        AddNewObject(number, new PdfStream(dictionary,
            Encoding.ASCII.GetBytes(table.Program(name, registry, ordering, supplement, mode))), registerOverlay: true);
        return new PdfIndirectRef(number, 0);
    }

    /// <summary>A copy of <paramref name="cidFont"/> whose CID-to-glyph map leads to the vertical
    /// forms of the face this session embedded in it; null when its program is not new, or its
    /// map cannot be read.</summary>
    private PdfIndirectRef? VerticalCidFont(PdfDictionary cidFont)
    {
        if (NewlyEmbeddedFace(cidFont) is not { } face
            || cidFont.Get("CIDToGIDMap") is not PdfIndirectRef mapRef
            || (_reader.ResolveStream(mapRef) ?? ResolvePendingStream(mapRef.ObjectNumber)) is not { } mapStream) return null;
        byte[] map;
        try { map = (byte[])_reader.DecodeStream(mapStream).Clone(); }
        catch { return null; }
        var outlines = new GlyphOutlineParser(face);
        for (var at = 0; at + 1 < map.Length; at += BytesPerGlyphId)
        {
            var glyph = (map[at] << BitsPerByte) | map[at + 1];
            if (glyph == 0) continue;
            var drawn = outlines.VerticalForm(glyph);
            map[at] = (byte)(drawn >> BitsPerByte);
            map[at + 1] = (byte)drawn;
        }
        var copy = CopyOf(cidFont);
        copy.Set("CIDToGIDMap", NewStream(map));
        var number = AllocateObjectNumber();
        AddNewObject(number, copy, registerOverlay: true);
        return new PdfIndirectRef(number, 0);
    }
}
