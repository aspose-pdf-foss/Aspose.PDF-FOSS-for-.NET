using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>The text of a drawn rectangle stands at the top, the middle or the bottom of the rectangle by the
/// text's vertical alignment, the middle when it names none.</summary>
public sealed class ShapeLabelVerticalAlignmentTests
{
    private const float BoxBottom = 400;
    private const float BoxHeight = 80;

    private static double BaselineOf(VerticalAlignment? alignment)
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.PageInfo.Margin = new MarginInfo(0, 0, 0, 0);
        var canvas = new Aspose.Pdf.Drawing.Graph((float)page.PageInfo.Width, (float)page.PageInfo.Height);
        var box = new Aspose.Pdf.Drawing.Rectangle(100, BoxBottom, 200, BoxHeight) { Text = new TextFragment("Label") };
        if (alignment is { } chosen) box.Text.VerticalAlignment = chosen;
        canvas.Shapes.Add(box);
        page.Paragraphs.Add(canvas);
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(saved);
        var absorber = new TextFragmentAbsorber("Label");
        reopened.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments.Cast<TextFragment>()).BaselinePosition!.YIndent;
    }

    [Fact]
    public void TheLabelStandsWhereItsVerticalAlignmentPutsIt()
    {
        double top = BaselineOf(VerticalAlignment.Top), middle = BaselineOf(null), bottom = BaselineOf(VerticalAlignment.Bottom);
        // A 10 pt line: the block is 10 pt tall, so its seats are (80 - 10) / 2 = 35 pt apart.
        Assert.Equal(35, top - middle, 0);
        Assert.Equal(35, middle - bottom, 0);
        Assert.Equal(middle, BaselineOf(VerticalAlignment.Center), 1);
    }
}
