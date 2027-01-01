using System.Collections.Generic;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Facades;
using Xunit;

namespace Aspose.Pdf.Tests.Facades;

/// <summary>Resizing a page's contents moves the geometry its annotations are drawn from once, with the
/// content: to 60 % with a fifth of the page as margin on every side, a point (x, y) of a 600 x 800 page goes
/// to (0.6 x + 120, 0.6 y + 160).</summary>
public sealed class ResizedContentsGeometryTests
{
    private static (Document Doc, Page Page) Resized(System.Action<Page> annotate)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        page.SetPageSize(600, 800);
        annotate(page);
        var fifth = PdfFileEditor.ContentsResizeValue.Percents(20);
        new PdfFileEditor().ResizeContents(doc, new PdfFileEditor.ContentsResizeParameters(fifth, null!, fifth, fifth, null!, fifth));
        return (doc, page);
    }

    private static void AssertMoved(Point moved, double x, double y)
    {
        Assert.Equal(0.6 * x + 120, moved.X, 1);
        Assert.Equal(0.6 * y + 160, moved.Y, 1);
    }

    [Fact]
    public void ALinesEndsMoveOnce()
    {
        LineAnnotation line = null!;
        Resized(page => page.Annotations.Add(line = new LineAnnotation(page, Rectangle.Trivial, new Point(70, 420), new Point(500, 750))));
        AssertMoved(line.Starting, 70, 420);
        AssertMoved(line.Ending, 500, 750);
    }

    [Fact]
    public void APolylinesVerticesMoveOnce()
    {
        PolylineAnnotation path = null!;
        Resized(page => page.Annotations.Add(path = new PolylineAnnotation(page, new Rectangle(70, 420, 500, 750),
            new[] { new Point(70, 420), new Point(500, 750) })));
        AssertMoved(path.Vertices[0], 70, 420);
        AssertMoved(path.Vertices[1], 500, 750);
    }

    [Fact]
    public void AnInkAnnotationsStrokesMoveOnce()
    {
        InkAnnotation ink = null!;
        Resized(page => page.Annotations.Add(ink = new InkAnnotation(page, new Rectangle(70, 420, 500, 750),
            (IList<Point[]>)new List<Point[]> { new[] { new Point(70, 420), new Point(500, 750) } })));
        AssertMoved(ink.InkList[0][0], 70, 420);
        AssertMoved(ink.InkList[0][1], 500, 750);
    }
}
