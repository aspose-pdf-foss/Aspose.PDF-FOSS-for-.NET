using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>An identity-encoded composite font with no character map anywhere - no /ToUnicode, no program, no
/// installed face of its name - whose CIDs are the glyph ids of a face in the standard order.</summary>
public class StandardOrderCidsTests
{
    private const string Letters = "36 [778 611 709 774 611 556 763 832 337 333 726 611 946 831 786 604 786 668 525 613 778 722 1000 667 667 667] "
        + "68 [500 553 444 611 479 333 556 582 291 234 556 291 883 582 546 601 560 395 424 326 603 565 834 516 556 500]";

    private static string TextOf(string widths, string hex)
    {
        var content = $"BT /F1 12 Tf 72 700 Td <{hex}> Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type0 /BaseFont /NoFaceOfThisName-Identity-H /Encoding /Identity-H /DescendantFonts [6 0 R] >>",
            "<< /Type /Font /Subtype /CIDFontType0 /BaseFont /NoFaceOfThisName /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> "
                + $"/FontDescriptor 7 0 R /DW 1000 /W [{widths}] >>",
            "<< /Type /FontDescriptor /FontName /NoFaceOfThisName /Flags 6 /FontBBox [-467 -482 1707 1173] /ItalicAngle 0 /Ascent 752 /Descent -271 /CapHeight 737 /StemV 58 >>",
        ];
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        Write("%PDF-1.4\n");
        var offsets = objects.Select((body, i) =>
        {
            var at = ms.Position;
            Write($"{i + 1} 0 obj\n{body}\nendobj\n");
            return at;
        }).ToList();
        var xref = ms.Position;
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var at in offsets) Write($"{at:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        using var doc = new Document(new MemoryStream(ms.ToArray()));
        var absorber = new TextAbsorber();
        absorber.Visit(doc.Pages[1]);
        return absorber.Text;
    }

    [Fact]
    public void GlyphIdsOfAFaceInTheStandardOrderReadAsTheCharactersTheyShow()
    {
        // 55 "T", 75 "h", 72 "e", 3 the space, 20 "1", 21 "2", 192 the fi ligature's glyph.
        var text = TextOf("3 [250] 19 [500 500 500 500 500 500 500 500 500 500] 192 [605] " + Letters, "0037004B00480003001400150003");

        Assert.Contains("The 12", text);
        Assert.DoesNotContain("7KH", text);
    }

    [Fact]
    public void DigitsOfDifferingWidthsKeepTheCodes()
    {
        // Under the standard order 19 to 22 are digits, yet their widths are those of other glyphs.
        var text = TextOf("3 [250] 19 [500 278 833 611] " + Letters, "0037004B0048");

        Assert.DoesNotContain("The", text);
    }

    [Fact]
    public void CharacterCodesKeptAsCidsKeepTheirReading()
    {
        // The CIDs are the characters' own codes: the space at 32, the digits at 48, the letters at 65 and 97.
        var text = TextOf("32 [250] 48 [500 500 500 500 500 500 500 500 500 500] 65 [778 611 709 774 611 556 763 832 337 333 726 611 946 831 786 604 786 668 525 613 778 722 1000 667 667 667] "
            + "97 [500 553 444 611 479 333 556 582 291 234 556 291 883 582 546 601 560 395 424 326 603 565 834 516 556 500]", "005400680065");

        Assert.Contains("The", text);
    }
}
