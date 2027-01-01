using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>The boxes of the characters of a string one of whose codes is read as two characters - a mathematical
/// letter of a supplementary plane, a surrogate pair - stand where its glyphs do.</summary>
public class SurrogateCharacterBoxTests
{
    // A statistic as a typesetter writes it: the letter, the sign and the value three strings of one show, 0.43 em
    // stepped between them - the letter one code its map reads as U+1D45D, a surrogate pair.
    private const string Content = "BT /F1 10 Tf 100 700 Td [(p)-432.6(=)-433.2(0.03)] TJ ET\n";

    private static byte[] Build()
    {
        const string map = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /T def /CMapType 2 def"
            + " 1 begincodespacerange <00> <FF> endcodespacerange 1 beginbfchar <70> <D835DC5D> endbfchar endcmap"
            + " CMapName currentdict /CMap defineresource pop end end";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding /ToUnicode 6 0 R >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {Content.Length} >>\nstream\n{Content}\nendstream",
            $"<< /Length {map.Length} >>\nstream\n{map}\nendstream",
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

    [Fact]
    public void TheCharactersAfterACodeReadAsTwoStandWhereTheirGlyphsDo()
    {
        using var doc = new Document(new MemoryStream(Build()));
        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        var fragment = Assert.Single(absorber.TextFragments.Cast<TextFragment>(), f => f.Text.Contains("0.03"));
        Assert.StartsWith("\uD835\uDC5D", fragment.Text);
        var segment = Assert.Single(fragment.Segments.Cast<TextSegment>());
        var text = segment.Text!;
        Assert.Equal(text.Length, segment.Characters.Count);
        // Every character within the fragment's own box - where the sign stood 4 em right of its glyph, and the
        // value's last figure past the fragment's end.
        for (var i = 1; i <= text.Length; i++)
            Assert.InRange(segment.Characters[i].Rectangle.URX, fragment.Rectangle!.LLX, fragment.Rectangle.URX + 0.1);
        // The sign: after the letter (5.56 pt wide) and the step of 4.33 pt.
        Assert.InRange(segment.Characters[text.IndexOf('=') + 1].Rectangle.LLX, 109.4, 110.4);
        // The two halves of the letter share its glyph's width.
        Assert.InRange(segment.Characters[2].Rectangle.URX, 105.3, 105.8);
    }
}
