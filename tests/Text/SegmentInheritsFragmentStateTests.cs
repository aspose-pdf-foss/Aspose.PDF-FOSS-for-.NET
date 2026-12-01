using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>The segment a fragment starts with reports the fragment's face, size and
/// colour, and follows later changes to them, until the segment is given values of its own.</summary>
public sealed class SegmentInheritsFragmentStateTests
{
    [Fact]
    public void SegmentReportsTheFragmentsFaceSizeAndColour()
    {
        var fragment = new TextFragment("Hello wide world");
        fragment.TextState.Font = FontRepository.FindFont("Times New Roman");
        fragment.TextState.FontSize = 18;
        fragment.TextState.ForegroundColor = Color.Red;

        var segment = fragment.Segments[1].TextState;
        Assert.NotEqual("Helvetica", segment.Font?.FontName);
        Assert.Equal(fragment.TextState.Font!.FontName, segment.Font?.FontName);
        Assert.Equal(fragment.TextState.Font.FontName, segment.FontName);
        Assert.Equal(18, segment.FontSize);
        Assert.Equal(Color.Red.ToString(), segment.ForegroundColor?.ToString());
        // Code that measures per segment gets the fragment's widths.
        Assert.Equal(fragment.TextState.MeasureString("Hello"), segment.MeasureString("Hello"), 6);
    }

    [Fact]
    public void SegmentFollowsAChangeMadeAfterItWasRead()
    {
        var late = new TextFragment("Hello");
        _ = late.Segments[1];
        late.TextState.FontSize = 18;
        Assert.Equal(18, late.Segments[1].TextState.FontSize);

        late.TextState.FontSize = 7;
        late.TextState.ForegroundColor = Color.Blue;
        Assert.Equal(7, late.Segments[1].TextState.FontSize);
        Assert.Equal(Color.Blue.ToString(), late.Segments[1].TextState.ForegroundColor?.ToString());
    }

    [Fact]
    public void FragmentStateGivenAtConstructionIsReported()
    {
        var state = new TextState { FontSize = 14, ForegroundColor = Color.Green };
        var fragment = new TextFragment("Hello", rectangle: null, textState: state);
        Assert.Equal(14, fragment.Segments[1].TextState.FontSize);
        Assert.Equal(Color.Green.ToString(), fragment.Segments[1].TextState.ForegroundColor?.ToString());
    }

    [Fact]
    public void AValueSetOnTheSegmentStaysItsOwn()
    {
        var fragment = new TextFragment("Hello");
        var segment = fragment.Segments[1].TextState;
        segment.FontSize = 9;
        segment.ForegroundColor = Color.Blue;
        segment.Font = FontRepository.FindFont("Courier");

        fragment.TextState.FontSize = 20;
        fragment.TextState.ForegroundColor = Color.Red;
        fragment.TextState.Font = FontRepository.FindFont("Helvetica");

        Assert.Equal(9, segment.FontSize);
        Assert.Equal(Color.Blue.ToString(), segment.ForegroundColor?.ToString());
        Assert.Equal("Courier", segment.Font?.FontName);
        Assert.Equal("Courier", segment.FontName);
    }

    [Fact]
    public void ASegmentRemovedFromItsFragmentStopsFollowingIt()
    {
        var fragment = new TextFragment("Hello");
        var segment = fragment.Segments[1];
        fragment.Segments.Delete(1);
        fragment.TextState.FontSize = 20;
        Assert.Equal(10, segment.TextState.FontSize);
    }

    [Fact]
    public void AFragmentWithItsStateSetAfterwardsStillDrawsIt()
    {
        using var ms = new MemoryStream();
        using (var doc = new Document())
        {
            var page = doc.Pages.Add();
            var fragment = new TextFragment("Hello wide world");
            _ = fragment.Segments[1].TextState.FontSize;
            fragment.TextState.Font = FontRepository.FindFont("Courier");
            fragment.TextState.FontSize = 18;
            fragment.TextState.ForegroundColor = Color.Red;
            page.Paragraphs.Add(fragment);
            doc.Save(ms);
        }

        ms.Position = 0;
        using var read = new Document(ms);
        var absorber = new TextFragmentAbsorber("Hello wide world");
        read.Pages[1].Accept(absorber);
        Assert.Single(absorber.TextFragments);
        var found = absorber.TextFragments[1].TextState;
        Assert.Equal(18, found.FontSize, 3);
        Assert.Contains("Courier", found.Font?.FontName);
        Assert.Equal(Color.Red.ToString(), found.ForegroundColor?.ToString());
    }
}
