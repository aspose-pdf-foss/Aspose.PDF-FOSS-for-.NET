using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a page with a boxed table at its head, an open-sided table ruled over another width at its foot
/// and the page's text between them: each table is a table of its own, the text between them no row of either.</summary>
public class AutoTagTablesOfTwoExtentsTests
{
    /// <summary>Letter pages drawing each of <paramref name="contents"/> with F1 Courier (6 pt per character at 10 pt) and F2 its bold.</summary>
    private static byte[] Build(params string[] contents)
    {
        var kids = string.Join(" ", contents.Select((_, i) => $"{4 + 2 * i} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {contents.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
        };
        for (var i = 0; i < contents.Length; i++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {5 + 2 * i} 0 R /Resources << /Font << /F1 3 0 R /F2 {4 + 2 * contents.Length} 0 R >> >> >>");
            objects.Add($"<< /Length {contents[i].Length} >>\nstream\n{contents[i]}\nendstream");
        }
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Bold /Encoding /WinAnsiEncoding >>");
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

    private static string Text(double x, double y, string text, string face = "F1")
        => FormattableString.Invariant($"BT /{face} 10 Tf {x} {y} Td ({text}) Tj ET\n");

    private static string Rule(double y, double from, double to)
        => FormattableString.Invariant($"0.499 w {from} {y} m {to} {y} l S\n");

    /// <summary>A rule down the page drawn as the writer of such manuals draws it: a stroke half a point long, as wide as
    /// the rule is tall.</summary>
    private static string Down(double x, double bottom, double top)
        => FormattableString.Invariant($"{top - bottom} w {x} {(top + bottom) / 2} m {x + 0.5} {(top + bottom) / 2} l S\n");

    private static string Page()
    {
        var s = new System.Text.StringBuilder();
        // The table at the head: boxed, its columns ruled, 174 to 551.
        s.Append(Rule(726, 174, 551)).Append(Rule(712, 174, 551)).Append(Rule(612, 174, 551));
        s.Append(Down(174, 612, 726)).Append(Down(362, 612, 726)).Append(Down(550.5, 612, 726));
        s.Append(Text(176, 715, "Operating system", "F2")).Append(Text(365, 715, "Installation command", "F2"));
        s.Append(Text(176, 699, "Windows", "F2")).Append(Text(365, 699, "Run the program."));
        // The page's text: a heading set out to the left, paragraphs, numbered steps - one closing after a word in bold.
        s.Append(Text(129, 550, "Upgrading silently", "F2"));
        s.Append(Text(174, 524, "You can repaint the gate of the orchard by mixing a")).Append(Text(174, 512, "small tin first and then trying the brush."));
        s.Append(Text(174, 480, "To repaint the gate:"));
        s.Append(Text(174, 465, "1.")).Append(Text(189, 465, "Open the response file."));
        s.Append(Text(174, 450, "2.")).Append(Text(189, 450, "Set the value of the")).Append(Text(315, 450, "MODE", "F2")).Append(Text(345, 450, "parameter to silent."));
        s.Append(Text(174, 435, "3.")).Append(Text(189, 435, "Save your changes to the response file."));
        // The table at the foot: ruled between its rows over the page's whole width, 72 to 551, one rule down between its columns.
        s.Append(Rule(155, 72, 551)).Append(Rule(141, 72, 551)).Append(Rule(103, 72, 551)).Append(Rule(65, 72, 551));
        s.Append(Down(311, 65, 155));
        s.Append(Text(72, 144, "Operating system", "F2")).Append(Text(314, 144, "Command", "F2"));
        s.Append(Text(72, 128, "AIX", "F2")).Append(Text(314, 128, "install-aix.bin -f"));
        s.Append(Text(72, 90, "Linux", "F2")).Append(Text(314, 90, "install-linux.bin -f"));
        return s.ToString();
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
    public void TheTextBetweenTablesRuledOverTwoWidthsIsNoRowOfEither()
    {
        var doc = Tag(Build(Page()));
        var root = doc.TaggedContent.StructTreeRootElement;
        string TextOf(StructureElement e) => string.Join(" ", e.GetMarkedContent(true).Select(i => i.Text.Trim()));
        var tables = root.FindElements<TableElement>(true).ToList();
        // Two tables; the heading and the steps stand in neither.
        Assert.Equal(2, tables.Count);
        Assert.All(tables, t => Assert.DoesNotContain("Upgrading silently", TextOf(t)));
        Assert.All(tables, t => Assert.DoesNotContain("parameter to silent", TextOf(t)));
        Assert.Contains("Run the program", TextOf(tables[0]));
        Assert.Contains("install-linux", TextOf(tables[1]));
    }
}
