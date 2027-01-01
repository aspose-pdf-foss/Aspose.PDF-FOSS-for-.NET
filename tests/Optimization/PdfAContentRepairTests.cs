using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>A PDF/A-2 conversion repairs two things of a page's content it reported as beyond repair or did not see:
/// graphics states saved back to back past the nesting limit of 28 (ISO 19005-2 6.1.13) are saved once, each restore
/// left in the state it was in, where the conversion failed; and a simple TrueType font's show of a code its program
/// has no glyph for (6.2.11.8) gives the code up and keeps its advance, where the conversion reported success over
/// it. A conversion that does not strip reports the glyph instead.</summary>
public class PdfAContentRepairTests
{
    private const int Deep = 30;

    /// <summary>A one-page document drawing <paramref name="content"/>, with font F1 a simple TrueType font whose
    /// embedded program maps the codes 32 to 126 only.</summary>
    private static Document Build(string content)
    {
        var program = PdfBuilder.BuildMinimalTrueTypeFont();
        var widths = string.Join(" ", Enumerable.Repeat("500", 95));
        var objects = new List<object>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            $"<< /Type /Font /Subtype /TrueType /BaseFont /ABCDEF+TestFont /FirstChar 32 /LastChar 126 /Widths [{widths}]"
                + " /Encoding /WinAnsiEncoding /FontDescriptor 6 0 R >>",
            "<< /Type /FontDescriptor /FontName /ABCDEF+TestFont /Flags 32 /FontBBox [0 -200 1000 800] /ItalicAngle 0"
                + " /Ascent 800 /Descent -200 /CapHeight 700 /StemV 80 /MissingWidth 250 /FontFile2 7 0 R >>",
            program,
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            Write($"{i + 1} 0 obj\n");
            if (objects[i] is byte[] bytes)
            {
                Write($"<< /Length {bytes.Length} /Length1 {bytes.Length} >>\nstream\n");
                ms.Write(bytes);
                Write("\nendstream");
            }
            else Write((string)objects[i]);
            Write("\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return new Document(new MemoryStream(ms.ToArray()));
    }

    private static (string Content, string Log, bool Verdict) Convert(string content, ConvertErrorAction action,
        PdfFormat format = PdfFormat.PDF_A_2B)
    {
        using var document = Build(content);
        using var log = new MemoryStream();
        var verdict = document.Convert(new PdfFormatConversionOptions(log, format, action));
        var saved = new MemoryStream();
        document.Save(saved);
        using var converted = new Document(new MemoryStream(saved.ToArray()));
        return (Compat.Latin1.GetString(converted.Pages[1].GetContentStreamBytes()!), Encoding.UTF8.GetString(log.ToArray()), verdict);
    }

    private static string[] Operators(string content) =>
        content.Split((char[])[' ', '\n', '\r'], System.StringSplitOptions.RemoveEmptyEntries);

    private static int Depth(string content)
    {
        int depth = 0, deepest = 0;
        foreach (var op in Operators(content))
        {
            if (op == "q") deepest = System.Math.Max(deepest, ++depth);
            else if (op == "Q") depth--;
        }
        return deepest;
    }

    [Fact]
    public void SavesBackToBackPastTheLimitAreSavedOnce()
    {
        var content = string.Concat(Enumerable.Repeat("q ", Deep))
            + string.Concat(Enumerable.Range(0, Deep).Select(i => $"0 0 1 rg {i} {i} 5 5 re f Q "));
        var (converted, log, verdict) = Convert(content, ConvertErrorAction.None);
        Assert.True(verdict, log);
        Assert.True(Depth(converted) <= 1, converted);
        // The log tells what the conversion did: the nesting, as a problem it repaired.
        Assert.Matches("Convertable=\"True\"[^<]*>Maximum number of q/Q operators nesting levels exceeded", log);
        Assert.DoesNotMatch("Convertable=\"False\"[^<]*>Maximum number of q/Q", log);
        // What is drawn and in which state is unchanged: every fill follows its colour, in order.
        Assert.Equal(Deep, Operators(converted).Count(op => op == "f"));
        Assert.Equal(Operators(content).Where(op => op is not ("q" or "Q")), Operators(converted).Where(op => op is not ("q" or "Q")));
    }

    [Fact]
    public void SavesOfDifferentStatesPastTheLimitStayAProblem()
    {
        var content = string.Concat(Enumerable.Repeat("q 1 0 0 1 1 1 cm ", Deep)) + "0 0 5 5 re f" + string.Concat(Enumerable.Repeat(" Q", Deep));
        var (_, log, verdict) = Convert(content, ConvertErrorAction.Delete);
        Assert.False(verdict);
        Assert.Matches("Convertable=\"False\"[^<]*>Maximum number of q/Q operators nesting levels exceeded", log);
        Assert.DoesNotMatch("Convertable=\"True\"[^<]*>Maximum number of q/Q", log);
    }

    [Fact]
    public void AStrippingConversionTakesTheNotdefCodeOutOfAShowKeepingItsAdvance()
    {
        var (converted, log, verdict) = Convert("BT /F1 12 Tf 10 10 Td (A\u0001B) Tj ET", ConvertErrorAction.Delete);
        Assert.True(verdict, log);
        Assert.Contains("[<41> -250 <42> ] TJ", converted);
        Assert.Contains("references the .notdef glyph - its codes removed", log);
    }

    [Fact]
    public void AConversionThatKeepsWhatItCannotRepairReportsTheNotdefShow()
    {
        var (converted, log, verdict) = Convert("BT /F1 12 Tf 10 10 Td (A\u0001B) Tj ET", ConvertErrorAction.None);
        Assert.False(verdict);
        Assert.Contains("(A\u0001B) Tj", converted);
        Assert.Contains("references the .notdef glyph.", log);
    }

    [Fact]
    public void AStrippingConversionTakesTheNotdefCodeOutOfAnArrayShowKeepingItsAdjustments()
    {
        var (converted, log, verdict) = Convert("BT /F1 12 Tf 10 10 Td [(A\u0001) -100 <42>] TJ ET", ConvertErrorAction.Delete);
        Assert.True(verdict, log);
        Assert.Contains("[<41> -250 -100 <42> ] TJ", converted);
        Assert.Contains("references the .notdef glyph - its codes removed", log);
    }

    [Fact]
    public void ACodeTheEncodingNamesIsNoCertainNotdefShow()
    {
        // WinAnsi names 0xE9 eacute: a viewer may reach the glyph by its name, so the program's cmap gives no verdict.
        var (converted, log, _) = Convert("BT /F1 12 Tf 10 10 Td (A\u00e9B) Tj ET", ConvertErrorAction.Delete);
        Assert.Contains("(A\u00e9B) Tj", converted);
        Assert.DoesNotContain(".notdef", log);
    }

    [Fact]
    public void APartOneConversionLeavesANotdefShowAlone()
    {
        // The .notdef rule is part 2's and part 3's; part 1 asks nothing of the glyphs a show reaches.
        var (converted, log, _) = Convert("BT /F1 12 Tf 10 10 Td (A\u0001B) Tj ET", ConvertErrorAction.Delete, PdfFormat.PDF_A_1B);
        Assert.Contains("(A\u0001B) Tj", converted);
        Assert.DoesNotContain(".notdef", log);
    }

    [Fact]
    public void AShowOfGlyphsTheProgramHasIsLeftAsItIs()
    {
        var (converted, log, verdict) = Convert("BT /F1 12 Tf 10 10 Td (AB) Tj ET", ConvertErrorAction.Delete);
        Assert.True(verdict, log);
        Assert.Contains("(AB) Tj", converted);
        Assert.DoesNotContain(".notdef", log);
    }
}
