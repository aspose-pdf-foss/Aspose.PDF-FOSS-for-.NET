using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A page that draws its page number at the foot before its text reads the number last: a phrase
/// looked for from the text's first line does not open on it.</summary>
public sealed class FootDrawnFirstSearchTests
{
    [Fact]
    public void APageNumberDrawnFirstIsReadAfterTheText()
    {
        using var doc = Page("BT /F1 8 Tf 1 0 0 1 295 36 Tm (3) Tj ET\n"
            + "BT /F1 11 Tf 1 0 0 1 72 760 Tm (Annex II) Tj 1 0 0 1 72 745 Tm (Amendments to the product information) Tj ET");
        var absorber = new TextFragmentAbsorber(new Regex(@"(?s).*?product information"), new TextSearchOptions(true));
        doc.Pages.Accept(absorber);
        Assert.StartsWith("Annex II", absorber.TextFragments[1].Text);
    }

    [Fact]
    public void ALineDrawnFirstCloseAboveTheNextStaysFirst()
    {
        // A page drawn from its foot up: its first line is the text's last, but stands a line, not a page foot,
        // below the next - the order the page draws is kept.
        using var doc = Page("BT /F1 11 Tf 1 0 0 1 72 700 Tm (Second line) Tj 1 0 0 1 72 714 Tm (First line) Tj ET");
        var absorber = new TextFragmentAbsorber(new Regex(@"(?s)\w+ line.*line"), new TextSearchOptions(true));
        doc.Pages.Accept(absorber);
        Assert.StartsWith("Second line", absorber.TextFragments[1].Text);
    }

    private static Document Page(string content)
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(pdf.ToString())));
    }
}
