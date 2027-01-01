using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A print driver embeds a whole face under a name that says nothing of it ("CIDFont+F1") and maps
/// only the characters the page shows. Text replaced in such a run by characters the map lacks is written in
/// the installed face the embedded program names - a bold run stays bold.</summary>
public sealed class AnonymousFontReplacementTests
{
    private static byte[]? InstalledBoldSerif()
    {
        try { return FontRepository.FindFont("Times New Roman Bold")?.SourceFontData?.TtfData; }
        catch { return null; }
    }

    private static byte[] BuildPdf(byte[] program, string shownHex, string toUnicode)
    {
        var content = $"BT /F1 12 Tf 72 700 Td <{shownHex}> Tj ET";
        var objects = new List<object>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type0 /BaseFont /CIDFont+F1 /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>",
            "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /CIDFont+F1 /CIDToGIDMap /Identity /DW 600"
                + " /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor 7 0 R >>",
            "<< /Type /FontDescriptor /FontName /CIDFont+F1 /Flags 6 /FontBBox [-558 -307 2000 1026] /ItalicAngle 0"
                + " /Ascent 891 /Descent -216 /CapHeight 662 /StemV 80 /FontFile2 9 0 R >>",
            $"<< /Length {toUnicode.Length} >>\nstream\n{toUnicode}\nendstream",
            program,
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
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
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    [Fact]
    public void TextReplacedInABoldRunOfAnAnonymousFontStaysBold()
    {
        if (InstalledBoldSerif() is not { } program) return; // the face is not installed here
        var glyphs = new GlyphOutlineParser(program).CMap;
        const string shown = "TAG";
        var hex = string.Concat(shown.Select(ch => glyphs[ch].ToString("X4")));
        var map = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /Adobe-Identity-UCS def"
            + " /CMapType 2 def 1 begincodespacerange <0000> <FFFF> endcodespacerange "
            + $"{shown.Length} beginbfchar "
            + string.Concat(shown.Select(ch => $"<{glyphs[ch]:X4}> <{(int)ch:X4}> "))
            + "endbfchar endcmap CMapName currentdict /CMap defineresource pop end end";

        using var doc = new Document(new MemoryStream(BuildPdf(program, hex, map)));
        var absorber = new TextFragmentAbsorber(shown);
        doc.Pages[1].Accept(absorber);
        Assert.Single(absorber.TextFragments.Cast<TextFragment>()).Text = "Value 1";

        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(saved);
        var found = new TextFragmentAbsorber("Value 1");
        reopened.Pages[1].Accept(found);
        var face = Assert.Single(found.TextFragments.Cast<TextFragment>()).TextState.Font?.FontName ?? string.Empty;
        Assert.Contains("Bold", face);
    }
}
