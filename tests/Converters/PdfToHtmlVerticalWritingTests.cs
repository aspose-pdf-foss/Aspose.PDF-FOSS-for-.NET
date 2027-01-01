using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>
/// Text of a font that writes top to bottom (a composite font whose CMap is of writing mode 1),
/// saved as HTML: each glyph stands under the one before it, the pen moving down by the font's
/// vertical advance. Read as a horizontal run, a column came out as one line of glyphs piled on
/// each other.
/// </summary>
public class PdfToHtmlVerticalWritingTests
{
    private const double FontSize = 20;
    private const double EmPoints = 12;     // the page font the positions are stated in

    private static byte[] Pdf(string encoding, string show)
    {
        var content = Encoding.ASCII.GetBytes($"BT /F1 {FontSize.ToString(CultureInfo.InvariantCulture)} Tf 100 700 Td {show} ET\n");
        var toUnicode = Encoding.ASCII.GetBytes(
            "/CIDInit /ProcSet findresource begin 12 dict begin begincmap\n" +
            "/CMapName /Adobe-Identity-UCS def /CMapType 2 def\n" +
            "1 begincodespacerange <0000> <FFFF> endcodespacerange\n" +
            "3 beginbfchar <0001> <4E00> <0002> <4E8C> <0003> <4E09> endbfchar\n" +
            "endcmap CMapName currentdict /CMap defineresource pop end end\n");
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>"),
            Join("<< /Length " + content.Length + " >>\nstream\n", content, "\nendstream"),
            Encoding.ASCII.GetBytes($"<< /Type /Font /Subtype /Type0 /BaseFont /SimSun /Encoding /{encoding} /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /CIDFontType2 /BaseFont /SimSun /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /DW 1000 /FontDescriptor 7 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /FontDescriptor /FontName /SimSun /Flags 4 /FontBBox [0 -140 1000 860] /ItalicAngle 0 /Ascent 860 /Descent -140 /CapHeight 700 /StemV 80 >>"),
            Join("<< /Length " + toUnicode.Length + " >>\nstream\n", toUnicode, "\nendstream"),
        };
        using var ms = new MemoryStream();
        void Write(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        Write("%PDF-1.6\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            Write($"{i + 1} 0 obj\n");
            ms.Write(objects[i], 0, objects[i].Length);
            Write("\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static byte[] Join(string head, byte[] data, string tail)
    {
        using var ms = new MemoryStream();
        var h = Encoding.ASCII.GetBytes(head);
        var t = Encoding.ASCII.GetBytes(tail);
        ms.Write(h, 0, h.Length);
        ms.Write(data, 0, data.Length);
        ms.Write(t, 0, t.Length);
        return ms.ToArray();
    }

    // The left and top (in ems of the page font) of the positioned box that holds each character.
    private static List<(string Text, double Left, double Top)> Boxes(string encoding, string show)
    {
        using var doc = new Document(new MemoryStream(Pdf(encoding, show)));
        var path = Path.Combine(Path.GetTempPath(), "vertical-" + Guid.NewGuid().ToString("N") + ".html");
        string html;
        try
        {
            doc.Save(path, new HtmlSaveOptions { PartsEmbeddingMode = HtmlSaveOptions.PartsEmbeddingModes.EmbedAllIntoHtml });
            html = File.ReadAllText(path);
        }
        finally
        {
            File.Delete(path);
        }
        var boxes = new List<(string, double, double)>();
        foreach (Match m in Regex.Matches(html, "style=\"left:([0-9.]+)em;top:([0-9.]+)em;\"><span[^>]*>([^<]*)</span>"))
        {
            var text = System.Net.WebUtility.HtmlDecode(m.Groups[3].Value).Replace(" ", "").Trim();
            if (text.Length > 0)
                boxes.Add((text, double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)));
        }
        return boxes;
    }

    [Fact]
    public void TheGlyphsOfAVerticalFontStandOneUnderTheOther()
    {
        var boxes = Boxes("Identity-V", "<000100020003> Tj");

        Assert.Equal(new[] { "一", "二", "三" }, boxes.Select(b => b.Text).ToArray());
        // One column: the same left, half the glyph's width left of the pen (100 - 10 = 90 pt).
        Assert.All(boxes, b => Assert.Equal(90 / EmPoints, b.Left, 2));
        // Each glyph one em of the font (20 pt) below the one before it.
        Assert.Equal(FontSize / EmPoints, boxes[1].Top - boxes[0].Top, 2);
        Assert.Equal(FontSize / EmPoints, boxes[2].Top - boxes[1].Top, 2);
    }

    [Fact]
    public void ANumberOfAShowArrayMovesThePenAlongTheColumn()
    {
        // A number is subtracted from the pen's coordinate along the writing direction - the
        // vertical one here: 500 thousandths move it half an em further down.
        var boxes = Boxes("Identity-V", "[<0001> 500 <0002>] TJ");

        Assert.Equal(2, boxes.Count);
        Assert.Equal(boxes[0].Left, boxes[1].Left, 2);
        Assert.Equal(FontSize * 1.5 / EmPoints, boxes[1].Top - boxes[0].Top, 2);
    }

    [Fact]
    public void AHorizontalFontOfTheSameShapeKeepsItsLine()
    {
        var boxes = Boxes("Identity-H", "<000100020003> Tj");

        Assert.Single(boxes);
        Assert.Equal("一二三", boxes[0].Text);
    }
}
