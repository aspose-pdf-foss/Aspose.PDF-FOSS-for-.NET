using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A fragment appended by the text builder with segments added after its first: a segment given no
/// position of its own follows the segment before it on the fragment's baseline; one given a position sits there.</summary>
public sealed class UnpositionedSegmentSeatTests
{
    private const double X = 100, Y = 550;

    private static TextFragment[] Appended(params TextSegment[] later)
    {
        using var document = new Document();
        var page = document.Pages.Add();
        var fragment = new TextFragment("Visit us ") { Position = new Position(X, Y) };
        foreach (var segment in later) fragment.Segments.Add(segment);
        new TextBuilder(page).AppendText(fragment);
        var saved = new MemoryStream();
        document.Save(saved);
        saved.Position = 0;
        var reloaded = new Document(saved);
        var absorber = new TextFragmentAbsorber();
        reloaded.Pages[1].Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().OrderBy(f => f.Rectangle!.LLX).ToArray();
    }

    [Fact]
    public void LaterSegmentsFollowOnTheFragmentsBaseline()
    {
        var bigger = new TextSegment("often");
        bigger.TextState.FontSize = 16;
        var runs = Appended(bigger, new TextSegment(" here"));
        var text = string.Concat(runs.Select(r => r.Text));
        Assert.Equal("Visit us often here", text);
        Assert.All(runs, r => Assert.Equal(Y, r.Position!.YIndent, 0));
        Assert.Equal(X, runs[0].Rectangle!.LLX, 0);
        Assert.True(runs[^1].Rectangle!.URX > X + 70, "the line runs on to the right of where it starts");
    }

    [Fact]
    public void ASegmentWithItsOwnPositionSitsThere()
    {
        var placed = new TextSegment("elsewhere") { Position = new Position(300, 400) };
        var runs = Appended(placed);
        var moved = Assert.Single(runs, r => r.Text.Contains("elsewhere"));
        Assert.Equal(300, moved.Rectangle!.LLX, 0);
        Assert.Equal(400, moved.Position!.YIndent, 0);
    }
}
