using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Facades;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A printout's content opens with a flip and a scale set outside any q/Q and never taken back. A stamp
/// drawn over such a page stands where it was asked to, upright and at its own size; a facade stamp takes the
/// face size of the text state bound to it, and a facade background stamp is drawn behind the page's content.</summary>
public sealed class StampOverLeftoverMatrixTests
{
    private const string Fonts = "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";

    // Half scale, y mirrored: what follows this content unbracketed is drawn at half size, upside down.
    private const string Printout = "0.5 0 0 -0.5 0 792 cm\nBT /F1 20 Tf 1 0 0 -1 100 200 Tm (Body) Tj ET\n";
    private const string Plain = "BT /F1 20 Tf 1 0 0 1 100 600 Tm (Body) Tj ET\n";

    private static TextFragment Find(byte[] pdf, string text)
    {
        using var doc = new Document(new MemoryStream(pdf));
        var absorber = new TextFragmentAbsorber(text);
        doc.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments.Cast<TextFragment>());
    }

    private static byte[] Saved(Document doc)
    {
        var ms = new MemoryStream();
        doc.Save(ms);
        return ms.ToArray();
    }

    private static byte[] FacadeStamped(string content, bool background, float? boundSize)
    {
        var stamper = new PdfFileStamp();
        stamper.BindPdf(new MemoryStream(RawPage.Build(content, Fonts)));
        var stamp = new Aspose.Pdf.Facades.Stamp();
        if (boundSize is { } size) stamp.BindTextState(new TextState { FontSize = size });
        stamp.BindLogo(new FormattedText("COPY"));
        stamp.SetOrigin(300, 400);
        stamp.IsBackground = background;
        stamper.AddStamp(stamp);
        var ms = new MemoryStream();
        stamper.Save(ms);
        stamper.Close();
        return ms.ToArray();
    }

    [Fact]
    public void ATextStampOverAPrintoutStandsWhereItWasAskedTo()
    {
        using var doc = new Document(new MemoryStream(RawPage.Build(Printout, Fonts)));
        var stamp = new TextStamp("COPY") { XIndent = 300, YIndent = 400 };
        stamp.TextState.FontSize = 24;
        doc.Pages[1].AddStamp(stamp);
        var found = Find(Saved(doc), "COPY");
        Assert.Equal(300, found.Position!.XIndent, 0);
        Assert.InRange(found.Position.YIndent, 392, 408);
        Assert.Equal(24, found.TextState.FontSize, 1);
    }

    [Fact]
    public void AFacadeStampOverAPrintoutStandsWhereItWasAskedTo()
    {
        var found = Find(FacadeStamped(Printout, background: false, boundSize: null), "COPY");
        Assert.Equal(300, found.Position!.XIndent, 0);
        Assert.InRange(found.Position.YIndent, 392, 408);
    }

    [Fact]
    public void AFacadeStampTakesTheSizeOfTheTextStateBoundToIt() =>
        Assert.Equal(45, Find(FacadeStamped(Plain, background: false, boundSize: 45), "COPY").TextState.FontSize, 1);

    [Fact]
    public void AFacadeBackgroundStampIsDrawnBeforeThePagesContent()
    {
        using var doc = new Document(new MemoryStream(FacadeStamped(Plain, background: true, boundSize: null)));
        var operators = doc.Pages[1].Contents.ToList();
        var stampAt = operators.FindIndex(op => op is Do);
        var bodyAt = operators.FindIndex(op => op is TextShowOperator);
        Assert.True(stampAt >= 0 && stampAt < bodyAt, $"stamp at {stampAt}, body at {bodyAt}");
    }

    [Fact]
    public void APageWhoseContentLeavesNoMatrixIsNotBracketed()
    {
        using var doc = new Document(new MemoryStream(RawPage.Build(Plain, Fonts)));
        doc.Pages[1].AddStamp(new TextStamp("COPY") { XIndent = 300, YIndent = 400 });
        using var reopened = new Document(new MemoryStream(Saved(doc)));
        Assert.IsNotType<GSave>(reopened.Pages[1].Contents.First());
    }
}
