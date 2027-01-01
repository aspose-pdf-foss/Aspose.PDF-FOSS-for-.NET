using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a page set in two columns whose left one opens with a ruled grid - a diagram's rows, each
/// named by a number set close beside it, outside the grid - while the right one runs its text from the top on baselines
/// of its own: the grid stands in the left column, and the page reads the left column down to its foot before the right
/// one's first line, though a row of the grid stands level with no line of the right column.</summary>
public class AutoTagTableInColumnTests
{
    // (Courier: every letter is this share of the size wide)
    private const double Body = 9, LetterEms = 0.6, Pitch = 10.46;
    private const double Left = 53.8, Right = 316.8, Top = 726;
    // The grid: its left edge, its cells' width and height, its rows and columns; each row's number ends this far
    // left of the grid.
    private const double GridLeft = 110, CellWidth = 40, CellHeight = 11.6, NameGap = 3;
    private const int GridRows = 8, GridColumns = 3;

    private static readonly string[] RightLines =
    {
        "that should be planted in one orchard.",
        "The gardener takes four for a sensible",
        "number for a short row. Choosing the",
        "gap between the trees is a harder matter:",
        "most of the time it has to be seen to that",
        "the water once let in stays between the",
        "banks so that a good even soaking is",
        "given to a bed of saplings. With the",
        "spacing of the plan drawn above, they",
        "reckon that a terrace has room to hold",
        "many plants, which follows from the",
        "bed width and the usual size of a crown.",
        "Besides, each sapling needs seven pails",
        "of the water for the roots and crown.",
        "Because of that, the cistern can feed a",
        "few hundred plants, which means that",
        "they could water each ninth tree in the",
        "orchard without filling it a second time.",
        "The most useful of the tasks done on the",
        "lower terrace are the pruning mornings",
        "for clearing dead branches with their",
        "twigs and burning the twigs outside.",
    };

    private static readonly string[] LeftLines =
    {
        "a terrace also by their height. For example,",
        "the stake and the label are placed in the",
        "ground by the sixteenth tree. The labels",
        "of the trees grown from seed are kept with",
        "the trees grown from seed in the far corner",
        "and not in the ground, which is dug over in",
        "the autumn weeks to let the frost get in",
        "while doing no harm at all to the old roots.",
        "In order to fit the lower terrace to a",
        "steeper hillside, a few other measures",
        "are there for the gardener to choose.",
    };

    private static string Show(double x, double y, string text)
        => System.FormattableString.Invariant($"BT /F1 {Body} Tf {x:0.###} {y:0.###} Td ({text}) Tj ET\n");

    private static string Page()
    {
        var sb = new StringBuilder();
        for (var k = 0; k < RightLines.Length; k++) sb.Append(Show(Right, Top - k * Pitch, RightLines[k]));
        // The grid's rules, a letter in each cell, and each row's number close beside it at the left.
        var (top, right) = (Top + Body, GridLeft + GridColumns * CellWidth);
        sb.Append("0.5 w ");
        for (var r = 0; r <= GridRows; r++) sb.Append(System.FormattableString.Invariant($"{GridLeft} {top - r * CellHeight:0.###} m {right} {top - r * CellHeight:0.###} l S "));
        for (var c = 0; c <= GridColumns; c++) sb.Append(System.FormattableString.Invariant($"{GridLeft + c * CellWidth} {top} m {GridLeft + c * CellWidth} {top - GridRows * CellHeight:0.###} l S "));
        sb.Append('\n');
        for (var r = 0; r < GridRows; r++)
        {
            var at = top - (r + 1) * CellHeight + (CellHeight - Body) / 2 + LetterEms * Body / 2;
            var name = (128 + 8 * r).ToString(System.Globalization.CultureInfo.InvariantCulture);
            sb.Append(Show(GridLeft - NameGap - name.Length * LetterEms * Body, at, name));
            for (var c = 0; c < GridColumns; c++) sb.Append(Show(GridLeft + c * CellWidth + CellWidth / 2, at, ((char)('A' + (r * GridColumns + c) % 26)).ToString()));
        }
        var under = top - GridRows * CellHeight - 3 * Pitch;
        for (var k = 0; k < LeftLines.Length; k++) sb.Append(Show(Left, under - k * Pitch, LeftLines[k]));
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

    [Fact]
    public void TheColumnBesideAGridWithItsRowsNamesIsReadAfterTheGridsColumn()
    {
        using var doc = Tag(Build(Page()));
        var items = doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Text).ToList();
        int At(string text) => items.FindIndex(i => i.Text.Contains(text));
        var (foot, first, last) = (At(LeftLines[^1]), At(RightLines[0]), At(RightLines[^1]));
        Assert.True(foot >= 0 && first >= 0 && last >= 0);
        Assert.True(foot < first, $"the left column's foot is read at {foot}, the right column's first line at {first}");
        // The right column reads on without a break: none of the left column's text stands among its lines.
        Assert.DoesNotContain(items.Skip(first).Take(last - first + 1), i => i.Rectangle.URX < Right - 1);
    }
}
