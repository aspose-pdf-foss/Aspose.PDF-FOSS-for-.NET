using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.Text;

namespace Aspose.Pdf;

public sealed partial class Document
{
    private const string IdentityHorizontal = "Identity-H";
    private const string IdentityVertical = "Identity-V";
    private const string VerticalCMapSuffix = "-V";
    private const string HorizontalCMapSuffix = "-H";
    private const string Ucs2HorizontalSuffix = "-UCS2-H";
    private const int BmpSize = 0x10000;
    private const int SurrogateFirst = 0xD800;
    private const int SurrogateLast = 0xDFFF;
    private const int RangesPerCMapBlock = 100;
    private const int CodesPerLeadByte = 0x100;

    /// <summary>True when <paramref name="encoding"/> is a predefined CMap whose two-byte codes are the
    /// characters themselves (UniGB-UTF16-H, UniJIS-UCS2-V and their kin).</summary>
    private static bool IsUnicodeCMap(string? encoding) =>
        encoding is not null && encoding.StartsWith("Uni", StringComparison.Ordinal)
        && (encoding.Contains("-UCS2-") || encoding.Contains("-UTF16-"));

    /// <summary>
    /// A composite font this session gave a system face, declared with a Unicode CMap, is
    /// restated over Identity-H or Identity-V: its two-byte codes are characters, so they stay
    /// as they are in the content, become the CIDs, and reach the face's glyphs through a map
    /// built from the face's own character table (a vertical font through the face's vertical
    /// forms). What the font shows can then be told from what it does not - the program is cut
    /// to it - and no reader needs the CMap's table to draw it. The widths the page was laid
    /// out against are kept, restated by character. A font that shows a character beyond the
    /// basic plane is left as it is (Identity reads its surrogate pair as two codes), and so,
    /// unless <paramref name="everyUnicodeCMap"/> is set, is one under a CMap the library has
    /// the table of.
    /// </summary>
    private void RestateUnicodeCMapFonts(bool everyUnicodeCMap)
    {
        var groups = new Dictionary<PdfDictionary, List<PdfDictionary>>(ReferenceEqualityComparer.Instance);
        foreach (var (_, font, _) in DocumentFonts())
        {
            if (font.GetName("Subtype") != "Type0" || DescendantOf(font) is not { } cidFont) continue;
            if (!groups.TryGetValue(cidFont, out var members)) groups[cidFont] = members = new List<PdfDictionary>();
            members.Add(font);
        }

        Dictionary<PdfDictionary, HashSet<int>>? shown = null;
        PdfIndirectRef? toUnicode = null;
        var replaced = new HashSet<int>();
        foreach (var (cidFont, members) in groups)
        {
            if (NewlyEmbeddedFace(cidFont) is not { } face) continue;
            var restated = members.FindAll(font => font.GetName("Encoding") is { } encoding && IsUnicodeCMap(encoding)
                && (everyUnicodeCMap || PredefinedCMap.TryGet(encoding) is null)
                && !ShowsSurrogate(shown ??= ShownCodesByFont(), font));
            if (restated.Count == 0 || OrderingOf(cidFont) is not { } ordering || AdobeCidTables.MaxCid(ordering) <= 0)
                continue;

            var original = CopyOf(cidFont);
            if (cidFont.Get("CIDToGIDMap") is PdfIndirectRef byRegistryCid) replaced.Add(byRegistryCid.ObjectNumber);
            var maps = new Dictionary<bool, PdfIndirectRef>();
            for (var i = 0; i < restated.Count; i++)
            {
                var font = restated[i];
                var encoding = font.GetName("Encoding")!;
                var vertical = encoding.EndsWith(VerticalCMapSuffix, StringComparison.Ordinal);
                // The CIDFont is restated where it stands when every font that draws with it is;
                // a font left on the CMap keeps the CIDFont it had.
                var target = i == 0 && restated.Count == members.Count ? cidFont : CopyOf(original);
                if (!maps.TryGetValue(vertical, out var map))
                    maps[vertical] = map = NewStream(CharacterToGlyphMap(face, vertical));
                target.Set("CIDSystemInfo", IdentityCidSystemInfo());
                target.Set("CIDToGIDMap", map);
                target.Remove("W2");
                if (WidthsByCharacter(original, ordering, encoding) is { Count: > 0 } widths) target.Set("W", widths);
                else target.Remove("W");
                if (!ReferenceEquals(target, cidFont))
                {
                    var number = AllocateObjectNumber();
                    AddNewObject(number, target, registerOverlay: true);
                    var descendants = new PdfArray();
                    descendants.Add(new PdfIndirectRef(number, 0));
                    font.Set("DescendantFonts", descendants);
                }
                font.Set("Encoding", new PdfName(vertical ? IdentityVertical : IdentityHorizontal));
                if (font.Get("ToUnicode") is null)
                    font.Set("ToUnicode", toUnicode ??= NewStream(Encoding.ASCII.GetBytes(CodeIsCharacterCMap())));
            }
        }

        // A map by registry CID the embedding wrote for a font now restated goes, unless a
        // CIDFont left on its CMap still reads it.
        foreach (var (_, font, _) in DocumentFonts())
            if (font.GetName("Subtype") == "Type0" && DescendantOf(font)?.Get("CIDToGIDMap") is PdfIndirectRef kept)
                replaced.Remove(kept.ObjectNumber);
        _newObjects.RemoveAll(pending => replaced.Contains(pending.Item1));
    }

