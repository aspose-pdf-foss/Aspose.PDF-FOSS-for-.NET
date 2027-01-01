using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a page set in two columns on baselines of their own, where a note's number raised after the
/// last word of a line of the right column stands level with a line of the left one: the number is text of the line it
/// closes up to, and the two columns' lines are paragraphs - no table of the left line beside the number over the right
/// line beside its full stop.</summary>
public class AutoTagRaisedMarkBesideColumnTests
{
    // (Courier: every letter is this share of the size wide, so a line's end is known)
    private const double Body = 9, Mark = 6, Pitch = 10.46, LetterEms = 0.6;
    // The columns start here; the right one's baselines stand this far under the left one's, and a note's number is
    // raised this far over its line - level with the left column's line beside it - a hair after the line's last word.
    private const double Left = 53.8, Right = 316.8, Top = 700, Phase = 6, Rise = 3.78, Hair = 0.1;
    // A prime is raised higher than a note's number: well over half the size.
    private const double PrimeRise = 5;
    private const string Called = "pruning and watering mornings";

    private static readonly string[] LeftLines =
    {
        "The ledgers for planting and grafting.",
        "must keep their rows by date of year to",
        "let the gardener find a morning among",
        "the older pages. One more thing wanted",
        "is that the planting book should cover",
        "the harvest not only of the old trees",
        "but also of saplings on the banks in",
        "order to plan for the next spring. The",
        "ledgers should stay in the shed and be",
        "light enough to carry in one hand.",
    };

    private static readonly string[] RightLines =
    {
        "On this page, we describe a terrace that",
        "can be used by two families at once for",
        "planting and grafting trees of any size",
        "there on a steep northern slope. The",
        "general idea of the low walls is to",
        "keep the water and the warm soil still",
        "and held together in one long strip of",
        Called,
        "Figure four shows a drawing of the",
        "stones of one wall as it was put up.",
    };

    private static string Show(double size, double x, double y, string text)
        => System.FormattableString.Invariant($"BT /F1 {size} Tf {x:0.###} {y:0.###} Td ({text}) Tj ET\n");

    private static string Page(double rise = Rise)
    {
        var sb = new StringBuilder();
        for (var k = 0; k < LeftLines.Length; k++) sb.Append(Show(Body, Left, Top - k * Pitch, LeftLines[k]));
        for (var k = 0; k < RightLines.Length; k++)
        {
            var at = Top - Phase - k * Pitch;
            sb.Append(Show(Body, Right, at, RightLines[k]));
            if (RightLines[k] != Called) continue;
            // (the number and the full stop after it are shown each by itself, as the page sets them)
            var end = Right + Called.Length * LetterEms * Body + Hair;
            sb.Append(Show(Mark, end, at + rise, "2")).Append(Show(Body, end + LetterEms * Mark + Hair, at, "."));
        }
        return sb.ToString();
    }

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

    [Theory]
    [InlineData(Rise)]
    [InlineData(PrimeRise)]
    public void AMarkRaisedLevelWithTheOtherColumnsLineIsTextOfItsOwnLine(double rise)
    {
        using var doc = Tag(Build(Page(rise)));
        var root = doc.TaggedContent.StructTreeRootElement;
        Assert.DoesNotContain(root.FindElements<StructureElement>(true), e => e.S.Name == "Table");
        var items = root.GetMarkedContent(true).ToList();
        var line = Assert.Single(items, i => i.Text.Contains(Called));
        var number = Assert.Single(items, i => i.Text.Trim() == "2");
        Assert.Same(line.Element, number.Element);
        // The left column's line beside the number reads on in its own paragraph.
        var beside = Assert.Single(items, i => i.Text.Contains("order to plan"));
        Assert.Same(Assert.Single(items, i => i.Text.Contains("but also of saplings")).Element, beside.Element);
    }
}
