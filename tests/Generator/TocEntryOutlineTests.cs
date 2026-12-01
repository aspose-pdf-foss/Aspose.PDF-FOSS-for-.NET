using System.IO;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>A contents page that asks for bookmarks gets one per entry authored on it: nested by
/// heading level, each opening its destination page, however many pages the list itself takes.</summary>
public class TocEntryOutlineTests
{
    private static Document WithContents(int entries, System.Func<int, int> levelOf)
    {
        var stream = new MemoryStream();
        using (var document = new Document())
        {
            for (var i = 0; i < entries; i++)
                document.Pages.Add().Paragraphs.Add(new TextFragment($"Content of page {i + 1}"));
            var tocPage = document.Pages.Insert(1);
            tocPage.TocInfo = new TocInfo { Title = new TextFragment("Contents"), CopyToOutlines = true };
            for (var number = 2; number <= entries + 1; number++)
            {
                var destination = document.Pages[number];
                var heading = new Heading(levelOf(number - 1)) { TocPage = tocPage, DestinationPage = destination, Top = destination.Rect.Height, IsInList = true };
                heading.Segments.Add(new TextSegment($"Page {number - 1}"));
                tocPage.Paragraphs.Add(heading);
            }
            document.Save(stream);
        }
        return new Document(stream);
    }

    private static int PageOf(OutlineItemCollection item) =>
        Assert.IsType<FitExplicitDestination>(Assert.IsType<GoToAction>(item.Action).Destination).PageNumber;

    [Fact]
    public void EntriesOnOnePage_BecomeBookmarksNestedByLevel()
    {
        using var saved = WithContents(5, entry => entry % 3 == 2 ? 2 : 1);

        Assert.Equal(3, saved.Outlines.Count);
        Assert.Equal("Page 1", saved.Outlines[1].Title);
        Assert.Equal(2, PageOf(saved.Outlines[1]));
        Assert.Equal(1, saved.Outlines[1].Count);
        Assert.Equal("Page 2", saved.Outlines[1][1].Title);
        Assert.Equal(0, saved.Outlines[2].Count);
    }

    [Fact]
    public void AListLongerThanItsPage_KeepsEveryBookmarkOnItsOwnPage()
    {
        const int entries = 150;
        using var saved = WithContents(entries, _ => 1);

        var listPages = saved.Pages.Count - entries;
        Assert.True(listPages > 1);
        Assert.Equal(entries, saved.Outlines.Count);
        Assert.Equal(listPages + 1, PageOf(saved.Outlines[1]));
        Assert.Equal(saved.Pages.Count, PageOf(saved.Outlines[entries]));
    }
}
