using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A table row whose lines stand in CSS line boxes taller than the row's uniform pitch - a table typed at
/// one size whose cells' runs are typed larger - and which does not fit the space left on its page is cut where those
/// boxes end: no line of it is drawn past the bottom margin, every line is drawn once, and the table after it
/// follows its last line.</summary>
public class HtmlToPdfRowCutAtLineBoxesTests
{
    private const int Sentences = 40;
    private const int RowsAbove = 6;
    private const double Tolerance = 0.5;
    // A page of a sheet whose descendant rules keep it off the browser-boxed grids, its table typed smaller than
    // the runs of its cells.
    private const string Sheet = "table { width: 740px; margin: 0 auto 25px; font: 15px \"Arial\" } td,th { padding: 3px 0 0; vertical-align: top }"
                                 + " td span { font: 16px \"Arial\" } .lead b { font-family: \"Arial\" } .page .logo img { width: 50% }";

    private static Rectangle[] Found(Page page, string word)
    {
        var absorber = new TextFragmentAbsorber(word);
        page.Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().Select(fragment => fragment.Rectangle).OfType<Rectangle>().ToArray();
    }

    [Fact]
    public void TheRowIsCutWhereItsLineBoxesEnd_NoLinePastTheBottomMargin_TheNextTableUnderItsLastLine()
    {
        var text = string.Join(" ", Enumerable.Range(1, Sentences).Select(i => $"Sentence {i} of the essay runs on long enough to fill most of one line of the table."));
        var rowsAbove = string.Concat(Enumerable.Range(1, RowsAbove).Select(i => $"<tr><td>Short answer {i}</td></tr>"));
        var options = new HtmlLoadOptions();
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            "<html><head><style>" + Sheet + "</style></head><body><div class=\"lead\"><b>Heading</b></div>"
            + "<table cellpadding=\"10\" cellspacing=\"0\"><tr><th>WRITING</th></tr>" + rowsAbove + "<tr><td><span>" + text + " Lastword</span></td></tr></table>"
            + "<table cellpadding=\"10\" cellspacing=\"0\"><tr><th>Afterwards</th></tr><tr><td>Closing answer</td></tr></table></body></html>")), options);
        var bottomMargin = options.PageInfo.Margin.Bottom;
        Assert.True(bottomMargin > 0);
        var sentences = doc.Pages.SelectMany(page => Found(page, "Sentence")).ToArray();
        Assert.Equal(Sentences, sentences.Length);
        Assert.All(sentences, word => Assert.True(word.LLY >= bottomMargin - Tolerance, $"a line at {word.LLY} under the bottom margin {bottomMargin}"));
        var last = doc.Pages[doc.Pages.Count];
        Assert.True(Assert.Single(Found(last, "Afterwards")).URY < Assert.Single(Found(last, "Lastword")).LLY);
    }
}
