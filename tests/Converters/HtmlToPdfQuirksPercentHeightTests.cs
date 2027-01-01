using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A painted block whose height is a percentage: a share of the sheet in a document with no doctype, no height in one that has it.</summary>
public class HtmlToPdfQuirksPercentHeightTests
{
    private const double SheetContentHeightPt = 842 - 72 - 72;

    private static string Page(string doctype, string height) =>
        doctype + "<HTML><head><style>body { font-family: verdana; font-size: 0.80em; background-color: #C3D9FF; padding: 0px; margin: 0px; }"
        + ".dv { width: 600px; height: " + height + "; background-color: red; padding: 0px; margin: 0px; }"
        + "</style></head><body><div class=\"dv\">WORDS</div></body></HTML>";

    /// <summary>The height of the red box on the first page, and the page count.</summary>
    private static (double RedHeightPt, int Pages) Convert(string html)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        using var back = new Document(saved);
        var ops = back.Pages[1].Contents.Cast<Operator>().Select(o => o.ToString()!.Trim()).ToList();
        var red = ops.FindIndex(o => o == "1 0 0 rg");
        Assert.True(red >= 0, "the red box is not painted");
        var box = ops.Skip(red).First(o => o.EndsWith(" re", StringComparison.Ordinal)).Split(' ');
        return (Math.Abs(double.Parse(box[3], CultureInfo.InvariantCulture)), back.Pages.Count);
    }

    [Theory]
    [InlineData("100%", 1.0)]
    [InlineData("50%", 0.5)]
    public void WithoutADoctypeThePercentageIsAShareOfTheSheet(string height, double share)
    {
        var (red, pages) = Convert(Page("", height));
        Assert.Equal(share * SheetContentHeightPt, red, 0);
        Assert.Equal(1, pages);
    }

    [Fact]
    public void WithADoctypeThePercentageGivesNoHeight()
    {
        var (red, _) = Convert(Page("<!DOCTYPE html>", "100%"));
        Assert.InRange(red, 1, 30);
    }

    [Fact]
    public void AStatedLengthIsKeptInEitherDocument()
    {
        Assert.Equal(300 * 0.75, Convert(Page("", "300px")).RedHeightPt, 0);
        Assert.Equal(300 * 0.75, Convert(Page("<!DOCTYPE html>", "300px")).RedHeightPt, 0);
    }
}
