using System.Collections.Generic;
using System.Linq;
using Aspose.Pdf.Core;
using Aspose.Pdf.Text;

namespace Aspose.Pdf.Converters.PsToPdf;

/// <summary>
/// The PDF font a downloaded CID font is written as: a Type 0 font over a CIDFontType2 whose program is the TrueType
/// put together from the font's <c>sfnts</c> and glyph directory, shown by glyph id (Identity-H, the identity
/// CID-to-glyph map). The program grows while the page is drawn, so the font is refreshed with each growth; the
/// document is written only once the whole program has run, and carries the last state. A font that states the text
/// of its glyphs carries it as a ToUnicode map of the glyph ids.
/// </summary>
internal static class PsCidFontType2
{
    /// <summary>The Type 0 font over <paramref name="ttf"/>, with a width for every glyph in <paramref name="gids"/>
    /// and the text of each glyph in <paramref name="text"/>.</summary>
    public static PdfDictionary Build(string? name, byte[] ttf, PsFontProgram program, IEnumerable<int> gids,
        Dictionary<int, string>? text = null)
    {
        var baseFont = Type0FontEmbedder.GenerateSubsetTag() + "+" + BaseFontName(name);
        var (ascent, descent, flags, _) = FontRepository.ReadTtfMetrics(ttf);
        var descriptor = new PdfDictionary();
        descriptor.Set("Type", new PdfName("FontDescriptor"));
        descriptor.Set("FontName", new PdfName(baseFont));
        descriptor.Set("Flags", new PdfInteger(flags | SymbolicFlag));
        descriptor.Set("Ascent", new PdfInteger(ascent));
        descriptor.Set("Descent", new PdfInteger(descent));
        descriptor.Set("ItalicAngle", new PdfInteger(0));
        descriptor.Set("CapHeight", new PdfInteger(ascent));
        descriptor.Set("StemV", new PdfInteger(DefaultStemV));
        descriptor.Set("FontBBox", new PdfArray(new List<PdfObject>
        {
            new PdfInteger(0), new PdfInteger(descent), new PdfInteger((long)PsFontProgram.PdfUnitsPerEm), new PdfInteger(ascent),
        }));
        FontDescriptorFacts.Apply(descriptor, ttf, flags);

        var cidFont = new PdfDictionary();
        cidFont.Set("Type", new PdfName("Font"));
        cidFont.Set("Subtype", new PdfName("CIDFontType2"));
        cidFont.Set("BaseFont", new PdfName(baseFont));
        var systemInfo = new PdfDictionary();
        systemInfo.Set("Registry", new PdfString(System.Text.Encoding.ASCII.GetBytes("Adobe")));
        systemInfo.Set("Ordering", new PdfString(System.Text.Encoding.ASCII.GetBytes("Identity")));
        systemInfo.Set("Supplement", new PdfInteger(0));
        cidFont.Set("CIDSystemInfo", systemInfo);
        cidFont.Set("FontDescriptor", descriptor);
        cidFont.Set("DW", new PdfInteger((long)PsFontProgram.PdfUnitsPerEm));
        cidFont.Set("CIDToGIDMap", new PdfName("Identity"));

        var type0 = new PdfDictionary();
        type0.Set("Type", new PdfName("Font"));
        type0.Set("Subtype", new PdfName("Type0"));
        type0.Set("BaseFont", new PdfName(baseFont));
        type0.Set("Encoding", new PdfName("Identity-H"));
        type0.Set("DescendantFonts", new PdfArray(new List<PdfObject> { cidFont }));
        Refresh(type0, ttf, program, gids, text);
        return type0;
    }

    /// <summary>Give a font built by <see cref="Build"/> the program as it stands now, the widths of its glyphs and,
    /// when known, their text.</summary>
    public static void Refresh(PdfDictionary type0, byte[] ttf, PsFontProgram program, IEnumerable<int> gids,
        Dictionary<int, string>? text = null)
    {
        if (type0.Get("DescendantFonts") is not PdfArray descendants || descendants.Count == 0
            || descendants[0] is not PdfDictionary cidFont || cidFont.Get("FontDescriptor") is not PdfDictionary descriptor)
            return;
        var file = new PdfStream(new PdfDictionary(), ttf);
        file.Dict.Set("Length1", new PdfInteger(ttf.Length));
        descriptor.Set("FontFile2", file);
        cidFont.Set("W", Widths(program, gids));
        if (text is { Count: > 0 })
            type0.Set("ToUnicode", new PdfStream(new PdfDictionary(), Document.ToUnicodeCMap(text, CodeBytes)));
    }

    /// <summary>The /W array: runs of consecutive glyph ids, each run its first id and the widths in turn.</summary>
    private static PdfArray Widths(PsFontProgram program, IEnumerable<int> gids)
    {
        var w = new List<PdfObject>();
        var sorted = gids.Where(g => g >= 0).Distinct().OrderBy(g => g).ToList();
        for (var k = 0; k < sorted.Count;)
        {
            var run = new List<PdfObject>();
            var start = sorted[k];
            while (k < sorted.Count && sorted[k] == start + run.Count)
                run.Add(new PdfInteger((long)System.Math.Round(program.WidthAtGlyph(sorted[k++]))));
            w.Add(new PdfInteger(start));
            w.Add(new PdfArray(run));
        }
        return new PdfArray(w);
    }

    /// <summary>The font name as a PDF name: the CID font's name with the characters a name cannot carry dropped.</summary>
    private static string BaseFontName(string? name)
    {
        var clean = new string((name ?? "CIDFont").Where(c => c > ' ' && c < (char)127 && c is not ('/' or '[' or ']' or '(' or ')' or '<' or '>' or '{' or '}' or '%' or '#')).ToArray());
        return clean.Length > 0 ? clean : "CIDFont";
    }

    private const int SymbolicFlag = 4;
    private const int CodeBytes = 2;
    private const int DefaultStemV = 80;
}
