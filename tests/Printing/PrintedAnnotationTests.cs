using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Facades;
using Aspose.Pdf.Forms;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Printing;

/// <summary>
/// What a printout holds of a page's annotations goes by their flags, and a reader that prints by the flags leaves
/// out whatever lacks the Print flag. So an annotation or a form field made here carries it from the start - a line
/// drawn through the content editor and the widget of a new field did not, and were shown on screen and missing on
/// paper - and an annotation made for the paper alone, Print with NoView, is drawn for a printer.
/// </summary>
public class PrintedAnnotationTests
{
    private static Document Reopened(Document document)
    {
        var saved = new MemoryStream();
        document.Save(saved);
        return new Document(new MemoryStream(saved.ToArray()));
    }

    [Fact]
    public void AnAnnotationDrawnThroughTheContentEditorCarriesThePrintFlag()
    {
        var editor = new PdfContentEditor();
        editor.BindPdf(new MemoryStream(PdfBuilder.BuildMinimal()));
        editor.CreateLine(new System.Drawing.Rectangle(0, 0, 100, 100), "line", 70, 200, 500, 200, 1, 3, System.Drawing.Color.Black, "S", null!, new[] { "None", "None" });
        editor.CreateSquareCircle(new System.Drawing.Rectangle(300, 300, 50, 50), "square", System.Drawing.Color.Red, true, 1, 2);
        editor.CreateText(new System.Drawing.Rectangle(300, 450, 20, 20), "title", "note", true, "Note", 1);
        editor.CreateMarkup(new System.Drawing.Rectangle(300, 500, 100, 20), "markup", 0, 1, System.Drawing.Color.Yellow);
        editor.CreateRubberStamp(1, new System.Drawing.Rectangle(300, 100, 100, 40), "Approved", "stamp", System.Drawing.Color.Red);
        editor.CreateWebLink(new System.Drawing.Rectangle(100, 600, 100, 20), "https://example.com", 1);
        var saved = new MemoryStream();
        editor.Save(saved);

        using var document = new Document(new MemoryStream(saved.ToArray()));
        var annotations = document.Pages[1].Annotations.Cast<Annotation>().ToList();

        Assert.Equal(6, annotations.Count);
        Assert.All(annotations, annotation => Assert.True(annotation.Flags.HasFlag(AnnotationFlags.Print), annotation.AnnotationType + " is not printed"));
    }

    [Fact]
    public void TheWidgetOfANewFieldCarriesThePrintFlag()
    {
        using var document = new Document();
        var page = document.Pages.Add();
        document.Form.Add(new TextBoxField(page, new Rectangle(50, 700, 150, 720)) { PartialName = "text" });
        document.Form.Add(new CheckboxField(page, new Rectangle(50, 660, 70, 680)) { PartialName = "check" });
        var combo = new ComboBoxField(page, new Rectangle(50, 620, 150, 640)) { PartialName = "combo" };
        combo.AddOption("a");
        document.Form.Add(combo);
        var list = new ListBoxField(page, new Rectangle(50, 560, 150, 610)) { PartialName = "list" };
        list.AddOption("a");
        document.Form.Add(list);
        var radio = new RadioButtonField(page) { PartialName = "radio" };
        radio.Add(new RadioButtonOptionField(page, new Rectangle(50, 520, 70, 540)) { OptionName = "one" });
        document.Form.Add(radio);
        document.Form.Add(new ButtonField(page, new Rectangle(50, 480, 150, 500)) { PartialName = "button" });
        document.Form.Add(new SignatureField(page, new Rectangle(50, 420, 150, 460)) { PartialName = "signature" });

        using var reopened = Reopened(document);
        var widgets = reopened.Pages[1].Annotations.Cast<Annotation>().ToList();

        Assert.Equal(7, widgets.Count);
        Assert.All(widgets, widget => Assert.True(widget.Flags.HasFlag(AnnotationFlags.Print), widget.Name + " is not printed"));
    }

    [Fact]
    public void AFieldAddedThroughTheFormEditorCarriesThePrintFlag()
    {
        var editor = new FormEditor();
        editor.BindPdf(new MemoryStream(PdfBuilder.BuildMinimal()));
        var kinds = new[] { Aspose.Pdf.Facades.FieldType.Text, Aspose.Pdf.Facades.FieldType.CheckBox, Aspose.Pdf.Facades.FieldType.ComboBox, Aspose.Pdf.Facades.FieldType.ListBox, Aspose.Pdf.Facades.FieldType.Signature };
        for (var k = 0; k < kinds.Length; k++)
            Assert.True(editor.AddField(kinds[k], "field" + k, 1, 100, 700 - 40 * k, 200, 720 - 40 * k));
        var saved = new MemoryStream();
        editor.Save(saved);

        using var document = new Document(new MemoryStream(saved.ToArray()));
        var widgets = document.Pages[1].Annotations.Cast<Annotation>().ToList();

        Assert.Equal(kinds.Length, widgets.Count);
        Assert.All(widgets, widget => Assert.True(widget.Flags.HasFlag(AnnotationFlags.Print)));
    }

    /// <summary>A page of five red lines, each an annotation with flags of its own, at the heights 700, 640, ... 460.</summary>
    private static byte[] PageOfFlaggedLines(params AnnotationFlags[] flags)
    {
        using var document = new Document();
        var page = document.Pages.Add();
        var y = 700;
        foreach (var flag in flags)
        {
            var line = new LineAnnotation(page, new Rectangle(50, y - 10, 400, y + 10), new Point(60, y), new Point(390, y)) { Color = Color.Red, Flags = flag };
            line.Border = new Border(line) { Width = 4 };
            page.Annotations.Add(line);
            y -= 60;
        }
        var saved = new MemoryStream();
        document.Save(saved);
        return saved.ToArray();
    }

    /// <summary>Which of the lines are drawn: red at the middle of each line's height, at 72 dots to the inch.</summary>
    [SupportedOSPlatform("windows")]
    private static bool[] Drawn(byte[] pdf, int lines, bool forPrinter)
    {
        using var document = new Document(new MemoryStream(pdf));
        var render = new GdiPlusPageRenderer { ForPrinter = forPrinter }.RenderPage(document.Pages[1], 72);
        var pageHeight = (int)Math.Round(document.Pages[1].MediaBox.Height);
        var drawn = new bool[lines];
        for (var k = 0; k < lines; k++)
        {
            var row = pageHeight - (700 - 60 * k);
            var at = (row * render.Width + 200) * 4;
            drawn[k] = render.Data[at] > 200 && render.Data[at + 1] < 80 && render.Data[at + 2] < 80;
        }
        return drawn;
    }

    [WindowsOnlyFact]
    [SupportedOSPlatform("windows")]
    public void AnAnnotationMadeForThePaperAloneIsDrawnForAPrinterAndNotOnScreen()
    {
        var pdf = PageOfFlaggedLines(AnnotationFlags.Print, AnnotationFlags.Print | AnnotationFlags.NoView, AnnotationFlags.NoView,
            AnnotationFlags.Print | AnnotationFlags.Hidden);

        Assert.Equal(new[] { true, true, false, false }, Drawn(pdf, 4, forPrinter: true));
        Assert.Equal(new[] { true, false, false, false }, Drawn(pdf, 4, forPrinter: false));
    }
}
