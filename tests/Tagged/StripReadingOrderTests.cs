using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Reading order of a paragraph a page draws in strips: the start of every line under a clip of its own, then the
/// rest of every line - a rule under a word of it drawn between the strips, standing alone - is read line by line.</summary>
public class StripReadingOrderTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Courier.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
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

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    private static string TextOf(Document doc)
        => System.Text.RegularExpressions.Regex.Replace(
            string.Concat(doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Select(i => i.Text)), " +", " ");

    // Courier, 10 pt: every glyph 6 pt wide, so a line's second piece starts where its first ends.
    private static readonly (string First, string Second)[] Lines =
    [
        ("The survey of the ridge ", "went on through the summer and into the first"),
        ("weeks of the autumn, and ", "the months after it were given to the maps and"),
        ("the work of the party ", "was done before the snow closed the upper pass."),
    ];

    private const double Left = 72, Top = 700, Leading = 12;

    /// <summary>A line's piece shown under a clip of its own round it, as a page cut into strips draws it.</summary>
    private static string Piece(int line, bool rest)
    {
        var x = rest ? Left + 6 * Lines[line].First.Length : Left;
        var text = rest ? Lines[line].Second : Lines[line].First;
        var y = Top - Leading * line;
        return System.FormattableString.Invariant(
            $"q {x} {y - 3} {6 * text.Length} {Leading} re W n BT /F1 10 Tf {x} {y} Td ({text}) Tj ET Q\n");
    }

    // A rule under "summer" (line 1, second strip), drawn on its own between the strips.
    private static string Underline()
        => System.FormattableString.Invariant($"q 0 g {Left + 6 * (Lines[0].First.Length + 16)} {Top - 2} 36 0.5 re f Q\n");

    [Fact]
    public void AParagraphDrawnInStripsWithARuleDrawnAloneBetweenThemIsReadLineByLine()
    {
        var strips = Piece(0, false) + Piece(1, false) + Piece(2, false) + Underline() + Piece(0, true) + Piece(1, true) + Piece(2, true);
        using var doc = Tag(Build(strips));
        Assert.Contains("ridge went on through the summer and into the first weeks of the autumn, and the months after it were given to"
                        + " the maps and the work of the party was done", TextOf(doc));
    }

    [Fact]
    public void AParagraphDrawnInStripsIsReadLineByLine()
    {
        // (no rule between the strips: every sequence opens with text of a line)
        var strips = Piece(0, false) + Piece(1, false) + Piece(2, false) + Piece(0, true) + Piece(1, true) + Piece(2, true);
        using var doc = Tag(Build(strips));
        Assert.Contains("ridge went on through the summer and into the first weeks of the autumn, and the months after it were given to"
                        + " the maps and the work of the party was done", TextOf(doc));
    }
}
