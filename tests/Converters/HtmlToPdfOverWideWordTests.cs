using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>On a page whose lines are measured in the page's own face, a block holding a word wider than its box
/// keeps the box: the word is cut where the box ends - whether or not the block asks for breaks inside its words
/// (`overflow-wrap`, `word-wrap`, `word-break`) - every letter of it drawn on the sheet, a dashed string broken
/// after its dashes with no character lost, and the page's other blocks wrapped at their own width.</summary>
public class HtmlToPdfOverWideWordTests
{
    private const int LongWord = 249;
    private const int Sentences = 25;
    private const int DashedPieces = 40;
    private const double Tolerance = 0.5;
    private const char Ethiopic = (char)0x1208;
    private const string Sheet = "html, body, div, p, h3 { margin: 0 } html, body { font-family: helvetica, arial, sans-serif; width: 100%; font-size: 13px }";

    private static (double SheetRight, TextFragment[] Fragments) Converted(string rule, string body)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            "<html><head><style>" + Sheet + " " + rule + "</style></head><body><h3>Report</h3>" + body + "</body></html>")), new HtmlLoadOptions());
        var absorber = new TextFragmentAbsorber();
        doc.Pages.Accept(absorber);
        return (doc.Pages[1].MediaBox.URX, absorber.TextFragments.Cast<TextFragment>().ToArray());
    }

    private static void AssertOnTheSheet(double sheetRight, TextFragment[] fragments) =>
        Assert.All(fragments, fragment => Assert.True(fragment.Rectangle is { } box && box.URX <= sheetRight + Tolerance,
            $"'{fragment.Text[..System.Math.Min(fragment.Text.Length, 24)]}' ends at {fragment.Rectangle?.URX} past the sheet's {sheetRight}"));

    [Theory]
    [InlineData("", "<div>{0}</div>")]
    [InlineData("", "<div style=\"overflow-wrap: break-word\">{0}</div>")]
    [InlineData(".w { word-wrap: break-word !important }", "<div class=\"w\">{0}</div>")]
    [InlineData("", "<div style=\"word-break: break-all\"><p>Lead words {0} tail words</p></div>")]
    public void AWordWiderThanItsBox_IsCutWhereTheBoxEnds_EveryLetterOnTheSheet_TheOtherBlocksKeepTheirLines(string rule, string block)
    {
        var prose = string.Join(" ", Enumerable.Repeat("plain text runs on", Sentences));
        var (sheetRight, fragments) = Converted(rule, string.Format(block, new string('b', LongWord)) + "<p>" + prose + "</p>");
        Assert.Equal(LongWord, fragments.Sum(fragment => fragment.Text.Count(letter => letter == 'b')));
        Assert.True(fragments.Count(fragment => fragment.Text.Contains("bbb")) > 1, "the long word stands on one line");
        Assert.Equal(Sentences, fragments.Sum(fragment => fragment.Text.Split(' ').Count(text => text == "plain")));
        AssertOnTheSheet(sheetRight, fragments);
    }

    [Fact]
    public void ADashedStringWiderThanItsBox_BreaksAfterItsDashes_NoCharacterLost()
    {
        var dashed = string.Join("-", Enumerable.Range(1, DashedPieces).Select(i => "seg" + i + "ment"));
        var (sheetRight, fragments) = Converted("", "<p>Link: " + dashed + " ends here</p>");
        var drawn = string.Concat(fragments.Select(fragment => fragment.Text)).Replace(" ", "");
        Assert.Contains(dashed, drawn);
        var lines = fragments.Where(fragment => fragment.Text.Contains("ment")).ToArray();
        Assert.True(lines.Length > 1, "the dashed string stands on one line");
        // (every line of it but the last ends after a dash, none inside a piece)
        Assert.All(lines.Take(lines.Length - 1), line => Assert.EndsWith("-", line.Text.TrimEnd()));
        AssertOnTheSheet(sheetRight, fragments);
    }

    /// <summary>A string of letters the page face lacks is drawn in a fallback face whose letters are wider:
    /// it is cut by that face's widths, so its lines end inside the box and not past the sheet's edge.</summary>
    [Fact]
    public void AStringTheFallbackFaceDraws_IsCutByThatFacesWidths()
    {
        // (the Ethiopic face a Windows system ships; where it is not installed the string has no face to be cut by)
        if (!File.Exists(Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Fonts), "ebrima.ttf"))) return;
        var (sheetRight, fragments) = Converted("", "<div>" + new string(Ethiopic, LongWord) + "</div><p>plain text runs on</p>");
        Assert.True(fragments.Count(fragment => fragment.Text.Contains(Ethiopic)) > 1, "the string stands on one line");
        var margin = fragments.First(fragment => fragment.Text.StartsWith("plain")).Rectangle is { } plain ? plain.LLX : 0;
        Assert.All(fragments, fragment => Assert.True(fragment.Rectangle is { } box && box.URX <= sheetRight - margin + Tolerance,
            $"a line ends at {fragment.Rectangle?.URX}, past the box's {sheetRight - margin}"));
    }
}
