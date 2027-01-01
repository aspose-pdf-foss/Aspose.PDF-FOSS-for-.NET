using System.Collections.Generic;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>A form's clip masks are handed back when the form is drawn and taken again by the next
/// form: each starts clear, so a form paints inside its own box and its own clip path and nowhere an
/// earlier form's clip reached.</summary>
public class ClipMasksHandedBackTests
{
    private const int PageSide = 200;
    private static readonly (byte R, byte G, byte B) Red = (255, 0, 0);
    private static readonly (byte R, byte G, byte B) Blue = (0, 0, 255);
    private static readonly (byte R, byte G, byte B) Green = (0, 255, 0);
    private static readonly (byte R, byte G, byte B) Paper = (255, 255, 255);

    private static string Stream(string entries, string content)
        => $"<< {entries} /Length {content.Length} >>\nstream\n{content}\nendstream";

    // Each form clips to a path of its own and then fills the whole page.
    private static string Form(string box, string group, string content)
        => Stream($"/Type /XObject /Subtype /Form /BBox [{box}]{group}", content);

    private static byte[] ThreeClippedForms()
        => Pdf("/A Do /B Do /G Do", "10 10 100 100 re W n 1 0 0 rg 0 0 200 200 re f");

    // A page of three forms; the first one's content is the caller's.
    private static byte[] Pdf(string page, string firstForm)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageSide} {PageSide}] /Contents 4 0 R"
                + " /Resources << /XObject << /A 5 0 R /B 6 0 R /G 7 0 R >> >> >>",
            Stream("", page),
            Form("10 10 110 110", "", firstForm),
            Form("120 120 190 190", "", "130 130 20 20 re W n 0 0 1 rg 0 0 200 200 re f"),
            Form("20 130 90 190", " /Group << /S /Transparency >>", "30 140 20 20 re W n 0 1 0 rg 0 0 200 200 re f"),
        };
        var body = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(body.Length);
            body.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = body.Length;
        body.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) body.Append(offset.ToString("D10")).Append(" 00000 n \n");
        body.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xref).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(body.ToString());
    }

    // The colour at a point of the page, in points from its lower left corner.
    private static (byte R, byte G, byte B) At(RgbaBuffer picture, int x, int y)
    {
        var sample = ((PageSide - y) * picture.Width + x) * 4;
        return (picture.Data[sample], picture.Data[sample + 1], picture.Data[sample + 2]);
    }

    [Fact]
    public void AFormAfterAnother_PaintsInsideItsOwnClipOnly()
    {
        using var document = Document.Open(ThreeClippedForms());

        var picture = new SoftwarePageRenderer().RenderPage(document.Pages[1], 72);

        Assert.Equal(Red, At(picture, 60, 60));      // the first form, untouched by the later ones
        Assert.Equal(Blue, At(picture, 140, 140));   // the second form inside its clip path
        Assert.Equal(Paper, At(picture, 175, 175));  // inside its box, outside its clip path
        Assert.Equal(Green, At(picture, 40, 150));   // the group inside its clip path
        Assert.Equal(Paper, At(picture, 80, 180));   // inside the group's box, outside its clip path
        Assert.Equal(Paper, At(picture, 150, 60));   // where no form reaches
    }

    [Fact]
    public void AFormClippedBelowThePage_DrawsNothingAndTheNextFormIsDrawn()
    {
        // The first form's clip path lies wholly under the page's bottom edge.
        using var document = Document.Open(Pdf("/A Do /B Do", "10 -900 50 50 re W n 1 0 0 rg 0 0 200 200 re f"));

        var picture = new SoftwarePageRenderer().RenderPage(document.Pages[1], 72);

        Assert.Equal(Paper, At(picture, 60, 60));    // the first form: its clip lets nothing through
        Assert.Equal(Blue, At(picture, 140, 140));   // the second form inside its clip path
    }

    [Fact]
    public void AClipDroppedByARestore_LeavesTheSavedClipAndTheNextClipClean()
    {
        // An outer clip, saved; inside it two clips one after another, each dropped by its restore;
        // then a fill under the outer clip alone.
        const string page = "20 20 160 160 re W n"
            + " q 30 30 40 40 re W n 1 0 0 rg 0 0 200 200 re f Q"
            + " q 100 100 40 40 re W n 0 0 1 rg 0 0 200 200 re f Q"
            + " q 100 30 40 40 re W n Q"
            + " 0 1 0 rg 0 150 200 50 re f";
        using var document = Document.Open(Pdf(page, ""));

        var picture = new SoftwarePageRenderer().RenderPage(document.Pages[1], 72);

        Assert.Equal(Red, At(picture, 50, 50));      // the first inner clip
        Assert.Equal(Blue, At(picture, 120, 120));   // the second, in a mask the first handed back
        Assert.Equal(Paper, At(picture, 120, 50));   // the third clipped nothing drawn
        Assert.Equal(Paper, At(picture, 85, 85));    // between the inner clips
        Assert.Equal(Green, At(picture, 50, 165));   // the last fill, inside the outer clip
        Assert.Equal(Green, At(picture, 120, 165));
        Assert.Equal(Paper, At(picture, 10, 165));   // and outside it
        Assert.Equal(Paper, At(picture, 100, 190));
    }
}
