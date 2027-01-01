using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Operators;
using Xunit;

namespace Aspose.Pdf.Tests.Stamps;

/// <summary>A page stamp is drawn at the zoom and the turn it is given, and the links it carries stand where
/// the stamped page shows the text they cover; a page that is flattened keeps its links.</summary>
public sealed class PageStampLinkPlacementTests
{
    private static Document Source()
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        page.Paragraphs.Add(new Aspose.Pdf.Text.TextFragment("a page with a link"));
        page.Annotations.Add(new LinkAnnotation(page, new Rectangle(100, 700, 200, 720)) { Action = new GoToURIAction("https://example.org/") });
        return new Document(new MemoryStream(doc.ToArray()));
    }

    private static (Matrix Placement, Rectangle Link) Stamped(System.Action<PdfPageStamp> shape, System.Action<Document>? prepare = null)
    {
        var source = Source();
        prepare?.Invoke(source);
        var stamp = new PdfPageStamp(source.Pages[1]);
        shape(stamp);
        var target = new Document();
        target.Pages.Add().AddStamp(stamp);
        var page = new Document(new MemoryStream(target.ToArray())).Pages[1];
        return (page.Contents.OfType<ConcatenateMatrix>().Last().Matrix, page.Annotations.OfType<LinkAnnotation>().Single().Rect!);
    }

    [Fact]
    public void AZoomedStampIsDrawnSmallerAndItsLinkWithIt()
    {
        var (m, link) = Stamped(s => s.Zoom = 0.5);
        Assert.Equal((0.5, 0.5), (m.A, m.D));
        Assert.Equal((50, 350, 100, 360), (link.LLX, link.LLY, link.URX, link.URY));
    }

    [Fact]
    public void ATurnedStampKeepsItsCornerAndItsLinkTurnsWithIt()
    {
        var (m, link) = Stamped(s => s.RotateAngle = 90);
        Assert.Equal((0, 1, -1, 0), (System.Math.Round(m.A, 6), System.Math.Round(m.B, 6), System.Math.Round(m.C, 6), System.Math.Round(m.D, 6)));
        // (x, y) of the page lands at (E - y, x): the link's box 100..200 x 700..720 turns to E-720..E-700 x 100..200.
        Assert.Equal((m.E - 720, 100, m.E - 700, 200), (link.LLX, link.LLY, link.URX, link.URY), new Near());
    }

    [Fact]
    public void APlainStampLeavesItsLinkWhereItWas()
    {
        var (_, link) = Stamped(_ => { });
        Assert.Equal((100, 700, 200, 720), (link.LLX, link.LLY, link.URX, link.URY));
    }

    [Fact]
    public void AFlattenedPageKeepsItsLinks()
    {
        var (_, link) = Stamped(_ => { }, source => source.Flatten());
        Assert.Equal((100, 700, 200, 720), (link.LLX, link.LLY, link.URX, link.URY));
    }

    private sealed class Near : System.Collections.Generic.IEqualityComparer<(double, double, double, double)>
    {
        public bool Equals((double, double, double, double) a, (double, double, double, double) b) =>
            System.Math.Abs(a.Item1 - b.Item1) < 0.01 && System.Math.Abs(a.Item2 - b.Item2) < 0.01
            && System.Math.Abs(a.Item3 - b.Item3) < 0.01 && System.Math.Abs(a.Item4 - b.Item4) < 0.01;
        public int GetHashCode((double, double, double, double) value) => 0;
    }
}
