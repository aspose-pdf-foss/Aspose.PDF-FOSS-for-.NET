using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Facades;
using Xunit;

namespace Aspose.Pdf.Tests.Facades;

/// <summary>A page zoomed by the page editor moves its annotations with its content: the geometry a line, a
/// polyline and an ink annotation are drawn from follows the same transform as a link's rectangle.</summary>
public sealed class ResizedAnnotationGeometryTests
{
    private static Page Zoomed()
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        page.Annotations.Add(new LinkAnnotation(page, new Rectangle(100, 600, 300, 620)));
        page.Annotations.Add(new LineAnnotation(page, new Rectangle(100, 598, 300, 602), new Point(100, 600), new Point(300, 600)));
        page.Annotations.Add(new PolylineAnnotation(page, new Rectangle(100, 600, 300, 620),
            new[] { new Point(100, 600), new Point(300, 600), new Point(300, 620) }));
        page.Annotations.Add(new InkAnnotation(page, new Rectangle(100, 600, 300, 620),
            (System.Collections.Generic.IList<Point[]>)new System.Collections.Generic.List<Point[]> { new[] { new Point(100, 600), new Point(300, 620) } }));
        var editor = new PdfPageEditor();
        editor.BindPdf(new MemoryStream(doc.ToArray()));
        editor.PageSize = new PageSize(800, 1000);
        editor.Zoom = 1.25f;
        var saved = new MemoryStream();
        editor.Save(saved);
        return new Document(new MemoryStream(saved.ToArray())).Pages[1];
    }

    [Fact]
    public void TheDrawnGeometryFollowsTheLinkItUnderlines()
    {
        var page = Zoomed();
        var link = page.Annotations.OfType<LinkAnnotation>().Single().Rect!;
        Assert.NotEqual(100, link.LLX, 1);

        var line = page.Annotations.OfType<LineAnnotation>().Single();
        Assert.Equal((link.LLX, link.LLY, link.URX), (line.Starting.X, line.Starting.Y, line.Ending.X), new Near());

        var vertices = page.Annotations.OfType<PolylineAnnotation>().Single().Vertices;
        Assert.Equal((link.LLX, link.LLY, link.URY), (vertices[0].X, vertices[0].Y, vertices[2].Y), new Near());

        var stroke = page.Annotations.OfType<InkAnnotation>().Single().InkList[0];
        Assert.Equal((link.LLX, link.LLY, link.URY), (stroke[0].X, stroke[0].Y, stroke[1].Y), new Near());
    }

    private sealed class Near : System.Collections.Generic.IEqualityComparer<(double, double, double)>
    {
        public bool Equals((double, double, double) a, (double, double, double) b) =>
            System.Math.Abs(a.Item1 - b.Item1) < 0.01 && System.Math.Abs(a.Item2 - b.Item2) < 0.01 && System.Math.Abs(a.Item3 - b.Item3) < 0.01;
        public int GetHashCode((double, double, double) value) => 0;
    }
}