    private PdfIndirectRef NewStream(byte[] data)
    {
        var number = AllocateObjectNumber();
        AddNewObject(number, new PdfStream(new PdfDictionary(), data), registerOverlay: true);
        return new PdfIndirectRef(number, 0);
    }

    private static PdfDictionary CopyOf(PdfDictionary dictionary)
    {
        var copy = new PdfDictionary();
        foreach (var key in dictionary.Keys.ToArray()) copy.Set(key, dictionary.Get(key)!);
        return copy;
    }

    private static PdfDictionary IdentityCidSystemInfo()
    {
        var info = new PdfDictionary();
        info.Set("Registry", new PdfString(Encoding.ASCII.GetBytes("Adobe")));
        info.Set("Ordering", new PdfString(Encoding.ASCII.GetBytes("Identity")));
        info.Set("Supplement", new PdfInteger(0));
        return info;
    }

    private string? OrderingOf(PdfDictionary cidFont) =>
        _reader.ResolveDict(cidFont.Get("CIDSystemInfo"))?.Get("Ordering") switch
        {
            PdfString s => s.ToText(),
            PdfName n => n.Value,
            _ => null,
        };

    /// <summary>The TrueType program of <paramref name="cidFont"/> when this session embedded it
    /// (it is not written yet); null for a program the source carries, or none.</summary>
    private byte[]? NewlyEmbeddedFace(PdfDictionary cidFont)
    {
        if (cidFont.GetName("Subtype") != "CIDFontType2") return null;
        if (_reader.ResolveDict(cidFont.Get("FontDescriptor"))?.Get("FontFile2") is not PdfIndirectRef program
            || _reader.ResolveStream(program) is not null
            || ResolvePendingStream(program.ObjectNumber) is not { } pending) return null;
        try { return _reader.DecodeStream(pending); }
        catch { return null; }
    }

    /// <summary>The codes each font of the document shows, by font dictionary.</summary>
    private Dictionary<PdfDictionary, HashSet<int>> ShownCodesByFont()
    {
        var byFont = new Dictionary<PdfDictionary, HashSet<int>>(ReferenceEqualityComparer.Instance);
        var byNumber = Optimization.FontSubsetter.CollectUsedGlyphs(_reader, byFont);
        foreach (var (number, codes) in byNumber)
            if (_reader.Resolve(new PdfIndirectRef(number, 0)) is PdfDictionary font)
                byFont[font] = codes;
        return byFont;
    }

