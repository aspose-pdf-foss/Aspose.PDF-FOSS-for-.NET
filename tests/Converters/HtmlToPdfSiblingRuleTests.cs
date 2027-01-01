using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>Rules that count an element's siblings, on a page the column formatter lays out (it holds a flex row).</summary>
public class HtmlToPdfSiblingRuleTests
{
    private static Document Load(string sheet, string body)
    {
        var html = "<!DOCTYPE html><html><head><style>body { font-family: Arial; font-size: 13px; margin: 0 } .rowx { display: flex } .rowx div { width: 50% }"
            + ".narrow { width: 150pt } p { margin: 0 } .b { width: 200px; height: 20px }" + sheet + "</style></head><body>"
            + "<div class=\"rowx\"><div>Left</div><div>Right</div></div>" + body + "<div class=\"narrow\"><p>Closing words.</p></div></body></html>";
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());
        var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    /// <summary>How many rectangles the first page fills in a colour.</summary>
    private static int Fills(Document doc, int r, int g, int b)
    {
        var count = 0;
        var pending = 0;
        var colour = (R: 0.0, G: 0.0, B: 0.0);
        foreach (Operator op in doc.Pages[1].Contents)
        {
            switch (op)
            {
                case Aspose.Pdf.Operators.SetRGBColor fill: colour = (fill.R, fill.G, fill.B); break;
                case Aspose.Pdf.Operators.Re: pending++; break;
                case Aspose.Pdf.Operators.Fill:
                    if (Math.Abs(colour.R * 255 - r) < 1.5 && Math.Abs(colour.G * 255 - g) < 1.5 && Math.Abs(colour.B * 255 - b) < 1.5) count += pending;
                    pending = 0;
                    break;
                case Aspose.Pdf.Operators.Stroke or Aspose.Pdf.Operators.EndPath or Aspose.Pdf.Operators.Clip: pending = 0; break;
            }
        }
        return count;
    }

    private static string Boxes(int n) => "<div class=\"list\">" + string.Concat(Enumerable.Range(1, n).Select(i => "<div class=\"b\">box " + i + "</div>")) + "</div>";

    [Theory]
    [InlineData(".list .b:nth-child(even) { background: #FF0000 }", 6)]
    [InlineData(".list .b:nth-child(3n+1) { background: #FF0000 }", 4)]
    [InlineData(".list .b:first-child { background: #FF0000 }", 1)]
    [InlineData(".list .b:last-child { background: #FF0000 }", 1)]
    [InlineData(".list .b + .b { background: #FF0000 }", 11)]
    [InlineData(".list .b:first-child ~ .b { background: #FF0000 }", 11)]
    [InlineData(".list .b:nth-of-type(odd) { background: #FF0000 }", 6)]
    public void ARuleThatCountsSiblingsReachesTheElementsItNames(string rule, int expected)
    {
        using var doc = Load(rule, Boxes(12));
        Assert.Equal(expected, Fills(doc, 0xFF, 0x00, 0x00));
    }

    [Fact]
    public void AGeneratedBoxIsNoSiblingOfTheContainersChildren()
    {
        // the container closes with a clearing pseudo-element: its last real child is still its last child
        using var doc = Load(".list:after { content: ''; display: block; clear: both } .list .b:last-child { background: #FF0000 }"
            + ".list .b:nth-child(odd) { color: #000000 }", Boxes(5));
        Assert.Equal(1, Fills(doc, 0xFF, 0x00, 0x00));
    }

    private static long AllocatedConverting(int rows)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        using var doc = Load(".list .b { height: 1px } .list .b:nth-child(even) { background: #FF0000 }", Boxes(rows));
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Fact]
    public void ALongRunOfSiblingsCostsInProportionToItsLength()
    {
        // every row of one parent is asked for its place among its siblings: twice the rows must not cost four
        // times the memory (allocation is counted, not time, so a loaded machine reads the same)
        AllocatedConverting(50);
        var one = AllocatedConverting(1500);
        var two = AllocatedConverting(3000);
        Assert.True(two < one * 2.8, $"1500 rows allocated {one >> 20} MB, 3000 rows {two >> 20} MB");
    }
}
