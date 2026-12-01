using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>
/// A PostScript job that brings its own TrueType font as a base font of type 42: the program in <c>sfnts</c> - whole,
/// or, the way a printer driver sends it, every table but the outlines with the glyphs delivered one by one into a
/// <c>GlyphDirectory</c> - shown through the font's encoding and <c>CharStrings</c>. The face is the minimal test face,
/// whose glyph for a printable ASCII character c is c - 31.
/// </summary>
public class PsToPdfType42FontTests
{
    private const int FirstChar = 32;
    private const int GlyphOfH = 'H' - FirstChar + 1;
    private const int GlyphOfI = 'i' - FirstChar + 1;
    private const int WideAdvance = 800;
    private const int FontSize = 20;

    [Fact]
    public void GlyphsADriverDeliversOneByOneShowTheTextItStatesForThem()
    {
        var job = Job(DownloadedFont() + Deliver("F42", (GlyphOfH, "g41", "0048"), (GlyphOfI, "g74", "0069"))
            + Show("F42", "<0102>"));

        using var doc = Load(job);

        Assert.Equal("Hi", PageText(doc));
        var font = doc.Pages[1].Resources.Fonts.Single();
        Assert.True(font.IsEmbedded);
    }

    [Fact]
    public void GlyphsAdvanceByTheProgramsOwnWidthsPastAPaddedString()
    {
        // Every sfnts string ends in a pad byte; read as part of the program, the pads would shift each table after
        // the first string, and the advances with them.
        // The i is set ten widths of the H to the right of the margin, a width the program measures.
        var placed = "/F42 findfont " + FontSize + " scalefont setfont <01> stringwidth pop " + Spread + " mul " + Margin
            + " add 600 moveto <02> show\n";
        var job = Job(DownloadedFont() + Deliver("F42", (GlyphOfH, "g41", "0048"), (GlyphOfI, "g74", "0069")) + placed);

        using var doc = Load(job);

        var i = Fragments(doc).Single(f => f.Text == "i");
        Assert.Equal(Margin + Spread * WideAdvance * FontSize / 1000.0, i.Position!.XIndent, 1);
    }

    private const int Margin = 72;
    private const int Spread = 10;

    [Fact]
    public void AFontCarryingItsWholeProgramIsReadByItsGlyphNames()
    {
        var job = Job(WholeFont() + "/F42 findfont /Encoding get dup 1 /H put dup 2 /i put pop\n" + Show("F42", "<0102>"));

        using var doc = Load(job);

        Assert.Equal("Hi", PageText(doc));
    }

    [Fact]
    public void ACopyOfTheFontShowsGlyphsDeliveredAfterItWasMade()
    {
        // A driver re-encodes the font it defined by copying it under a new name; the glyphs it delivers later go to
        // the original, and the copy shares them.
        var copy = "/F42 findfont dup length dict copy dup /FID undef /F42copy exch definefont pop\n";
        var job = Job(DownloadedFont() + copy + Deliver("F42", (GlyphOfH, "g41", "0048"), (GlyphOfI, "g74", "0069"))
            + Show("F42copy", "<0102>"));

        using var doc = Load(job);

        Assert.Equal("Hi", PageText(doc));
    }

    private static Document Load(string job) =>
        new(new MemoryStream(Encoding.ASCII.GetBytes(job)), new PsLoadOptions());

    private static string PageText(Document doc)
    {
        var absorber = new TextAbsorber();
        doc.Pages[1].Accept(absorber);
        return absorber.Text.Trim();
    }

    private static List<TextFragment> Fragments(Document doc)
    {
        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        return absorber.TextFragments.ToList();
    }

    private static string Job(string body) => "%!PS-Adobe-3.0\n" + body + "showpage\n";

    private static string Show(string font, string codes) =>
        "/" + font + " findfont " + FontSize + " scalefont setfont 72 700 moveto " + codes + " show\n";

    /// <summary>The font as a driver defines it before any glyph is shown: every table but the outlines, whose
    /// directory entries it renames so that nothing reads them, an empty glyph directory, no glyph names.</summary>
    private static string DownloadedFont()
    {
        var tables = FaceTables();
        tables.Remove("glyf");
        tables.Remove("loca");
        var placeholders = new[] { "glyx", "locx" };
        return FontHeader("/GlyphDirectory 8 dict def\n") + "/sfnts [" + Strings(tables, placeholders) + "] def\n"
            + "currentdict end definefont pop\n";
    }

    /// <summary>The font with its whole program, its glyph names those of the letters they draw.</summary>
    private static string WholeFont()
    {
        var names = "/CharStrings 4 dict dup begin /.notdef 0 def /H " + GlyphOfH + " def /i " + GlyphOfI + " def end def\n";
        return FontHeader(names) + "/sfnts [" + Strings(FaceTables(), Array.Empty<string>()) + "] def\n"
            + "currentdict end definefont pop\n";
    }