    private static bool ShowsSurrogate(Dictionary<PdfDictionary, HashSet<int>> shown, PdfDictionary font) =>
        shown.TryGetValue(font, out var codes) && codes.Any(code => code is >= SurrogateFirst and <= SurrogateLast);

    /// <summary>The big-endian glyph id of every character of the basic plane in
    /// <paramref name="face"/>: a CIDToGIDMap for CIDs that are characters.</summary>
    private static byte[] CharacterToGlyphMap(byte[] face, bool vertical)
    {
        var parser = new TrueTypeParser(face);
        parser.Parse();
        var outlines = vertical ? new GlyphOutlineParser(face) : null;
        var map = new byte[BmpSize * BytesPerGlyphId];
        foreach (var (character, glyph) in parser.CMap)
        {
            if (character is < 0 or >= BmpSize || glyph is <= 0 or > ushort.MaxValue) continue;
            var drawn = outlines is null ? glyph : outlines.VerticalForm(glyph);
            map[character * BytesPerGlyphId] = (byte)(drawn >> BitsPerByte);
            map[character * BytesPerGlyphId + 1] = (byte)drawn;
        }
        return map;
    }

    /// <summary>The /W of <paramref name="cidFont"/> restated by character: each character takes
    /// the width stated for the CID the collection gives it - by the table of the collection's
    /// UCS-2 CMap where the library has it, else by the collection's character of each CID.
    /// Runs of characters with one width are written as ranges.</summary>
    private PdfArray WidthsByCharacter(PdfDictionary cidFont, string ordering, string encoding)
    {
        var result = new PdfArray();
        var stated = TrueTypeAdvances.CidWidths(_reader.Resolve(cidFont.Get("W")) as PdfArray, _reader);
        if (stated.Count == 0) return result;
        var family = encoding[..encoding.IndexOf('-')];
        var table = PredefinedCMap.TryGet(family + Ucs2HorizontalSuffix);
        int runFirst = -1, runLast = -1;
        var runWidth = 0.0;
        void Flush()
        {
            if (runFirst < 0) return;
            result.Add(new PdfInteger(runFirst));
            result.Add(new PdfInteger(runLast));
            result.Add(Math.Abs(runWidth - Math.Round(runWidth)) < 1e-6
                ? new PdfInteger((long)Math.Round(runWidth)) : new PdfReal(runWidth));
            runFirst = -1;
        }
        for (var character = 0; character < BmpSize; character++)
        {
            if (character is >= SurrogateFirst and <= SurrogateLast) continue;
            var cid = table?.Cid(character) ?? 0;
            if (cid == 0) cid = AdobeCidTables.UnicodeToCid(ordering, character) ?? 0;
            if (cid == 0 || !stated.TryGetValue(cid, out var width))
            {
                Flush();
                continue;
            }
            if (runFirst >= 0 && runLast == character - 1 && runWidth.Equals(width))
            {
                runLast = character;
                continue;
            }
            Flush();
            runFirst = runLast = character;
            runWidth = width;
        }
        Flush();
        return result;
    }

    /// <summary>A ToUnicode CMap for two-byte codes that are the characters they show. A range
    /// stays within one lead byte (ISO 32000-1 9.10.3).</summary>
    private static string CodeIsCharacterCMap()
    {
        var text = new StringBuilder();
        text.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n");
        text.Append("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n");
        text.Append("/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n");
        text.Append("1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        var leads = new List<int>();
        for (var lead = 0; lead < CodesPerLeadByte; lead++)
            if (lead < SurrogateFirst >> BitsPerByte || lead > SurrogateLast >> BitsPerByte) leads.Add(lead);
        for (var at = 0; at < leads.Count; at += RangesPerCMapBlock)
        {
            var count = Math.Min(RangesPerCMapBlock, leads.Count - at);
            text.Append(count).Append(" beginbfrange\n");
            for (var k = at; k < at + count; k++)
                text.Append($"<{leads[k]:X2}00> <{leads[k]:X2}FF> <{leads[k]:X2}00>\n");
            text.Append("endbfrange\n");
        }
        text.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return text.ToString();
    }
}
