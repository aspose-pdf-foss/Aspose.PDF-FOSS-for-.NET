using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Fonts;

/// <summary>A predefined CMap written as a CMap file - what a PDF/A-1 file carries in place of the bare name - says
/// what the table says, and a font that carries one is read by it.</summary>
public sealed class PredefinedCMapStreamTests
{
    private const string ShiftJis = "90ms-RKSJ-H";

    /// <summary>The CMap file's ranges, read back, give every code the CID the table gives it, with the code
    /// lengths of the codespace.</summary>
    [Fact]
    public void TheCMapFileStatesTheTablesRanges()
    {
        var table = PredefinedCMap.Get(ShiftJis);
        var file = table.Program(ShiftJis, "Adobe", "Japan1", 2, 0);

        Assert.Contains("/CMapName /90ms-RKSJ-H def", file);
        Assert.Contains("/WMode 0 def", file);
        Assert.Contains("/Registry (Adobe) def", file);
        Assert.Contains("/Ordering (Japan1) def", file);
        var blocks = Regex.Matches(file, @"(\d+) begincidrange\n(.*?)endcidrange", RegexOptions.Singleline);
        Assert.NotEmpty(blocks);
        var ranges = 0;
        foreach (Match block in blocks)
        {
            var lines = block.Groups[2].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(int.Parse(block.Groups[1].Value), lines.Length);
            Assert.InRange(lines.Length, 1, 100);
            foreach (var line in lines)
            {
                var range = Regex.Match(line, @"^<([0-9A-F]+)> <([0-9A-F]+)> (\d+)$");
                Assert.True(range.Success, line);
                Assert.Equal(range.Groups[1].Length, range.Groups[2].Length);
                int first = Convert.ToInt32(range.Groups[1].Value, 16), last = Convert.ToInt32(range.Groups[2].Value, 16);
                Assert.Equal(int.Parse(range.Groups[3].Value), table.Cid(first));
                Assert.Equal(int.Parse(range.Groups[3].Value) + last - first, table.Cid(last));
                // One code of the range, as bytes, is as long as the range's codes are written.
                Assert.Equal(range.Groups[1].Length / 2, table.Bytes([first]).Length);
                ranges++;
            }
        }
        Assert.True(ranges > 100, "a Shift-JIS table of " + ranges + " ranges");
    }

    /// <summary>The vertical writing mode is stated in the file as asked.</summary>
    [Fact]
    public void TheCMapFileStatesTheWritingModeAsked()
    {
        var file = PredefinedCMap.Get(ShiftJis).Program(ShiftJis + PredefinedCMap.VerticalCopySuffix, "Adobe", "Japan1", 2, 1);
        Assert.Contains("/WMode 1 def", file);
        Assert.Contains("/CMapName /90ms-RKSJ-H-Vertical def", file);
    }

    /// <summary>A font is declared with a predefined CMap by name, or by a stream that carries it - under its own
    /// name, or as the horizontal table written for a vertical font; not under Identity, nor by a stream with a
    /// name of its own.</summary>
    [Theory]
    [InlineData("/Encoding /90ms-RKSJ-H", true)]
    [InlineData("/Encoding 6 0 R", true)]
    [InlineData("/Encoding 7 0 R", true)]
    [InlineData("/Encoding 8 0 R", false)]
    [InlineData("/Encoding /Identity-H", false)]
    [InlineData("/Encoding /UniGB-UTF16-H", false)]
    public void AFontIsDeclaredWithAPredefinedCMapByNameOrByACarriedStream(string encoding, bool declared)
    {
        var pdf = Pdf(
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << /Font << /F1 5 0 R >> >> >>",
            "<< >>",
            $"<< /Type /Font /Subtype /Type0 /BaseFont /Face {encoding} >>",
            "<< /Type /CMap /CMapName /90ms-RKSJ-H /Length 0 >>\nstream\n\nendstream",
            "<< /Type /CMap /CMapName /90ms-RKSJ-H-Vertical /WMode 1 /Length 0 >>\nstream\n\nendstream",
            "<< /Type /CMap /CMapName /Own-H /Length 0 >>\nstream\n\nendstream");
        using var doc = Document.Open(pdf);
        var font = doc.Reader.ResolveDict(new PdfIndirectRef(5, 0))!;

        var cmap = PredefinedCMap.DeclaredBy(font, doc.Reader);

        Assert.Equal(declared, cmap is not null);
        if (declared) Assert.Equal(ShiftJis, cmap!.Name);
    }

    private static byte[] Pdf(params string[] objects)
    {
        var text = new StringBuilder("%PDF-1.7\n");
        var offsets = new int[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = text.Length;
            text.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = text.Length;
        text.Append("xref\n0 ").Append(objects.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) text.Append(offset.ToString("D10")).Append(" 00000 n \n");
        text.Append("trailer\n<< /Size ").Append(objects.Length + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(text.ToString());
    }
}
