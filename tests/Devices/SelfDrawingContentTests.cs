using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Text;
using Aspose.Pdf.Vector;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>
/// A content stream that draws itself - a form whose own resources name it, a tiling pattern whose
/// cell paints with that pattern, a Type 3 glyph procedure that shows its own glyph - is drawn or
/// read once, not inside itself. Such a file ended the process with a stack overflow in the
/// renderer, and a form reaching itself under several names kept the renderer and the text
/// extraction busy for good, each name multiplying the work at every level of nesting.
/// </summary>
public class SelfDrawingContentTests
{
    private const string Helvetica = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>";
    private const int Names = 8;

    /// <summary>A one-page file: objects 1-3 are the catalog, the page tree and the page, object 4
    /// the page's content, and <paramref name="more"/> follow from object 5.</summary>
    private static byte[] Page(string pageResources, string content, params string[] more)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources " + pageResources + " >>",
            Stream("", content),
        };
        objects.AddRange(more);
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

    private static string Stream(string entries, string content)
        => $"<< {entries} /Length {content.Length} >>\nstream\n{content}\nendstream";

    private static string Form(string resources, string content)
        => Stream("/Type /XObject /Subtype /Form /BBox [0 0 595 842] /Resources " + resources, content);

    /// <summary>The page draws form 5, whose own resources name it and whose content draws it again.</summary>
    private static byte[] FormDrawingItself() => Page(
        "<< /Font << /F1 6 0 R >> /XObject << /Fm0 5 0 R >> >>",
        "BT /F1 12 Tf 72 720 Td (Page text) Tj ET q /Fm0 Do Q",
        Form("<< /Font << /F1 6 0 R >> /XObject << /Fm0 5 0 R >> >>", "BT /F1 12 Tf 72 690 Td (Form text) Tj ET q /Fm0 Do Q"),
        Helvetica);

    /// <summary>Form A draws form B, and B draws A.</summary>
    private static byte[] FormsDrawingEachOther() => Page(
        "<< /Font << /F1 7 0 R >> /XObject << /A 5 0 R >> >>",
        "BT /F1 12 Tf 72 720 Td (Page text) Tj ET q /A Do Q",
        Form("<< /Font << /F1 7 0 R >> /XObject << /B 6 0 R >> >>", "BT /F1 12 Tf 72 690 Td (Form A) Tj ET q /B Do Q"),
        Form("<< /Font << /F1 7 0 R >> /XObject << /A 5 0 R >> >>", "BT /F1 12 Tf 72 660 Td (Form B) Tj ET q /A Do Q"),
        Helvetica);

    /// <summary>Form 5 names itself eight times over and draws itself under every one of the names.</summary>
    private static byte[] FormDrawingItselfUnderManyNames()
    {
        var names = string.Join(" ", Enumerable.Range(0, Names).Select(i => $"/N{i} 5 0 R"));
        var draws = string.Join(" ", Enumerable.Range(0, Names).Select(i => $"q /N{i} Do Q"));
        return Page(
            "<< /Font << /F1 6 0 R >> /XObject << /N0 5 0 R >> >>",
            "BT /F1 12 Tf 72 720 Td (Page text) Tj ET q /N0 Do Q",
            Form($"<< /Font << /F1 6 0 R >> /XObject << {names} >> >>", "BT /F1 12 Tf 72 690 Td (Form text) Tj ET " + draws),
            Helvetica);
    }

    /// <summary>A tiling pattern whose cell paints with that same pattern.</summary>
    private static byte[] PatternPaintingWithItself() => Page(
        "<< /Pattern << /P0 5 0 R >> >>",
        "/Pattern cs /P0 scn 100 100 300 300 re f",
        Stream("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 50 50] /XStep 50 /YStep 50 " +
            "/Resources << /Pattern << /P0 5 0 R >> >>", "/Pattern cs /P0 scn 0 0 40 40 re f"));

    /// <summary>A Type 3 font whose glyph procedure shows its own glyph.</summary>
    private static byte[] GlyphShowingItself() => Page(
        "<< /Font << /F3 5 0 R >> >>",
        "BT /F3 24 Tf 100 700 Td (a) Tj ET",
        "<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0] " +
            "/CharProcs << /a 6 0 R >> /Encoding << /Type /Encoding /Differences [97 /a] >> /FirstChar 97 /LastChar 97 " +
            "/Widths [1000] /Resources << /Font << /F3 5 0 R >> >> >>",
        Stream("", "1000 0 d0 0 0 500 500 re f BT /F3 500 Tf 0 0 Td (a) Tj ET"));

    public static IEnumerable<object[]> Files() => new[]
    {
        new object[] { "a form drawing itself", FormDrawingItself() },
        new object[] { "forms drawing each other", FormsDrawingEachOther() },
        new object[] { "a form drawing itself under many names", FormDrawingItselfUnderManyNames() },
        new object[] { "a pattern painting with itself", PatternPaintingWithItself() },
        new object[] { "a glyph showing itself", GlyphShowingItself() },
    };

    [Theory]
    [MemberData(nameof(Files))]
    public void ThePageRendersOnTheDevice(string what, byte[] file)
    {
        using var document = new Document(new MemoryStream(file));
        using var output = new MemoryStream();
        new JpegDevice(new Resolution(72)).Process(document.Pages[1], output);
        Assert.True(output.Length > 0, what);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void ThePageRendersOnThePortableRenderer(string what, byte[] file)
    {
        var page = new SoftwarePageRenderer().RenderPage(file, 1, 72);
        Assert.True(page.Data.Length > 0, what);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void ThePageIsWrittenAsSvg(string what, byte[] file)
    {
        using var document = new Document(new MemoryStream(file));
        using var output = new MemoryStream();
        document.Save(output, new SvgSaveOptions());
        Assert.True(output.Length > 0, what);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void TheAbsorbersReadThePage(string what, byte[] file)
    {
        using var document = new Document(new MemoryStream(file));
        var images = new ImagePlacementAbsorber();
        document.Pages[1].Accept(images);
        var graphics = new GraphicsAbsorber();
        graphics.Visit(document.Pages[1]);
        Assert.True(images.ImagePlacements.Count == 0, what);
    }

    private static string[] Lines(byte[] file)
    {
        using var document = new Document(new MemoryStream(file));
        var absorber = new TextAbsorber();
        document.Pages.Accept(absorber);
        return absorber.Text.Split(new[] { '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()).ToArray();
    }

    [Fact]
    public void AFormDrawingItselfGivesItsTextOnce()
        => Assert.Equal(new[] { "Page text", "Form text" }, Lines(FormDrawingItself()));

    [Fact]
    public void FormsDrawingEachOtherGiveTheirTextOnce()
        => Assert.Equal(new[] { "Page text", "Form A", "Form B" }, Lines(FormsDrawingEachOther()));

    [Fact]
    public void AFormDrawingItselfUnderManyNamesGivesItsTextOnce()
        => Assert.Equal(new[] { "Page text", "Form text" }, Lines(FormDrawingItselfUnderManyNames()));

    [Fact]
    public void TheTextDeviceReadsAFormDrawingItselfUnderManyNames()
    {
        using var document = new Document(new MemoryStream(FormDrawingItselfUnderManyNames()));
        var text = new TextDevice().Process(document.Pages[1]);
        Assert.Contains("Form text", text);
    }
}
