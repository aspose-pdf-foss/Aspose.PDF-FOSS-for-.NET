using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A sheet drawn cell by cell - thousands of runs, a hundred to a line: a phrase is found on it in the
/// time its text takes to read. The search text of a phrase keeps no line sentinels, and reading the whole of
/// it again for every run made the search quadratic in the page's runs (minutes on a page of seventy thousand).</summary>
public sealed class PhraseSearchOnABigPageTests
{
    private const string Fonts = "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";
    private const int Rows = 250;
    private const int Columns = 100;

    private static byte[] Sheet()
    {
        var content = new StringBuilder();
        for (var row = 0; row < Rows; row++)
            for (var column = 0; column < Columns; column++)
                content.Append("BT /F1 2 Tf 1 0 0 1 ").Append(10 + column * 5.8).Append(' ').Append(780 - row * 3)
                    .Append(" Tm (c").Append(row * Columns + column).Append(") Tj ET\n");
        return RawPage.Build(content.ToString(), Fonts);
    }

    [Fact]
    public void APhraseIsFoundAmongTwentyFiveThousandRunsInTheTimeTheyTakeToRead()
    {
        using var doc = new Document(new MemoryStream(Sheet()));
        var page = doc.Pages[1];
        var all = new TextFragmentAbsorber();
        var reading = Stopwatch.StartNew();
        page.Accept(all);
        reading.Stop();
        Assert.Equal(Rows * Columns, all.TextFragments.Count);

        var last = "c" + (Rows * Columns - 1);
        var phrase = new TextFragmentAbsorber(last);
        var searching = Stopwatch.StartNew();
        page.Accept(phrase);
        searching.Stop();
        Assert.Equal(last, Assert.Single(phrase.TextFragments.Cast<TextFragment>()).Text);
        // Reading every run takes a fraction of a second; the quadratic search took tens of seconds here.
        // A generous bound of a few readings (and never under two seconds) keeps a loaded machine green.
        var bound = System.Math.Max(2000, reading.ElapsedMilliseconds * 10);
        Assert.True(searching.ElapsedMilliseconds < bound,
            $"phrase search {searching.ElapsedMilliseconds} ms against {reading.ElapsedMilliseconds} ms to read the page");
    }

    [Fact]
    public void ARunDrawnLeftOfItsLineStillReadsBeforeIt()
    {
        // The value is drawn before its label, to the label's right: the search text reads label first.
        const string content = "BT /F1 12 Tf 1 0 0 1 200 700 Tm (305728164) Tj ET\nBT /F1 12 Tf 1 0 0 1 100 700 Tm (Number:) Tj ET\n";
        using var doc = new Document(new MemoryStream(RawPage.Build(content, Fonts)));
        var phrase = new TextFragmentAbsorber("Number: 305728164");
        doc.Pages[1].Accept(phrase);
        Assert.Single(phrase.TextFragments.Cast<TextFragment>());
    }
}