    private static string FontHeader(string extra) =>
        "/F42 25 dict begin\n/FontName /F42 def\n/FontType 42 def\n/PaintType 0 def\n/FontMatrix [1 0 0 1 0 0] def\n"
        + "/FontBBox [0 -200 500 800] def\n/Encoding 256 array 0 1 255 {1 index exch /.notdef put} for def\n"
        + (extra.Contains("/CharStrings") ? "" : "/CharStrings 8 dict dup begin /.notdef 0 def end def\n")
        + "/FontInfo 2 dict dup begin /GlyphNames2Unicode 8 dict def end def\n" + extra;

    /// <summary>Glyphs delivered as a driver delivers them: the outline into the glyph directory, then the name,
    /// the code and the text of each.</summary>
    private static string Deliver(string font, params (int Gid, string Name, string Text)[] glyphs)
    {
        var outlines = OutlinesOf(FaceTables());
        var sb = new StringBuilder();
        sb.Append('/').Append(font).Append(" findfont /GlyphDirectory get begin\n");
        foreach (var g in glyphs) sb.Append(g.Gid).Append(" <").Append(Hex(outlines[g.Gid])).Append("> def\n");
        sb.Append("end\n/").Append(font).Append(" findfont /CharStrings get begin\n");
        foreach (var g in glyphs) sb.Append('/').Append(g.Name).Append(' ').Append(g.Gid).Append(" def\n");
        sb.Append("end\n/").Append(font).Append(" findfont /Encoding get\n");
        for (var k = 0; k < glyphs.Length; k++) sb.Append("dup ").Append(k + 1).Append(" /").Append(glyphs[k].Name).Append(" put\n");
        sb.Append("pop\n/").Append(font).Append(" findfont /FontInfo get /GlyphNames2Unicode get begin\n");
        foreach (var g in glyphs) sb.Append('/').Append(g.Name).Append(" <").Append(g.Text).Append("> def\n");
        sb.Append("end\n");
        return sb.ToString();
    }

    /// <summary>The minimal face with a wide H.</summary>
    private static Dictionary<string, byte[]> FaceTables()
    {
        var tables = TrueTypeFaceBuilder.Tables(PdfBuilder.BuildMinimalTrueTypeFont());
        tables["hmtx"] = TrueTypeFaceBuilder.Advances(new Dictionary<char, int> { ['H'] = WideAdvance });
        return tables;
    }

    private static Dictionary<int, byte[]> OutlinesOf(Dictionary<string, byte[]> tables)
    {
        var loca = tables["loca"];
        var glyf = tables["glyf"];
        var outlines = new Dictionary<int, byte[]>();
        for (var gid = 0; gid + 1 < loca.Length / 4; gid++)
        {
            var start = Read32(loca, gid * 4);
            var end = Read32(loca, gid * 4 + 4);
            outlines[gid] = glyf.Skip(start).Take(end - start).ToArray();
        }
        return outlines;
    }

    /// <summary>The sfnts strings as a driver writes them: the header and directory, then one string per table in
    /// tag order, each table at the offset the directory names with no alignment between them, and every string
    /// ending in one byte that pads it to an odd length. The <paramref name="placeholders"/> are named in the
    /// directory at an offset past the data.</summary>
    private static string Strings(Dictionary<string, byte[]> tables, string[] placeholders)
    {
        var tags = tables.Keys.Concat(placeholders).OrderBy(t => t, StringComparer.Ordinal).ToList();
        var header = new byte[12 + 16 * tags.Count];
        header[1] = 1;
        header[5] = (byte)tags.Count;
        var at = header.Length;
        var beyond = 1 << 20;
        for (var k = 0; k < tags.Count; k++)
        {
            var entry = 12 + 16 * k;
            Encoding.ASCII.GetBytes(tags[k], 0, 4, header, entry);
            var real = tables.TryGetValue(tags[k], out var data);
            Put32(header, entry + 8, real ? at : beyond);
            Put32(header, entry + 12, real ? data!.Length : 4096);
            if (real) at += data!.Length;
        }
        var strings = new List<byte[]> { header };
        strings.AddRange(tags.Where(tables.ContainsKey).Select(t => tables[t]));
        return string.Join("\n", strings.Select(s => "<" + Hex(s) + "00>"));
    }

    private static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "");

    private static int Read32(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];

    private static void Put32(byte[] b, int at, int value)
    {
        b[at] = (byte)(value >> 24); b[at + 1] = (byte)(value >> 16); b[at + 2] = (byte)(value >> 8); b[at + 3] = (byte)value;
    }
}
