using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A letterhead every page draws from one form: a phrase it holds is on each page, and a search
/// through the page collection finds it on each, as a search over the document does. Taking every fragment
/// still reads the shared form once.</summary>
public sealed class SharedFormSearchTests
{
    private const int Pages = 3;

    /// <summary>A file of <see cref="Pages"/> pages, each with a line of its own and the one form "Acme Holdings".</summary>
    private static byte[] File()
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count " + Pages + " /Kids [" + string.Join(" ", Enumerable.Range(0, Pages).Select(i => (5 + 2 * i) + " 0 R")) + "] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            Stream("<< /Type /XObject /Subtype /Form /BBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >>", "BT /F1 10 Tf 72 740 Td (Acme Holdings) Tj ET"),
        };
        for (var i = 0; i < Pages; i++)
        {
            objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents " + (6 + 2 * i) + " 0 R /Resources << /Font << /F1 3 0 R >> /XObject << /Fm1 4 0 R >> >> >>");
            objects.Add(Stream("<<", "q /Fm1 Do Q BT /F1 10 Tf 72 600 Td (Statement " + (i + 1) + ") Tj ET"));
        }
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append(offset.ToString("D10")).Append(" 00000 n \n");
        pdf.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static string Stream(string dictionaryOpen, string content) =>
        dictionaryOpen + " /Length " + content.Length + " >>\nstream\n" + content + "\nendstream";

    [Fact]
    public void APhraseOfASharedFormIsFoundOnEveryPageThatDrawsIt()
    {
        using var document = new Document(new MemoryStream(File()));
        var absorber = new TextFragmentAbsorber("Acme Holdings");
        document.Pages.Accept(absorber);
        Assert.Equal(Enumerable.Range(1, Pages), absorber.TextFragments.Cast<TextFragment>().Select(f => f.Page!.Number));

        var overDocument = new TextFragmentAbsorber("Acme Holdings");
        overDocument.Visit(document);
        Assert.Equal(Pages, overDocument.TextFragments.Count);
    }

    [Fact]
    public void TakingEveryFragmentReadsTheSharedFormOnce()
    {
        using var document = new Document(new MemoryStream(File()));
        var absorber = new TextFragmentAbsorber();
        document.Pages.Accept(absorber);
        Assert.Single(absorber.TextFragments.Cast<TextFragment>(), f => f.Text == "Acme Holdings");
        Assert.Equal(Pages, absorber.TextFragments.Cast<TextFragment>().Count(f => f.Text.StartsWith("Statement")));
    }
}
