using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A watermark annotation reads upright on the page as it is shown: on a page a viewer turns by its
/// /Rotate, the text is laid turned against the page, from the corner that shows as the box's lower left.</summary>
public sealed class WatermarkOnTurnedPageTests
{
    private static ConcatenateMatrix? FirstMatrix(Rotation turn)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        page.Rotate = turn;
        var watermark = new WatermarkAnnotation(page, new Rectangle(100, 100, 400, 200));
        page.Annotations.Add(watermark);
        watermark.SetTextAndState(new[] { "MARK" }, new TextState { FontSize = 20 });
        return watermark.NormalAppearance!.Contents.OfType<ConcatenateMatrix>().FirstOrDefault();
    }

    [Fact]
    public void OnAnUprightPageTheTextIsLaidInThePagesOwnFrame() => Assert.Null(FirstMatrix(Rotation.None));

    [Theory]
    [InlineData(Rotation.on90, 0, 1, -1, 0, 300, 0)]
    [InlineData(Rotation.on180, -1, 0, 0, -1, 300, 100)]
    [InlineData(Rotation.on270, 0, -1, 1, 0, 0, 100)]
    public void OnATurnedPageTheTextIsTurnedAgainstIt(Rotation turn, double a, double b, double c, double d, double e, double f)
    {
        var m = FirstMatrix(turn)!.Matrix;
        Assert.Equal((a, b, c, d, e, f), (m.A, m.B, m.C, m.D, m.E, m.F));
    }
}
