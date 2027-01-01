using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using Aspose.Pdf.Printing;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Printing;

/// <summary>
/// A job prints its copies itself, one after another, so on a printer that prints both sides of the sheet it has to
/// turn the sheet between them: a copy of an odd number of pages is closed by an empty back, or the next copy
/// begins on it - three copies of a one-page letter came out as one sheet printed on both sides and a second one.
/// </summary>
[SupportedOSPlatform("windows")]
public class DuplexCopiesTests
{
    private static List<PdfPrintJob.PrintedPage> Sides(Document document, int pages, int copies)
    {
        var sides = new List<PdfPrintJob.PrintedPage>();
        for (var copy = 1; copy <= copies; copy++)
            for (var page = 1; page <= pages; page++)
                sides.Add(new PdfPrintJob.PrintedPage(document, page, page, pages, copy, copies));
        return sides;
    }

    /// <summary>The job's sides as text: a page by its number, an empty back as a dash.</summary>
    private static string Shape(IEnumerable<PdfPrintJob.PrintedPage> sides) =>
        string.Join(" ", sides.Select(side => side.Blank ? "-" : side.PageNumber.ToString()));

    [WindowsOnlyFact]
    public void AnOddCopyIsClosedByAnEmptyBackAndTheLastCopyIsNot()
    {
        using var document = new Document();
        var cases = new (int Pages, int Copies, string Expected)[]
        {
            (1, 3, "1 - 1 - 1"), (3, 2, "1 2 3 - 1 2 3"), (2, 3, "1 2 1 2 1 2"), (1, 1, "1"), (5, 1, "1 2 3 4 5"),
        };

        foreach (var (pages, copies, expected) in cases)
            Assert.Equal(expected, Shape(PdfPrintJob.ClosingOddCopies(Sides(document, pages, copies))));
    }

    [WindowsOnlyFact]
    public void AnEmptyBackBelongsToTheCopyItCloses()
    {
        using var document = new Document();

        var closed = PdfPrintJob.ClosingOddCopies(Sides(document, pages: 1, copies: 2));

        Assert.Equal((1, 2), (closed[1].CurrentCopy, closed[1].TotalCopies));
        Assert.True(closed[1].Blank);
        Assert.False(closed[2].Blank);
    }
}
