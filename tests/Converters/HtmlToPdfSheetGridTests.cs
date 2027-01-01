using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A calendar a page's script builds: a grid whose sheet borders and sizes its cells and collapses its borders,
/// its days classed for their fill and height, a day's number bold and its week and holiday in spans of their own.</summary>
public class HtmlToPdfSheetGridTests
{
    private const string Sheet = "body { font-family: Arial, Helvetica, sans-serif; color: #202124; margin: 28px; }"
        + "table.month { border-collapse: collapse; width: 560px; font-size: 12px; }"
        + "th { background: #f1f3f4; color: #5f6368; border: 1px solid #dadce0; width: 80px; }"
        + "td.day { border: 1px solid #dadce0; height: 44px; vertical-align: top; }"
        + "td.holiday { border: 1px solid #dadce0; height: 44px; vertical-align: top; background: #fce8e6; }"
        + "span.event { color: #c5221f; font-size: 10px; } span.week { color: #9aa0a6; font-size: 10px; }";

    private const string Grid = "<table class=\"month\" cellpadding=\"4\" cellspacing=\"0\"><tr><th>Mon</th><th>Tue</th></tr>"
        + "<tr><td class=\"day\"><b>Alpha</b><span class=\"week\">  week 1</span></td><td class=\"day\"><b>5</b></td></tr>"
        + "<tr><td class=\"holiday\"><b>Beta</b><span class=\"week\">  week 3</span><br><span class=\"event\">Holiday name</span></td>"
        + "<td class=\"day\"><b>19</b></td></tr></table>";

    private static Document Load()
    {
        var html = "<!DOCTYPE html><html><head><style>" + Sheet + "</style></head><body><h2>January</h2>" + Grid + "</body></html>";
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static TextFragment Fragment(Document doc, string text)
    {
        var absorber = new TextFragmentAbsorber(text);
        doc.Pages.Accept(absorber);
        return absorber.TextFragments!.Cast<TextFragment>().First();
    }

    private static bool SetsColour(Document doc, string op, double r, double g, double b)
        => doc.Pages.Cast<Page>().SelectMany(p => p.Contents.Cast<Operator>()).Select(o => o.ToString()!.Trim())
            .Any(o => o.Split(' ') is [var rs, var gs, var bs, var name] && name == op && Near(rs, r) && Near(gs, g) && Near(bs, b));

    private static bool Near(string value, double expected)
        => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            && System.Math.Abs(v - expected) < 0.005;

    [Fact]
    public void ACollapsedGridKeepsItsCellsRulesAndTheirHeightIsTheContentBox()
    {
        // the grid went to the bordered grid, which stroked every cell's box apart in black and took the 44 px class
        // height for the whole band: Chrome's row is 44 px of content, the 4 px pads and the shared 1 px rule = 53 px
        using var doc = Load();
        Assert.False(SetsColour(doc, "RG", 0, 0, 0));
        Assert.True(SetsColour(doc, "RG", 0xda / 255.0, 0xdc / 255.0, 0xe0 / 255.0));
        var pitch = Fragment(doc, "Alpha").Position!.YIndent - Fragment(doc, "Beta").Position!.YIndent;
        Assert.InRange(pitch, 39.75 - 0.3, 39.75 + 0.3);
    }

    [Fact]
    public void ALineOfMixedRunsKeepsEachRunsWeightAndALineInOneRunItsInk()
    {
        // a cell whose lines open in two sizes drew each line in its first run's style: the day's bold number made
        // the `week 3` after it bold, and the holiday's line lost its red
        using var doc = Load();
        var week = Fragment(doc, "week 3");
        Assert.DoesNotContain("Bold", week.TextState!.Font!.FontName);
        Assert.InRange(week.TextState.FontSize, 7.4, 7.6);
        Assert.Contains("Bold", Fragment(doc, "Beta").TextState!.Font!.FontName);
        Assert.True(SetsColour(doc, "rg", 0xc5 / 255.0, 0x22 / 255.0, 0x1f / 255.0));
    }

    [Fact]
    public void AGridsCellsInkInTheBodysColourAndLineOnTheCellsOwnStrut()
    {
        // the cells drew black where they inherit the body's #202124; the header row banded 22 px on the win line
        // where a browser's is 23 (14 + the pads + the rule); a 10 px holiday name under the day lined on its own
        // size where a browser's line holds the 12 px cell's strut: 14 px apart, its baseline 11 px down
        using var doc = Load();
        Assert.True(SetsColour(doc, "rg", 0x20 / 255.0, 0x21 / 255.0, 0x24 / 255.0));
        var headerPitch = Fragment(doc, "Mon").Position!.YIndent - Fragment(doc, "Alpha").Position!.YIndent;
        Assert.InRange(headerPitch, 17.25 - 0.3, 17.25 + 0.3);
        var holidayLine = Fragment(doc, "week 3").Position!.YIndent - Fragment(doc, "Holiday name").Position!.YIndent;
        Assert.InRange(holidayLine, 10.5 - 0.3, 10.5 + 0.3);
    }
}
