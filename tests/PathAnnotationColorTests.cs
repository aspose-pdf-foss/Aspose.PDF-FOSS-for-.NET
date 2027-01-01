using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Operators;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A colour set on a polyline or a line that already shows an appearance is painted again with
/// everything the annotation says: a polyline keeps the arrow heads its endings name, and an interior
/// colour is written as shares of one.</summary>
public sealed class PathAnnotationColorTests
{
    private static PolylineAnnotation ReloadedPolyline(Action<PolylineAnnotation> shape)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        var line = new PolylineAnnotation(page, new Rectangle(90, 90, 310, 210),
            new[] { new Point(100, 100), new Point(200, 200), new Point(300, 100) });
        shape(line);
        page.Annotations.Add(line);
        var reloaded = Document.Open(doc.ToArray());
        return (PolylineAnnotation)reloaded.Pages[1].Annotations[1];
    }

    [Fact]
    public void APolylineRepaintedInANewColourKeepsItsClosedArrowHeads()
    {
        var line = ReloadedPolyline(l => { l.StartingStyle = LineEnding.ClosedArrow; l.EndingStyle = LineEnding.ClosedArrow; l.UpdateAppearances(); });
        line.Color = Color.Magenta;
        line.InteriorColor = Color.Magenta;

        var operators = line.NormalAppearance!.Contents.ToList();
        Assert.Equal(2, operators.Count(o => o is ClosePath));
        Assert.Equal(2, operators.Count(o => o is FillStroke));
        Assert.Equal(LineEnding.ClosedArrow, line.StartingStyle);
        Assert.Equal(LineEnding.ClosedArrow, line.EndingStyle);
    }

    [Fact]
    public void APolylineWithNoEndingsIsItsPathAlone()
    {
        var line = ReloadedPolyline(l => l.UpdateAppearances());
        line.Color = Color.Magenta;
        Assert.DoesNotContain(line.NormalAppearance!.Contents.ToList(), o => o is ClosePath);
    }

    [Fact]
    public void ALinesInteriorColourIsWrittenAsSharesOfOne()
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        var line = new LineAnnotation(page, new Rectangle(90, 90, 310, 110), new Point(100, 100), new Point(300, 100))
        {
            InteriorColor = Color.Magenta,
        };
        page.Annotations.Add(line);
        var reloaded = Document.Open(doc.ToArray());
        var interior = ((LineAnnotation)reloaded.Pages[1].Annotations[1]).InteriorColor!;
        Assert.Equal((255, 0, 255), (interior.R, interior.G, interior.B));
    }
}
