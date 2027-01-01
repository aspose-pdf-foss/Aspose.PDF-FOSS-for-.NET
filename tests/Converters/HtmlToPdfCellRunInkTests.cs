using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A table cell's ink run by run: an inline element's colour is the colour of what it holds, the text
/// before and after it keeping the cell's; and a column is fitted to its cells' runs each in its own weight and size.</summary>
public class HtmlToPdfCellRunInkTests
{
    private const string Red = "ff0000";
    private const string Blue = "0000ff";
    private const string Black = "000000";

    private static Document Load(string cell, string cellStyle = "")
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            "<!DOCTYPE html><html><head><style>td { border: 1px solid #999 }</style></head><body><p>before</p><table><tr><td"
            + (cellStyle.Length > 0 ? " style=\"" + cellStyle + "\"" : "") + ">" + cell + "</td><td>Other</td></tr></table></body></html>")), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static TextFragment Found(Document doc, string phrase)
    {
        var absorber = new TextFragmentAbsorber(phrase);
        doc.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments!.Cast<TextFragment>());
    }

    private static string InkOf(Document doc, string word)
    {
        var colour = Found(doc, word).TextState.ForegroundColor;
        if (colour is null) return Black;
        return ((int)colour.R).ToString("x2") + ((int)colour.G).ToString("x2") + ((int)colour.B).ToString("x2");
    }

    [Theory]
    [InlineData("<span style=\"color: #ff0000\">Mark</span> plain tail", "", Black)]
    [InlineData("Plain <span style=\"color: #ff0000\">Mark</span> tail", "", Black)]
    [InlineData("Plain <font color=\"#ff0000\">Mark</font> tail", "", Black)]
    [InlineData("Plain <a href=\"https://example.com/\" style=\"color: #ff0000\">Mark</a> tail", "", Black)]
    [InlineData("Plain <span style=\"color: #ff0000\">Mark</span> tail", "color: #0000ff", Blue)]
    [InlineData("Plain <b><span style=\"color: #ff0000\">Mark</span></b> tail", "", Black)]
    public void AnInlineElementsColour_IsTheColourOfWhatItHolds_TheRestOfTheCellKeepsItsOwn(string cell, string cellStyle, string rest)
    {
        using var doc = Load(cell, cellStyle);
        Assert.Equal(Red, InkOf(doc, "Mark"));
        Assert.Equal(rest, InkOf(doc, "tail"));
        Assert.Equal(Black, InkOf(doc, "Other"));
    }

    [Theory]
    [InlineData("Plain <b>bold words in the middle</b> and a tail")]
    [InlineData("First line<br>Plain <b>bold words in the middle</b> and a tail")]
    [InlineData("Plain <span style=\"font-size: 20px\">large words in the middle</span> and a tail")]
    public void ACellOfSeveralStyles_IsFittedRunByRun_AndKeepsItsLine(string cell)
    {
        using var doc = Load(cell);
        Assert.Equal(Found(doc, "Plain").Rectangle!.LLY, Found(doc, "tail").Rectangle!.LLY, 1);
        Found(doc, "Other");
    }
}
