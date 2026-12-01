using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>PDF to HTML with <c>FixedLayout = false</c>: the page comes out as paragraphs, pictures and
/// tables in reading order, nothing positioned absolutely, with the colours and backgrounds the page shows.</summary>
public class PdfToHtmlFlowLayoutTests
{
    // Helvetica digits are all 556/1000 em wide and a space 278, so line widths are known exactly:
    // a word of four digits is 26.688 pt at 12 pt, fifteen of them with their spaces 447.024 pt.
    private static string Words(char digit, int count) =>
        string.Join(" ", Enumerable.Repeat(new string(digit, 4), count));

    private static string Line(double x, double y, string text) =>
        FormattableString.Invariant($"BT /F1 12 Tf 1 0 0 1 {x} {y} Tm ({text}) Tj ET\n");

    /// <summary>One page: a centred title, a paragraph of three lines, a paragraph of two, a highlighted
    /// line, a ruled table of two rows and two columns, and a picture.</summary>
    private static string PageContent()
    {
        var sb = new StringBuilder();
        sb.Append("0 g\n");
        sb.Append(Line(268.82, 720, "00000000"));
        sb.Append(Line(72, 690, Words('1', 15)));
        sb.Append(Line(72, 676, Words('1', 15)));
        sb.Append(Line(72, 662, Words('1', 2)));
        sb.Append(Line(72, 648, Words('2', 15)));
        sb.Append(Line(72, 634, Words('2', 3)));
        sb.Append("1 1 0 rg 72 597 60 14 re f\n0 g\n");
        sb.Append(Line(73, 600, Words('3', 2)));
        sb.Append("0 G 1 w\n");
        foreach (var y in new[] { 500, 520, 540 }) sb.Append(FormattableString.Invariant($"72 {y} m 300 {y} l S\n"));
        foreach (var x in new[] { 72, 186, 300 }) sb.Append(FormattableString.Invariant($"{x} 500 m {x} 540 l S\n"));
        sb.Append(Line(78, 525, "4441"));
        sb.Append(Line(192, 525, "4442"));
        sb.Append(Line(78, 505, "4443"));
        sb.Append(Line(192, 505, "4444"));
        sb.Append("q 60 0 0 60 72 400 cm /Im1 Do Q\n");
        return sb.ToString();
    }

