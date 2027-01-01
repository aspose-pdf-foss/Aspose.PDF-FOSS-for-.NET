using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Facades;
using Xunit;

namespace Aspose.Pdf.Tests.Facades;

/// <summary>A bookmark that goes to a destination by name is extracted with that destination's page and
/// display - its kind and coordinates - as one that carries the destination array itself is.</summary>
public sealed class NamedDestinationBookmarkTests
{
    private static Stream Outline(string catalogDests)
    {
        var objects = new[]
        {
            $"<< /Type /Catalog /Pages 2 0 R /Outlines 4 0 R {catalogDests} >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>",
            "<< /Type /Outlines /First 5 0 R /Last 6 0 R /Count 2 >>",
            "<< /Title (By name) /Parent 4 0 R /Next 6 0 R /Dest (anchor) >>",
            "<< /Title (By action) /Parent 4 0 R /Prev 5 0 R /A << /S /GoTo /D (band) >> >>",
            "<< /Names [(anchor) [3 0 R /XYZ 43 686 0] (band) << /D [3 0 R /FitH 500] >>] >>",
        };
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return new MemoryStream(Encoding.ASCII.GetBytes(pdf.ToString()));
    }

    [Theory]
    [InlineData("/Names << /Dests 7 0 R >>")]
    [InlineData("/Dests << /anchor [3 0 R /XYZ 43 686 0] /band << /D [3 0 R /FitH 500] >> >>")]
    public void ANamedDestinationGivesItsBookmarkThePageAndTheDisplay(string catalogDests)
    {
        var editor = new PdfBookmarkEditor();
        editor.BindPdf(Outline(catalogDests));
        var bookmarks = editor.ExtractBookmarks().Cast<Bookmark>().ToList();

        Assert.Equal(("XYZ", 43, 686, 1), (bookmarks[0].PageDisplay, bookmarks[0].PageDisplay_Left, bookmarks[0].PageDisplay_Top, bookmarks[0].PageNumber));
        Assert.Equal(("FitH", 500, 1), (bookmarks[1].PageDisplay, bookmarks[1].PageDisplay_Top, bookmarks[1].PageNumber));
        Assert.Equal("anchor", bookmarks[0].Destination);
    }
}
