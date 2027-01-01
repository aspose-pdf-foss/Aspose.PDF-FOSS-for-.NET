using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Forms;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>
/// An XFA form shows a field's value through the display picture its template gives the field: an amount filled in
/// as 750 under <c>null{}|zero{}|num{zzz,zz9.99}</c> reads 750.00. The picture's alternative for a zero value used to
/// be taken for the numeric mask, which left every value bare; and a widget whose stored appearance was drawn from
/// the raw value was painted as stored, so a printout showed 750 against the form's own decimal mark.
/// </summary>
public class XfaDisplayFormatTests
{
    private const string AmountPicture = "null{}|zero{}|num{zzz,zz9.99}";

    private static string FlattenedText(string value)
    {
        var form = XfaFormFile.Dynamic(
            "<subform name=\"body\" layout=\"tb\" w=\"540pt\"><field name=\"amount\" w=\"200pt\" h=\"20pt\"><ui><numericEdit/></ui>"
            + $"<format><picture>{AmountPicture}</picture></format></field></subform>",
            record: $"<body><amount>{value}</amount></body>");
        var saved = new MemoryStream();
        using (var doc = new Document(new MemoryStream(form)))
        {
            doc.Flatten();
            doc.Save(saved);
        }
        using var flat = new Document(new MemoryStream(saved.ToArray()));
        var absorber = new TextAbsorber();
        flat.Pages.Accept(absorber);
        return absorber.Text;
    }

    [Fact]
    public void AValueIsShownThroughTheNumericMaskThatFollowsTheZeroAlternative()
    {
        Assert.Contains("750.00", FlattenedText("750"));
        Assert.Contains("1,234.50", FlattenedText("1234.5"));
    }

    [Fact]
    public void AZeroValueIsShownAsItsOwnAlternativeSays()
    {
        // zero{} says: nothing.
        var text = FlattenedText("0");
        Assert.DoesNotContain("0.00", text);
        Assert.DoesNotContain("0", text.Trim());
    }