    private static byte[] BuildPdf(int pages = 1)
    {
        var content = PageContent();
        var image = new StringBuilder();
        for (var i = 0; i < 16; i++) image.Append(i % 2 == 0 ? "FF0000" : "0000FF");
        image.Append('>');
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [" + string.Join(" ", Enumerable.Range(0, pages).Select(i => $"{6 + i} 0 R")) + $"] /Count {pages} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            $"<< /Type /XObject /Subtype /Image /Width 4 /Height 4 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode /Length {image.Length} >>\nstream\n{image}\nendstream",
        };
        for (var i = 0; i < pages; i++)
            objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R "
                + "/Resources << /Font << /F1 3 0 R >> /XObject << /Im1 5 0 R >> >> >>");
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string NewFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "html-flow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string SaveToFile(string dir, HtmlSaveOptions options, int pages = 1)
    {
        using var doc = new Document(new MemoryStream(BuildPdf(pages)));
        var path = Path.Combine(dir, "out.html");
        doc.Save(path, options);
        return path;
    }

    private static string FlowHtml(out string dir)
    {
        dir = NewFolder();
        return File.ReadAllText(SaveToFile(dir, new HtmlSaveOptions { FixedLayout = false }));
    }

    private static string Paragraph(string html, string holding) =>
        Regex.Matches(html, "<p[^>]*>.*?</p>", RegexOptions.Singleline).Cast<Match>()
            .Select(m => m.Value).Single(p => p.Contains(holding));

    [Fact]
    public void FlowLayout_PositionsNothingAbsolutely_WhereFixedLayoutDoes()
    {
        var html = FlowHtml(out var dir);
        var css = File.ReadAllText(Path.Combine(dir, "out_files", "style.css"));
        Assert.DoesNotContain("absolute", html);
        Assert.DoesNotContain("absolute", css);
        Assert.Contains("<p", html);

        var fixedDir = NewFolder();
        SaveToFile(fixedDir, new HtmlSaveOptions { FixedLayout = true });
        Assert.Contains("absolute", File.ReadAllText(Path.Combine(fixedDir, "out_files", "style.css")));
    }

    [Fact]
    public void FlowLayout_ConstructorArgument_SelectsTheSameLayout()
    {
        var dir = NewFolder();
        var html = File.ReadAllText(SaveToFile(dir, new HtmlSaveOptions(false)));
        Assert.DoesNotContain("absolute", html);
        Assert.Contains("<table", html);
    }

    [Fact]
    public void FlowLayout_JoinsTheLinesOfAParagraph_AndStartsANewOneAfterAShortLine()
    {
        var html = FlowHtml(out _);
        var first = Paragraph(html, "1111");
        var second = Paragraph(html, "2222");
        Assert.Equal(32, Regex.Matches(first, "1111").Count);
        Assert.Equal(18, Regex.Matches(second, "2222").Count);
        Assert.DoesNotContain("2222", first);
        Assert.DoesNotContain("<br", first);
        Assert.DoesNotContain("width", first);
    }

    [Fact]
    public void FlowLayout_CentresALineThatStandsOnThePageAxis()
    {
        var html = FlowHtml(out _);
        Assert.Contains("text-align:center", Paragraph(html, "00000000"));
        Assert.DoesNotContain("text-align:center", Paragraph(html, "1111"));
    }

    [Fact]
    public void FlowLayout_KeepsTheBackgroundATextIsSetOn()
    {
        var html = FlowHtml(out _);
        Assert.Contains("background-color:#FFFF00", Paragraph(html, "3333"));
        Assert.DoesNotContain("background-color", Paragraph(html, "1111"));
    }

    [Fact]
    public void FlowLayout_WritesARuledGridAsATable()
    {
        var html = FlowHtml(out _);
        var table = Regex.Match(html, "<table.*?</table>", RegexOptions.Singleline).Value;
        Assert.Equal(2, Regex.Matches(table, "<tr").Count);
        Assert.Equal(4, Regex.Matches(table, "<td").Count);
        Assert.Matches(new Regex("4441.*4442.*4443.*4444", RegexOptions.Singleline), table);
        Assert.Contains("border:", table);
        Assert.DoesNotContain("4441", html.Replace(table, ""));
    }

    [Fact]
    public void FlowLayout_SavesAPictureBesideTheDocument_AndRefersToIt()
    {
        var html = FlowHtml(out var dir);
        var src = Regex.Match(html, "<img src=\"([^\"]+)\"").Groups[1].Value;
        Assert.StartsWith("out_files/img_", src);
        var bytes = File.ReadAllBytes(Path.Combine(dir, src.Replace('/', Path.DirectorySeparatorChar)));
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, bytes.Take(4).ToArray());
    }

    [Fact]
    public void FlowLayout_ToAStream_KeepsPicturesAndStylesInsideTheDocument()
    {
        using var doc = new Document(new MemoryStream(BuildPdf()));
        using var output = new MemoryStream();
        doc.Save(output, new HtmlSaveOptions
        {
            FixedLayout = false,
            PartsEmbeddingMode = HtmlSaveOptions.PartsEmbeddingModes.EmbedAllIntoHtml,
        });
        var html = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("<img src=\"data:image/png;base64,", html);
        Assert.Contains("font-size: 12pt", html);
        Assert.DoesNotContain("<link", html);
    }

    [Fact]
    public void FlowLayout_DontSave_LeavesPicturesOut()
    {
        var dir = NewFolder();
        var html = File.ReadAllText(SaveToFile(dir, new HtmlSaveOptions
        {
            FixedLayout = false,
            RasterImagesSavingMode = HtmlSaveOptions.RasterImagesSavingModes.DontSave,
        }));
        Assert.DoesNotContain("<img", html);
        Assert.Contains("1111", html);
    }

    [Fact]
    public void FlowLayout_SplitIntoPages_WritesOneDocumentForEachPage()
    {
        var dir = NewFolder();
        SaveToFile(dir, new HtmlSaveOptions { FixedLayout = false, SplitIntoPages = true }, pages: 2);
        foreach (var name in new[] { "out1.html", "out2.html" })
        {
            var html = File.ReadAllText(Path.Combine(dir, name));
            Assert.Single(Regex.Matches(html, "<table").Cast<Match>());
            Assert.DoesNotContain("absolute", html);
        }
        Assert.False(File.Exists(Path.Combine(dir, "out.html")));
    }

    [Fact]
    public void FlowLayout_NamesTheFamilySizeAndColourOfTheText()
    {
        FlowHtml(out var dir);
        var css = File.ReadAllText(Path.Combine(dir, "out_files", "style.css"));
        Assert.Contains("font-family: \"Helvetica\", sans-serif", css);
        Assert.Contains("font-size: 12pt", css);
        Assert.Contains("color: #000000", css);
    }
}
