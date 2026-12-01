using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a page whose text a word is stamped across at a slant - a sample's mark drawn corner to
/// corner over the body: the stamp is no line of the text, and the lines under it are read as they stand.</summary>
public class AutoTagStampAcrossTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Courier (6 pt per character at 10 pt).</summary>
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

    private static string Text(double x, double y, string text, double size = 10)
        => FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>A word set at sixty degrees from (<paramref name="x"/>, <paramref name="y"/>).</summary>
    private static string Slanted(double x, double y, string text, double size)
        => FormattableString.Invariant($"BT /F1 {size} Tf 0.5 0.866 -0.866 0.5 {x} {y} Tm ({text}) Tj ET\n");

    // A heading and seven lines of two paragraphs down the page.
    private static readonly string[] Lines =
    {
        "Experience", "Managed the accounts of the largest clients of the region,", "set up their plans and kept them through seven years.",
        "Trained the sales team on the new product line.", "Skills", "Spreadsheets, presentations and publishing.",
        "Education", "Bachelor of Arts in Design.",
    };

    private static string Body() => string.Concat(Lines.Select((line, i) => Text(72, 700 - i * 60, line)));

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    private static string Text(StructureElement el) => string.Concat(el.GetMarkedContent(true).Select(i => i.Text)).Trim();

    private static List<string> Texts(Document doc) =>
        doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .Where(e => e.S.Name is "P" || e.S.Name.StartsWith("H")).Select(Text).Where(t => t.Length > 0).ToList();

    [Fact]
    public void AWordStampedAtASlantAcrossTheTextIsNoLineOfItAndTheLinesAreReadAsTheyStand()
    {
        // (the stamp is drawn first, under the text, from near the page's foot: its box holds every line of the body)
        using var doc = Tag(Build(Slanted(190, 60, "Sample", 200) + Body()));
        var texts = Texts(doc);
        Assert.DoesNotContain(texts, t => t.Contains("Sample"));
        var read = string.Join(" ", texts);
        var at = Lines.Select(line => read.IndexOf(line, System.StringComparison.Ordinal)).ToList();
        Assert.All(at, i => Assert.True(i >= 0, read));
        Assert.Equal(at.OrderBy(i => i), at);
    }

    [Fact]
    public void TheSamePageWithoutTheStampReadsTheSameLines()
    {
        using var stamped = Tag(Build(Slanted(190, 60, "Sample", 200) + Body()));
        using var plain = Tag(Build(Body()));
        Assert.Equal(Texts(plain), Texts(stamped));
    }

    [Fact]
    public void ASlantedWordStandingClearOfTheTextStaysTextOfThePage()
    {
        // (a label set at a slant beside the body, holding none of its words)
        using var doc = Tag(Build(Body() + Slanted(520, 100, "North", 12)));
        Assert.Contains(Texts(doc), t => t.Contains("North"));
    }
}
