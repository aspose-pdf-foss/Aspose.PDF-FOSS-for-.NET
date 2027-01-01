using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of lines with words drawn as pictures - a word of a script the document sets as a bitmap in the
/// gap its line's text leaves for it, a little taller than the line's letters: the picture is a figure of its line's
/// block, read where it stands among the words, in a paragraph and in a heading alike.</summary>
public class AutoTagWordPicturesTests
{
    /// <summary>A letter page drawing <paramref name="content"/> with F1 Courier (0.6 em per character) and the picture Im1.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> /XObject << /Im1 6 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /Length 4 >>\nstream\n\u0010 0@\nendstream",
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

    private static string Show(double size, double x, double y, string text)
        => FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    private static string Picture(double x, double y, double width, double height)
        => FormattableString.Invariant($"q {width} 0 0 {height} {x} {y} cm /Im1 Do Q\n");

    /// <summary>Paragraphs of 10 pt text, so that 10 pt is the page's body size.</summary>
    private static string Prose()
    {
        var s = new System.Text.StringBuilder();
        for (var i = 0; i < 6; i++)
            s.Append(Show(10, 72, 400 - 14 * i, "The sides of the figure are measured along the ground and set down here."));
        return s.ToString();
    }

    /// <summary>What the block holding <paramref name="word"/> holds, as it is read: T for a piece of text, I for a picture.</summary>
    private static string Read(string content, string word, out string tag)
    {
        var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var block = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .First(e => e.S.Name != "Figure" && e.GetMarkedContent(false).Any(i => i.Text.Contains(word)));
        tag = block.S.Name;
        return string.Concat(block.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Image || i.Text.Trim().Length > 0)
            .Select(i => i.Kind == MarkedContentKind.Image ? "I" : "T"));
    }

    [Fact]
    public void AWordDrawnAsAPictureTallerThanItsLineIsReadInItsParagraphsLine()
    {
        // "Alpha is" [a word, 13 pt tall on a 10 pt line] "of the triangle here and" - then the paragraph's second line.
        var content = Prose() + Show(10, 72, 500, "Alpha is") + Picture(122, 496.5, 40, 13) + Show(10, 164, 500, "of the triangle here and it is")
                      + Show(10, 72, 486, "the angle the two longer sides of the figure make.");
        Assert.StartsWith("TIT", Read(content, "Alpha", out var tag));
        Assert.Equal("P", tag);
    }

    [Fact]
    public void AWordDrawnAsAPictureAmongAHeadingsWordsIsReadWhereItStands()
    {
        // A heading by its size: "Chapter" [a word] "Imagination of figure" [a word].
        var content = Prose() + Show(15, 72, 560, "Chapter") + Picture(137, 558, 40, 18) + Show(15, 180, 560, "Imagination of figure")
                      + Picture(371, 558, 30, 18);
        Assert.Equal("TITI", Read(content, "Chapter", out var tag));
        Assert.StartsWith("H", tag);
    }

    /// <summary>The alignment the block holding <paramref name="word"/> states; null when it states none.</summary>
    private static string? Alignment(string content, string word)
    {
        var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var block = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .First(e => e.S.Name != "Figure" && e.GetMarkedContent(false).Any(i => i.Text.Contains(word)));
        return block.Attributes.GetAttributes(AttributeOwnerStandard.Layout).GetAttribute(AttributeKey.TextAlign)?.GetNameValue()?.ToString();
    }

    [Fact]
    public void ALineAWordDrawnAsAPictureOpensWhereTheColumnsLinesStartIsNotSetFlushRight()
    {
        // The line's text starts 63 pt in and ends at the column's edge, 504 pt: alone, it is set flush right.
        const string line = "chapter Imagination and figures of Theory";
        Assert.Equal("End", Alignment(Prose() + Show(15, 135, 560, line), "chapter"));
        // A word drawn as a picture opens it where the lines under it start: the line runs from the column's start.
        Assert.Null(Alignment(Prose() + Picture(72, 555.6, 60, 18.2) + Show(15, 135, 560, line), "chapter"));
        // A picture opening it further in leaves it flush right.
        Assert.Equal("End", Alignment(Prose() + Picture(100, 555.6, 32, 18.2) + Show(15, 135, 560, line), "chapter"));
    }
}
