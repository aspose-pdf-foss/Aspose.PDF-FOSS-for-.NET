using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A rich text value set in a widget turned by /MK /R is laid out along the widget, as a plain value is:
/// the appearance box is the turned box and its /Matrix turns it onto /Rect.</summary>
public class RichTextRotatedWidgetTests
{
    private const string Markup = "<body><p><span style=\"font-family:Helvetica;font-size:12pt\">Z002Z</span></p></body>";

    /// <summary>Two 30 x 200 widgets turned a quarter: <c>plain</c> a plain text field, <c>rich</c> one with the
    /// rich-text flag and a default style.</summary>
    private static byte[] BuildRotatedForm(int rotation)
    {
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s), 0, Encoding.ASCII.GetByteCount(s));
        var offsets = new long[8];
        Write("%PDF-1.7\n");
        offsets[1] = ms.Position;
        Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R /AcroForm 6 0 R >>\nendobj\n");
        offsets[2] = ms.Position;
        Write("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        offsets[3] = ms.Position;
        Write("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [4 0 R 5 0 R] >>\nendobj\n");
        offsets[4] = ms.Position;
        Write($"4 0 obj\n<< /Type /Annot /Subtype /Widget /FT /Tx /T (plain) /F 4 /P 3 0 R /Rect [100 400 130 600] " +
              $"/MK << /R {rotation} >> /DA (/Helv 12 Tf 0 g) >>\nendobj\n");
        offsets[5] = ms.Position;
        Write($"5 0 obj\n<< /Type /Annot /Subtype /Widget /FT /Tx /T (rich) /F 4 /P 3 0 R /Rect [200 400 230 600] " +
              $"/Ff 33554432 /MK << /R {rotation} >> /DA (/Helv 12 Tf 0 g) /DS (font: Helvetica 12pt) >>\nendobj\n");
        offsets[6] = ms.Position;
        Write("6 0 obj\n<< /Fields [4 0 R 5 0 R] /DR << /Font << /Helv 7 0 R >> >> /DA (/Helv 0 Tf 0 g) >>\nendobj\n");
        offsets[7] = ms.Position;
        Write("7 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");
        var xref = ms.Position;
        Write("xref\n0 8\n0000000000 65535 f \n");
        for (var i = 1; i < 8; i++) Write($"{offsets[i]:D10} 00000 n \n");
        Write($"trailer\n<< /Size 8 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    /// <summary>Fills the form as the report does and returns, per field name, the BBox and /Matrix of the saved
    /// normal appearance, and the content the rich field's appearance was built with.</summary>
    private static (Dictionary<string, (double[] BBox, double[]? Matrix)> Saved, string RichContent) Fill(int rotation)
    {
        string richContent;
        using var saved = new MemoryStream();
        using (var doc = new Document(new MemoryStream(BuildRotatedForm(rotation))))
        {
            foreach (var f in doc.Form.Fields)
                if (f is RichTextBoxField r) r.RichTextValue = Markup;
                else if (f is TextBoxField t) t.Value = "Z001Z";
            var rich = doc.Form.Fields.OfType<RichTextBoxField>().Single();
            var ap = rich.Reader.ResolveStream(rich.Reader.ResolveDict(rich.Dict.Get("AP"))!.Get("N"))!;
            richContent = Encoding.ASCII.GetString(ap.RawData);
            doc.Save(saved);
        }

        using var reopened = new Document(new MemoryStream(saved.ToArray()));
        var page = reopened.Pages[1];
        var reader = page.Reader;
        double[] Numbers(Core.PdfObject? o) => ((Core.PdfArray)reader.Resolve(o)!)
            .Select(n => reader.Resolve(n) switch { Core.PdfInteger i => (double)i.Value, Core.PdfReal d => d.Value, _ => double.NaN })
            .ToArray();
        var result = new Dictionary<string, (double[], double[]?)>();
        foreach (var a in (Core.PdfArray)reader.Resolve(page.Dict.Get("Annots"))!)
        {
            var annot = reader.ResolveDict(a)!;
            var name = ((Core.PdfString)reader.Resolve(annot.Get("T"))!).ToText();
            var n = reader.ResolveStream(reader.ResolveDict(annot.Get("AP"))!.Get("N"))!;
            var matrix = n.Dict.Get("Matrix");
            result[name] = (Numbers(n.Dict.Get("BBox")), matrix is null ? null : Numbers(matrix));
        }
        return (result, richContent);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(270)]
    public void TheRichAppearanceOfATurnedWidgetIsTheTurnedBoxWithThePlainFieldsMatrix(int rotation)
    {
        var (saved, content) = Fill(rotation);
        var (plainBox, plainMatrix) = saved["plain"];
        var (richBox, richMatrix) = saved["rich"];

        Assert.Equal(new double[] { 0, 0, 200, 30 }, plainBox);
        Assert.Equal(plainBox, richBox);
        Assert.NotNull(plainMatrix);
        Assert.Equal(plainMatrix, richMatrix);

        // The value stands whole on one line, inside the turned box.
        Assert.Contains("(Z002Z) Tj", content);
        var td = Regex.Match(content, @"(-?[\d.]+) (-?[\d.]+) Td");
        Assert.True(td.Success, content);
        var x = double.Parse(td.Groups[1].Value, CultureInfo.InvariantCulture);
        var y = double.Parse(td.Groups[2].Value, CultureInfo.InvariantCulture);
        Assert.InRange(y, 0, 30 - 12 * 0.7); // the baseline leaves room for the capitals under the top
        Assert.InRange(x + 12 * (2 * 0.611 + 3 * 0.556), 0, 200); // Helvetica advance of "Z002Z" at 12 pt
    }

    [Fact]
    public void TheRichAppearanceOfAnUpsideDownWidgetKeepsItsBoxAndTakesThePlainFieldsMatrix()
    {
        var (saved, _) = Fill(180);

        Assert.Equal(new double[] { 0, 0, 30, 200 }, saved["rich"].BBox);
        Assert.NotNull(saved["plain"].Matrix);
        Assert.Equal(saved["plain"].Matrix, saved["rich"].Matrix);
    }

    [Fact]
    public void TheRichAppearanceOfAnUnturnedWidgetHasNoMatrix()
    {
        var (saved, _) = Fill(0);

        Assert.Equal(new double[] { 0, 0, 30, 200 }, saved["rich"].BBox);
        Assert.Null(saved["rich"].Matrix);
    }
}
