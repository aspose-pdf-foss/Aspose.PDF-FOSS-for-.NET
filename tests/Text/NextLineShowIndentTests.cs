using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>Lines shown by the move-to-next-line-and-show operator stand at their own column of the page's text,
/// as the line before them that a show operator drew: a column of item numbers keeps one indent.</summary>
public sealed class NextLineShowIndentTests
{
    [Fact]
    public void LinesTheNextLineOperatorShowsKeepTheirColumn()
    {
        using var document = new Document(new MemoryStream(RawPage.Build(
            "BT /F1 8 Tf 1 0 0 1 40 700 Tm (Notes of the sheet) Tj ET\n"
            + "BT /F1 8 Tf 1 0 0 1 140 660 Tm (1.) Tj 30 TL (2.) ' (3.) ' ET\n", "<< /Font << /F1 5 0 R >> >>",
            new RawPage.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"))));
        var absorber = new TextAbsorber();
        document.Pages[1].Accept(absorber);
        var numbers = absorber.Text.Split('\n').Where(l => l.TrimEnd().EndsWith(".")).ToArray();
        Assert.Equal(new[] { "1.", "2.", "3." }, numbers.Select(l => l.Trim()));
        var indent = numbers[0].Length - numbers[0].TrimStart().Length;
        Assert.True(indent > 0);
        Assert.All(numbers, l => Assert.Equal(indent, l.Length - l.TrimStart().Length));
    }
}
