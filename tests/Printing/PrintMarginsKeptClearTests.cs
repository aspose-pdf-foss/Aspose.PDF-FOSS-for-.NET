using System;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Facades;
using Aspose.Pdf.Printing;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Printing;

/// <summary>
/// A page printed at its own size starts at the left and the top margin of the job; the right and the bottom margin
/// did nothing - set to a fifth of an inch or to an inch, the print was the same, the page running on to the edge of
/// the sheet. Margins the caller sets are kept clear on all four sides: the page ends at the right and the bottom one.
/// </summary>
[SupportedOSPlatform("windows")]
public class PrintMarginsKeptClearTests
{
    // US Letter, in points; a margin of a fifth of an inch and of an inch, in hundredths of an inch and in points.
    private const int SheetWidth = 612, SheetHeight = 792;
    private const int FifthOfInch = 20, Inch = 100;
    private const double FifthOfInchPoints = 14.4, InchPoints = 72;

    /// <summary>A Letter page inked from edge to edge.</summary>
    private static Document InkedPage()
    {
        var document = new Document();
        var page = document.Pages.Add();
        page.SetPageSize(SheetWidth, SheetHeight);
        page.AddContentStream(Encoding.ASCII.GetBytes($"0 g 0 0 {SheetWidth} {SheetHeight} re f\n"));
        return document;
    }

    /// <summary>The first sheet of the job printed into a PDF file, drawn at a pixel to the point, and the
    /// content the job wrote on it.</summary>
    private static (Func<double, double, bool> Inked, string Content) Printed(bool autoResize, Action<PrinterSettings>? margins)
    {
        var file = Path.Combine(Path.GetTempPath(), $"margins-{Guid.NewGuid():N}.pdf");
        try
        {
            using (var document = InkedPage())
            using (var viewer = new PdfViewer())
            {
                viewer.BindPdf(document);
                viewer.AutoResize = autoResize;
                var settings = new PrinterSettings { PrintToFile = true, PrintFileName = file };
                margins?.Invoke(settings);
                viewer.PrintDocumentWithSettings(settings.DefaultPageSettings, settings);
            }
            using var printed = new Document(file);
            var sheet = printed.Pages[1];
            var render = new SoftwarePageRenderer().RenderPage(sheet, 72);
            var data = render.Data;
            var width = render.Width;
            var content = Encoding.ASCII.GetString(sheet.GetContentStreamBytes()!);
            // x from the left edge, y from the top one, in points.
            return ((x, y) => data[((int)y * width + (int)x) * 4] < 128, content);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static void RightAndBottom(PrinterSettings settings, int hundredths)
    {
        settings.DefaultPageSettings.Margins.Right = hundredths;
        settings.DefaultPageSettings.Margins.Bottom = hundredths;
    }

    [WindowsOnlyFact]
    public void APagePrintedAtItsOwnSizeEndsAtTheRightAndTheBottomMargin()
    {
        var (inked, _) = Printed(autoResize: false, settings =>
        {
            settings.DefaultPageSettings.Margins.Left = Inch;
            settings.DefaultPageSettings.Margins.Top = Inch;
            RightAndBottom(settings, FifthOfInch);
        });
        const double middle = 400, inside = 4;

        // It starts an inch in, at the left and at the top margin...
        Assert.False(inked(InchPoints - inside, middle));
        Assert.True(inked(InchPoints + inside, middle));
        Assert.False(inked(middle, InchPoints - inside));
        Assert.True(inked(middle, InchPoints + inside));
        // ...and ends a fifth of an inch short of the right and of the bottom edge, where it ran on to both.
        Assert.True(inked(SheetWidth - FifthOfInchPoints - inside, middle));
        Assert.False(inked(SheetWidth - FifthOfInchPoints + inside, middle));
        Assert.True(inked(middle, SheetHeight - FifthOfInchPoints - inside));
        Assert.False(inked(middle, SheetHeight - FifthOfInchPoints + inside));
    }

    [WindowsOnlyFact]
    public void TheRightAndTheBottomMarginChangeThePrint()
    {
        var (narrow, _) = Printed(autoResize: false, settings => RightAndBottom(settings, FifthOfInch));
        var (wide, _) = Printed(autoResize: false, settings => RightAndBottom(settings, Inch));
        // Half an inch from the right edge, and from the bottom one: inside a margin of an inch, outside one of a fifth.
        const double middle = 400, halfInch = 36;

        Assert.True(narrow(SheetWidth - halfInch, middle));
        Assert.False(wide(SheetWidth - halfInch, middle));
        Assert.True(narrow(middle, SheetHeight - halfInch));
        Assert.False(wide(middle, SheetHeight - halfInch));
    }

    [WindowsOnlyFact]
    public void MarginsNobodySetCutNothingOff()
    {
        // The job the caller gave no margins: the page sits where it sat, and runs to the edges of the sheet.
        var (inked, content) = Printed(autoResize: false, margins: null);
        const double middle = 400, inside = 4;

        Assert.True(inked(SheetWidth - inside, middle));
        Assert.True(inked(middle, SheetHeight - inside));
        Assert.DoesNotContain(" re W n", content);
    }

    [WindowsOnlyFact]
    public void APageFittedInsideItsMarginsIsDrawnAsItWas()
    {
        // Fitted, the page meets its margins and passes none: nothing is cut, and nothing is added to its content.
        var (inked, content) = Printed(autoResize: true, settings => RightAndBottom(settings, FifthOfInch));

        Assert.DoesNotContain(" re W n", content);
        Assert.True(inked(InchPoints + 40, InchPoints + 40));
    }

    [Fact]
    public void APlacementSpillsOverTheAreaItRunsPast()
    {
        const float areaWidth = 730, areaHeight = 980;
        const HorizontalAlignment left = HorizontalAlignment.None;
        const VerticalAlignment top = VerticalAlignment.None;

        var ownSize = PdfPrintLayout.Fit(areaWidth, areaHeight, 850, 1100, autoRotate: false, autoResize: false, scaleFactor: 1f, left, top);
        var fitted = PdfPrintLayout.Fit(areaWidth, areaHeight, 850, 1100, autoRotate: false, autoResize: true, scaleFactor: 1f, left, top);
        var small = PdfPrintLayout.Fit(areaWidth, areaHeight, 400, 500, autoRotate: false, autoResize: false, scaleFactor: 1f, left, top);
        var centred = PdfPrintLayout.Fit(areaWidth, areaHeight, 850, 500, autoRotate: false, autoResize: false, scaleFactor: 1f, HorizontalAlignment.Center, top);

        Assert.True(ownSize.SpillsOver(areaWidth, areaHeight));
        Assert.False(fitted.SpillsOver(areaWidth, areaHeight));
        Assert.False(small.SpillsOver(areaWidth, areaHeight));
        // Centred and wider than its area, it passes both side margins.
        Assert.True(centred.SpillsOver(areaWidth, areaHeight));
    }
}
