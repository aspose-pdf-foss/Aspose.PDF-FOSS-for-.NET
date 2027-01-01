using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A merge reads the pages it copies from: the source collection is whole afterwards, the page the
/// merge could not copy - one its cross-reference table does not declare - included.</summary>
public sealed class MergedSourcePagesTests
{
    /// <summary>Two pages; the second page's object stands in the file but its cross-reference entry is free.</summary>
    private static Document SourceWithAnUndeclaredPage()
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>",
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
        for (var i = 0; i < offsets.Count; i++)
            pdf.Append(i == 3 ? "0000000000 65535 f \n" : $"{offsets[i]:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(pdf.ToString())));
    }

    [Fact]
    public void TheSourcesPagesAreAllStillThereAfterTheMerge()
    {
        using var source = SourceWithAnUndeclaredPage();
        using var target = new Document();
        var count = source.Pages.Count;
        var before = source.Pages.Count(page => page is not null);

        target.Pages.Add();
        target.Pages.Add(source.Pages);

        Assert.Equal(before, source.Pages.Count(page => page is not null));
        Assert.Equal(count, source.Pages.Count);
    }
}
