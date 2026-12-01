using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

/// <summary>
/// The words a font shows in a document: its codes from left to right on the page, a word ending where
/// the font shows a glyph with no ink, where another font or another line takes over, and
/// where the next glyph does not touch the last - whichever way the line is drawn. Read
/// from the content of the pages, and of the forms they draw, that hold the font.
/// </summary>
internal static class GlyphShapeUsage
{
    // Pages that hold the font read for its words: the first few show its letters often enough.
    private const int MaxPages = 20;
    private const int MaxFormDepth = 4;
    // Two glyphs touch when the one starts within this part of an em of where the other ends.
    private const double TouchEm = 0.15;

    public static List<byte[]> Words(PdfDictionary fontDict, PdfReader reader, ICollection<byte> blanks)
    {
        var words = new List<byte[]>();
        try
        {
            var pages = new List<(PdfDictionary Page, PdfDictionary? Resources)>();
            CollectPages(reader.ResolveDict(reader.Catalog.Get("Pages")), null, reader, pages, new HashSet<PdfDictionary>());
            var read = 0;
            foreach (var (page, resources) in pages)
            {
                if (read == MaxPages) break;
                if (Read(ContentOf(page.Get("Contents"), reader), resources, fontDict, reader, blanks, words, new HashSet<PdfStream>(), 0)) read++;
            }
        }
        catch
        {
            // Damaged content: the words read so far are all there is.
        }
        return words;
    }

    private static void CollectPages(PdfDictionary? node, PdfDictionary? inherited, PdfReader reader,
        List<(PdfDictionary, PdfDictionary?)> pages, HashSet<PdfDictionary> seen)
    {
        if (node is null || !seen.Add(node)) return;
        var resources = reader.ResolveDict(node.Get("Resources")) ?? inherited;
        if (reader.ResolveArray(node.Get("Kids")) is not { } kids)
        {
            pages.Add((node, resources));
            return;
        }
        foreach (var kid in kids) CollectPages(reader.ResolveDict(kid), resources, reader, pages, seen);
    }

    private static byte[] ContentOf(PdfObject? contents, PdfReader reader)
    {
        if (reader.ResolveStream(contents) is { } stream) return reader.DecodeStream(stream);
        if (reader.ResolveArray(contents) is not { } parts) return System.Array.Empty<byte>();
        var all = new List<byte>();
        foreach (var part in parts)
        {
            if (reader.ResolveStream(part) is not { } piece) continue;
            all.AddRange(reader.DecodeStream(piece));
            all.Add((byte)'\n');
        }
        return all.ToArray();
    }

    /// <summary>The font's words in one content stream and the forms it draws; whether the font is among its resources.</summary>
    private static bool Read(byte[] content, PdfDictionary? resources, PdfDictionary fontDict, PdfReader reader,
        ICollection<byte> blanks, List<byte[]> words, HashSet<PdfStream> forms, int depth)
    {
        if (resources is null || content.Length == 0) return false;
        var fonts = new Dictionary<string, PdfDictionary>();
        var names = new HashSet<string>();
        if (reader.ResolveDict(resources.Get("Font")) is { } fontRes)
        {
            foreach (var key in fontRes.Keys)
            {
                if (reader.ResolveDict(fontRes.Get(key)) is not { } dict) continue;
                fonts[key] = dict;
                if (ReferenceEquals(dict, fontDict)) names.Add(key);
            }
        }
        var holds = names.Count > 0;
        if (holds) ReadWords(content, fonts, names, reader, blanks, words);
        if (depth == MaxFormDepth || reader.ResolveDict(resources.Get("XObject")) is not { } xobjects) return holds;
        foreach (var key in xobjects.Keys)
        {
            if (reader.ResolveStream(xobjects.Get(key)) is not { } form || form.Dict.GetName("Subtype") != "Form" || !forms.Add(form)) continue;
            var formResources = reader.ResolveDict(form.Dict.Get("Resources")) ?? resources;
            holds |= Read(reader.DecodeStream(form), formResources, fontDict, reader, blanks, words, forms, depth + 1);
        }
        return holds;
    }

    private static void ReadWords(byte[] content, Dictionary<string, PdfDictionary> fonts, HashSet<string> names,
        PdfReader reader, ICollection<byte> blanks, List<byte[]> words)
    {
        var parser = new ContentStreamParser(reader);
        var word = new List<(double X, byte Code)>();
        void Close()
        {
            if (word.Count > 0) words.Add(word.OrderBy(glyph => glyph.X).Select(glyph => glyph.Code).ToArray());
            word.Clear();
        }
        (double X, double Y) start = default, lastStart = default, lastEnd = default;
        var shown = System.Array.Empty<byte>();
        var em = 0.0;
        parser.OnTextShown += (_, bytes, state) => { start = state.GetTextPosition(); shown = bytes; em = state.GetEffectiveFontSize(); };
        parser.OnTextShownEnd += state =>
        {
            (double X, double Y) end = state.GetTextPosition();
            var touch = TouchEm * System.Math.Abs(em);
            var touches = System.Math.Abs(start.Y - lastStart.Y) <= touch
                && (System.Math.Abs(start.X - lastEnd.X) <= touch || System.Math.Abs(end.X - lastStart.X) <= touch);
            if (state.FontName is null || !names.Contains(state.FontName) || !touches) Close();
            if (state.FontName is not null && names.Contains(state.FontName))
            {
                for (var i = 0; i < shown.Length; i++)
                {
                    if (blanks.Contains(shown[i])) Close();
                    else word.Add((start.X + (end.X - start.X) * i / shown.Length, shown[i]));
                }
            }
            (lastStart, lastEnd) = (start, end);
        };
        parser.Parse(content, fonts);
        Close();
    }
}