    /// <summary>A static XFA form of one text field, form1[0].amount[0], whose value is 750: its template gives
    /// the field <paramref name="format"/>, and its stored appearance shows <paramref name="shown"/>.</summary>
    private static byte[] StaticForm(string format, string shown)
    {
        var template = $"<template xmlns=\"{XfaFormFile.TemplateNamespace}\"><subform name=\"form1\">"
            + $"<field name=\"amount\" x=\"100pt\" y=\"100pt\" w=\"140pt\" h=\"20pt\"><ui><numericEdit/></ui>{format}</field></subform></template>";
        var appearance = $"/Tx BMC q BT /Helv 10 Tf 2 6 Td ({shown}) Tj ET Q EMC";
        return XfaFormFile.File(new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /AcroForm 5 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [7 0 R] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Fields [6 0 R] /DA (/Helv 10 Tf 0 g) /DR << /Font << /Helv 4 0 R >> >> /XFA [(template) 8 0 R] >>",
            "<< /T (form1[0]) /Kids [7 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (amount[0]) /Parent 6 0 R /P 3 0 R /F 4 /V (750) /DA (/Helv 10 Tf 0 g)"
                + " /Rect [100 672 240 692] /AP << /N 9 0 R >> >>",
            XfaFormFile.Stream(template),
            "<< /Type /XObject /Subtype /Form /BBox [0 0 140 20] /Resources << /Font << /Helv 4 0 R >> >> /Length "
                + appearance.Length + " >>\nstream\n" + appearance + "\nendstream",
        });
    }

    private static string? PaintedAppearance(byte[] file)
    {
        using var doc = new Document(new MemoryStream(file));
        var reader = doc.Reader;
        var widget = reader.ResolveDict(((PdfArray)reader.Resolve(doc.Pages[1].Dict.Get("Annots"))!)[0])!;
        var built = WidgetRenderAppearance.Build(widget, reader, new WidgetRenderAppearance.FormFacts(reader));
        return built is null ? null : Encoding.ASCII.GetString(reader.DecodeStream(built));
    }

    private static string Format => $"<format><picture>{AmountPicture}</picture></format>";

    [Fact]
    public void AnAppearanceThatShowsTheRawValueOfAFormattedFieldIsDrawnAgainFromTheFormattedOne()
    {
        var painted = PaintedAppearance(StaticForm(Format, shown: "750"));

        Assert.NotNull(painted);
        Assert.Contains("(750.00)", painted);
    }

    [Fact]
    public void TheDocumentKeepsItsValueAndItsAppearance()
    {
        using var doc = new Document(new MemoryStream(StaticForm(Format, shown: "750")));
        var reader = doc.Reader;
        var widget = reader.ResolveDict(((PdfArray)reader.Resolve(doc.Pages[1].Dict.Get("Annots"))!)[0])!;
        var stored = reader.Resolve(reader.ResolveDict(widget.Get("AP"))!.Get("N"));

        WidgetRenderAppearance.Build(widget, reader, new WidgetRenderAppearance.FormFacts(reader));

        Assert.Equal("750", ((PdfString)widget.Get("V")!).ToText());
        Assert.Same(stored, reader.Resolve(reader.ResolveDict(widget.Get("AP"))!.Get("N")));
    }

    [Theory]
    [InlineData("750.00")] // already what the form shows
    [InlineData("seven hundred and fifty")] // drawn by someone who knew better than the value
    public void AnAppearanceThatShowsAnythingElseIsTheOneToPaint(string shown)
    {
        Assert.Null(PaintedAppearance(StaticForm(Format, shown)));
    }

    [Fact]
    public void AFieldTheTemplateGivesNoPictureKeepsItsAppearance()
    {
        Assert.Null(PaintedAppearance(StaticForm(format: "", shown: "750")));
    }

    [Fact]
    public void TheFormattedValueIsWhatAPageRenderShows()
    {
        // Under the old appearance the box holds "750", which ends 20 points in; "750.00" reaches further.
        using var doc = new Document(new MemoryStream(StaticForm(Format, shown: "750")));
        var render = new SoftwarePageRenderer().RenderPage(doc.Pages[1], 144);
        var inkFurthestRight = 0;
        for (var y = (792 - 692) * 2; y < (792 - 672) * 2; y++)
            for (var x = 100 * 2; x < 240 * 2; x++)
            {
                var at = (y * render.Width + x) * 4;
                if (render.Data[at] < 128 && x > inkFurthestRight) inkFurthestRight = x;
            }
        Assert.True(inkFurthestRight > (100 + 26) * 2, "the value ends at " + inkFurthestRight / 2.0);
    }

    private static string FlattenedStaticFormText(string format, string shown)
    {
        var saved = new MemoryStream();
        using (var doc = new Document(new MemoryStream(StaticForm(format, shown))))
        {
            doc.Flatten();
            doc.Save(saved);
        }
        using var flat = new Document(new MemoryStream(saved.ToArray()));
        var absorber = new TextAbsorber();
        flat.Pages.Accept(absorber);
        return absorber.Text;
    }

    [Fact]
    public void AFlattenBakesTheValueAsTheFormShowsIt()
    {
        // A printout to a file is a flatten: it read 750 where the page render read 750.00.
        Assert.Contains("750.00", FlattenedStaticFormText(Format, shown: "750"));
    }

    [Fact]
    public void AFlattenOfAFieldTheTemplateGivesNoPictureBakesItsValueBare()
    {
        var text = FlattenedStaticFormText(format: "", shown: "750");

        Assert.Contains("750", text);
        Assert.DoesNotContain("750.00", text);
    }

    /// <summary>A static form whose amount is a comb of ten cells with a black border, filled in as 750 and
    /// drawn raw by the tool that filled it.</summary>
    private static byte[] StaticCombForm()
    {
        return XfaFormFile.File(new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /AcroForm 5 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [7 0 R] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Fields [6 0 R] /DA (/Helv 10 Tf 0 g) /DR << /Font << /Helv 4 0 R >> >> /XFA [(template) 8 0 R] >>",
            "<< /T (form1[0]) /Kids [7 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (amount[0]) /Parent 6 0 R /P 3 0 R /F 4 /V (750) /DA (/Helv 10 Tf 0 g)"
                + " /Ff 16777216 /MaxLen 10 /Q 2 /MK << /BC [0 0 0] >> /Rect [100 672 240 692] /AP << /N 9 0 R >> >>",
            XfaFormFile.Stream($"<template xmlns=\"{XfaFormFile.TemplateNamespace}\"><subform name=\"form1\">"
                + $"<field name=\"amount\" x=\"100pt\" y=\"100pt\" w=\"140pt\" h=\"20pt\"><ui><numericEdit/></ui>{Format}</field></subform></template>"),
            "<< /Type /XObject /Subtype /Form /BBox [0 0 140 20] /Resources << /Font << /Helv 4 0 R >> >> /Length 61 >>\nstream\n"
                + "/Tx BMC q BT /Helv 10 Tf 100 6 Td (7) Tj 14 0 Td (5) Tj 14 0 Td (0) Tj ET Q EMC\nendstream",
        });
    }

    [Fact]
    public void ACombPaintedFromTheFormattedValueShowsItsCells()
    {
        var painted = PaintedAppearance(StaticCombForm());

        Assert.NotNull(painted);
        var marked = painted!.Substring(painted.IndexOf("/Tx BMC", StringComparison.Ordinal));
        // The value goes cell by cell, and nothing in the marked content fills the box over the dividers.
        foreach (var glyph in new[] { "(7) Tj", "(5) Tj", "(.) Tj" }) Assert.Contains(glyph, marked);
        Assert.DoesNotContain("re\nf", marked);
        // A divider between the first two cells is ink on the page: 14 points in, at mid height.
        using var doc = new Document(new MemoryStream(StaticCombForm()));
        var render = new SoftwarePageRenderer().RenderPage(doc.Pages[1], 144);
        var at = ((792 - 682) * 2 * render.Width + (100 + 14) * 2) * 4;
        Assert.True(render.Data[at] < 128, "no divider at the first cell's edge");
    }

    [Fact]
    public void ACombAppearanceWrittenIntoTheFileKeepsTheLayoutItIsReadBy()
    {
        // Operator for operator, the appearance a field carries in the file is one other programs' checks know:
        // the box filled, bordered and divided, and inside the marked content filled once more and bordered
        // again before the value. Seven operators stand before the first of the nine dividers.
        using var doc = new Document();
        var page = doc.Pages.Add();
        var field = new TextBoxField(page, new Rectangle(100, 600, 240, 620)) { PartialName = "amount", MaxLen = 10 };
        field.Characteristics.Border = System.Drawing.Color.Black;
        doc.Form.Add(field);
        field.ForceCombs = true;
        field.Value = "750.00";
        var saved = new MemoryStream();
        doc.Save(saved);

        using var reopened = new Document(new MemoryStream(saved.ToArray()));
        var reader = reopened.Reader;
        var widget = reader.ResolveDict(((PdfArray)reader.Resolve(reopened.Pages[1].Dict.Get("Annots"))!)[0])!;
        var content = Encoding.ASCII.GetString(reader.DecodeStream(reader.ResolveStream(reader.ResolveDict(widget.Get("AP"))!.Get("N"))!));
        var lines = content.Split('\n');
        var marked = content.Substring(content.IndexOf("/Tx BMC", StringComparison.Ordinal));

        Assert.Equal("1 g", lines[0]);
        Assert.Equal("0 G", lines[3]);
        Assert.Equal(9, lines.Take(Array.IndexOf(lines, "/Tx BMC")).Count(line => line.EndsWith(" m")));
        Assert.StartsWith("/Tx BMC\nq\nq\n1 1 1 rg\n0 0 140 20 re\nf\nq\n0 0 0 RG\n", marked);
        // Every operator of the stream is one a reader knows: no stroking grey spelt "R".
        Assert.DoesNotContain(" R\n", content);
    }
}
