using System.Runtime.CompilerServices;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests;

public class DisposedDocumentTests
{
    [Fact]
    public void Pages_OfADisposedDocument_Refuse()
    {
        var doc = Document.Open(PdfBuilder.BuildMultiPage(3));
        Assert.Equal(3, doc.Pages.Count);
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => doc.Pages);
    }

    [Fact]
    public void APageHeldOverDispose_KeepsWhatItRead()
    {
        var doc = Document.Open(PdfBuilder.BuildMultiPage(2));
        var page = doc.Pages[1];
        var rect = page.Rect;
        doc.Dispose();
        Assert.Equal(rect.Width, page.Rect.Width);
        Assert.Equal(rect.Height, page.Rect.Height);
    }

    [Fact]
    public void ADisposedDocumentStillReferenced_LetsItsPagesGo()
    {
        var (doc, page) = OpenReadAndDispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(page.IsAlive);
        GC.KeepAlive(doc);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Document, WeakReference) OpenReadAndDispose()
    {
        var doc = Document.Open(PdfBuilder.BuildMultiPage(3));
        var page = new WeakReference(doc.Pages[2]);
        doc.Dispose();
        return (doc, page);
    }
}
