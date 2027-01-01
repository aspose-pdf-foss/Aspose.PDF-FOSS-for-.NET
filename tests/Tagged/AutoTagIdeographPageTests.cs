using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of pages set in ideographs - a script that sets no spaces between its words. A note's last line
/// standing a little over a drawing is the note's, however few words its spaces count, while the drawing's own short
/// labels stay the drawing's. A box of a heading row ruled from side to side over its body keeps its heading in the
/// heading's band and its body in the band under it, apart from the page's headings over the box.</summary>
public class AutoTagIdeographPageTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1, a CID font of two-byte codes (Identity-H) whose
    /// codes from 1 up stand for the ideographs from U+4E00 up.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type0 /BaseFont /SimSun /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>",
            "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /SimSun /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> "
            + "/FontDescriptor 7 0 R /DW 1000 /CIDToGIDMap /Identity >>",
            "<< /Type /FontDescriptor /FontName /SimSun /Flags 4 /FontBBox [-8 -145 1000 859] /ItalicAngle 0 /Ascent 859 /Descent -141 /CapHeight 683 /StemV 80 >>",
            $"<< /Length {Ideographs.Length} >>\nstream\n{Ideographs}\nendstream",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    // Codes 0001 to 00FF stand for U+4E00 on: the note's lines take codes 1 to 127, the label 130 and 131, the body 150 on.
    private const string Ideographs = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /Han def "
        + "1 begincodespacerange <0000> <FFFF> endcodespacerange 1 beginbfrange <0001> <00FF> <4E00> endbfrange "
        + "endcmap CMapName currentdict /CMap defineresource pop end end";

    // The first code of the note's last line, and the label's first ideograph.
    private const int LastLineFirstCode = 101;
    private const char LabelFirst = '\u4E81';

    /// <summary>A line of <paramref name="count"/> ideographs from <paramref name="first"/> on, at a size and place.</summary>
    private static string Line(double size, double x, double y, int first, int count)
    {
        var hex = new StringBuilder();
        for (var c = first; c < first + count; c++) hex.Append(c.ToString("X4"));
        return System.FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td <{hex}> Tj ET\n");
    }

    // The page: a paragraph of the body's size, a note of a smaller one - two full lines and a short last line - and,
    // 17 pt under that line, a drawing of slanted strokes (a seat and its back) with a label of two ideographs beside it.
    private static string Page()
        => Line(10.5, 72, 720, 150, 45) + Line(10.5, 72, 704, 195, 45) + Line(10.5, 72, 688, 240, 15)
           + Line(9, 110, 650, 1, 48) + Line(9, 110, 638, 49, 48) + Line(9, 110, LastLineY, LastLineFirstCode, 27)
           + "0.75 w 140 590 m 260 590 l S 150 590 m 150 560 l S 250 590 m 250 560 l S 160 595 m 230 595 l S "
           + "230 595 m 250 680 l S 232 600 m 255 690 l S 140 600 m 200 560 l S 200 600 m 260 560 l S\n"
           + Line(7.5, 175, LabelY, LabelFirst - '\u4E00' + 1, 2);

    private const double LastLineY = 626;
    private const double LabelY = 610;

    [Fact]
    public void ANotesLastLineOfIdeographsOverADrawingIsNoLabelOfIt()
    {
        using var doc = Tag(Build(Page()));
        var content = doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).ToList();
        var last = content.Where(i => i.Text.Contains("\u4E65\u4E66\u4E67")).ToList();
        Assert.NotEmpty(last);
        Assert.All(last, i => Assert.NotEqual("Figure", FigureOf(i)));
        // The drawing's own label stays the drawing's.
        var label = Assert.Single(content, i => i.Text.Contains(LabelFirst.ToString()));
        Assert.Equal("Figure", FigureOf(label));
    }

    // The Figure the item stands in, if any.
    private static string? FigureOf(MarkedContentItem item)
    {
        for (var e = item.Element; e is not null; e = e.ParentElement as StructureElement)
            if (e.S.Name == "Figure") return "Figure";
        return null;
    }

    // A standard's page of criteria: a caption and two headings over a box ruled round, a rule from side to side under
    // the box's heading (set small, centred), a paragraph and four items under the rule; headings and a list under the box.
    private static string BoxPage()
        => Line(10.5, 223.6, 514.9, 190, 10) + Line(10.5, 56.6, 491.6, 200, 8) + Line(10.5, 56.6, 468.2, 210, 9)
           + "0.96 w 56.2 458 m 508.2 458 l S 56.2 441.1 m 508.2 441.1 l S 56.2 316 m 508.2 316 l S "
           + "56.7 316.5 m 56.7 458.5 l S 507.7 316.5 m 507.7 458.5 l S\n"
           + Line(9, 264.2, 444.5, BoxHeadingCode, 4) + Line(9, 62, 427.7, BoxBodyCode, 49) + Line(9, 62, 412.1, 60, 48)
           + Line(9, 62, 396.5, 110, 29) + Line(9, 62, 380.9, 140, 8) + Line(9, 62, 365.3, 150, 10) + Line(9, 62, 349.7, 160, 5)
           + Line(9, 62, 334.1, 170, 9)
           + Line(10.5, 56.6, 294, 220, 9) + Line(10.5, 56.6, 270.6, 230, 10) + Line(10.5, 82.9, 247.2, 240, 12)
           + Line(10.5, 82.9, 231.6, 1, 15) + Line(10.5, 82.9, 216.0, 20, 8) + Line(10.5, 82.9, 200.4, 30, 33)
           + Line(10.5, 77.6, 184.8, 70, 43) + Line(10.5, 56.6, 169.2, 120, 14);

    // The codes the box's heading and its paragraph start with, and the heading over the box (U+4E00 plus the code less one).
    private const int BoxHeadingCode = 1;
    private const int BoxBodyCode = 10;
    private const string HeadingOverTheBox = "\u4ED1\u4ED2\u4ED3";

    [Fact]
    public void ABoxsHeadingRowAndTheBodyUnderItsRuleStayInTheBox()
    {
        using var doc = Tag(Build(BoxPage()));
        var divs = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "Div")
            .Select(e => string.Concat(e.GetMarkedContent(true).Select(i => i.Text))).ToList();
        string Text(int code, int count) => new(Enumerable.Range(code - 1, count).Select(c => (char)('\u4E00' + c)).ToArray());
        // The box's heading in a box of its own, the paragraph in the box under it; the heading over the box in none.
        Assert.Contains(divs, d => d.Contains(Text(BoxHeadingCode, 4)) && !d.Contains(Text(BoxBodyCode, 4)));
        Assert.Contains(divs, d => d.Contains(Text(BoxBodyCode, 4)));
        Assert.DoesNotContain(divs, d => d.Contains(HeadingOverTheBox));
    }

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }
}
