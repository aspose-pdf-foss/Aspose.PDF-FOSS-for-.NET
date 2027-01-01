using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A segment the text builder writes with a hyperlink is a link over the text it writes.</summary>
public sealed class SegmentHyperlinkTests
{
    [Fact]
    public void ALinkSegmentIsALinkOverItsText()
    {
        using var document = new Document();
        var page = document.Pages.Add();
        var fragment = new TextFragment("Visit us ") { Position = new Position(20, 30) };
        fragment.Segments.Add(new TextSegment("www.example.org/page") { Hyperlink = new WebHyperlink("http://www.example.org/page") });
        new TextBuilder(page).AppendText(fragment);
        var saved = new MemoryStream();
        document.Save(saved);
        saved.Position = 0;

        using var reloaded = new Document(saved);
        var link = Assert.Single(reloaded.Pages[1].Annotations.OfType<LinkAnnotation>());
        Assert.Equal("http://www.example.org/page", Assert.IsType<GoToURIAction>(link.Action).URI);
        var absorber = new TextFragmentAbsorber("www.example.org/page");
        reloaded.Pages[1].Accept(absorber);
        var text = absorber.TextFragments.Cast<TextFragment>().Single().Rectangle!;
        var rect = link.Rect!;
        Assert.InRange(rect.LLX, text.LLX - 1, text.LLX + 1);
        Assert.InRange(rect.URX, text.URX - 2, text.URX + 2);
        // (from the face's descender line, where the text's box opens, to its ascender: 10 pt Helvetica on a baseline at 30)
        Assert.Equal(text.LLY, rect.LLY, 1);
        Assert.InRange(rect.URY, 37, text.URY);
    }

    [Fact]
    public void ASegmentWithoutAHyperlinkMakesNoLink()
    {
        using var document = new Document();
        var page = document.Pages.Add();
        var fragment = new TextFragment("plain ") { Position = new Position(20, 30) };
        fragment.Segments.Add(new TextSegment("words"));
        new TextBuilder(page).AppendText(fragment);
        Assert.Empty(page.Annotations.OfType<LinkAnnotation>());
    }
}
