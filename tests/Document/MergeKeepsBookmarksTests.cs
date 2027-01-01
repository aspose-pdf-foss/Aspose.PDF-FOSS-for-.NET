using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Facades;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>Documents merged into one keep their bookmarks: each merged document's outline follows the
/// target's own, and its bookmarks open the copies of their pages - a bookmark on the first page of a
/// document merged after three pages opens page four. Merging used to bring the pages alone.</summary>
public class MergeKeepsBookmarksTests
{
    private static Document Bookmarked(string title, int pages, int bookmarkedPage)
    {
        using var blank = Document.Create();
        for (var i = 0; i < pages; i++) blank.Pages.Add();
        var editor = new PdfBookmarkEditor();
        editor.BindPdf(new MemoryStream(blank.ToArray()));
        editor.CreateBookmarkOfPage(title, bookmarkedPage);
        var saved = new MemoryStream();
        editor.Save(saved);
        return Document.Open(saved.ToArray());
    }

    private static (string Title, int Page)[] Bookmarks(Document document)
    {
        var editor = new PdfBookmarkEditor();
        editor.BindPdf(new MemoryStream(document.ToArray()));
        return editor.ExtractBookmarks().Cast<Bookmark>().Select(b => (b.Title ?? string.Empty, b.PageNumber)).ToArray();
    }

    [Fact]
    public void Merge_KeepsTheBookmarksOfEveryDocument()
    {
        using var first = Bookmarked("first", pages: 3, bookmarkedPage: 2);
        using var second = Bookmarked("second", pages: 2, bookmarkedPage: 1);
        using var third = Bookmarked("third", pages: 1, bookmarkedPage: 1);

        first.Merge(second, third);

        Assert.Equal(new[] { ("first", 2), ("second", 4), ("third", 6) }, Bookmarks(first));
    }

    [Fact]
    public void MergeDocuments_IntoANewDocument_KeepsTheBookmarksOfEveryDocument()
    {
        using var first = Bookmarked("first", pages: 3, bookmarkedPage: 2);
        using var second = Bookmarked("second", pages: 2, bookmarkedPage: 1);

        using var merged = Document.MergeDocuments(first, second);

        Assert.Equal(new[] { ("first", 2), ("second", 4) }, Bookmarks(merged));
    }

    [Fact]
    public void Merge_OfFiles_KeepsTheirBookmarks()
    {
        using var first = Bookmarked("first", pages: 3, bookmarkedPage: 2);
        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".pdf");
        try
        {
            using (var second = Bookmarked("second", pages: 2, bookmarkedPage: 2)) second.Save(file);

            first.Merge(file);

            Assert.Equal(new[] { ("first", 2), ("second", 5) }, Bookmarks(first));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Merge_OfADocumentWithoutBookmarks_LeavesTheOutlineAsItWas()
    {
        using var first = Bookmarked("first", pages: 1, bookmarkedPage: 1);
        using var plain = Document.Create();
        plain.Pages.Add();

        first.Merge(plain);

        Assert.Equal(new[] { ("first", 1) }, Bookmarks(first));
    }
}
