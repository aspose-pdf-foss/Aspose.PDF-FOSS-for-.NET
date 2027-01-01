using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>Character spacing follows each glyph a string shows: a ligature - one code its font's map reads as two
/// letters - has the spacing after it once, not once a letter.</summary>
public class SpacingAfterALigatureTests
{
    // A journal's line set letter by letter, 0.4 em of character spacing taken back by a kern after each letter and left
    // standing where a word ends: the full stop and the ligature opening the next word (code 8) are one string.
    private const string Kerned = "BT /F1 1 Tf 10 0 0 10 100 700 Tm 0.4 Tc [(w)400(i)400(t)400(hM)400(G)400(.\\010)400(ed)400(i)400(d)] TJ ET\n";
    // A heading spaced out by the same spacing, the ligature within one string.
    private const string Shown = "BT /F1 1 Tf 10 0 0 10 100 700 Tm 0.4 Tc (A\\010EME) Tj ET\n";

    private static byte[] Build(string content, string ligature)
    {
        var map = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /T def /CMapType 2 def"
            + " 1 begincodespacerange <00> <FF> endcodespacerange 1 beginbfchar <08> <" + ligature + "> endbfchar endcmap"
            + " CMapName currentdict /CMap defineresource pop end end";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding /ToUnicode 6 0 R >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            $"<< /Length {map.Length} >>\nstream\n{map}\nendstream",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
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

    /// <summary>Where the line's text ends, and the text.</summary>
    private static (double End, string Text) Line(string content, string ligature)
    {
        using var doc = new Document(new MemoryStream(Build(content, ligature)));
        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        var fragments = absorber.TextFragments.Cast<TextFragment>().OrderBy(f => f.Rectangle!.LLX).ToList();
        return (fragments.Max(f => f.Rectangle!.URX), string.Concat(fragments.Select(f => f.Text)));
    }

    [Theory]
    [InlineData(Kerned)]
    [InlineData(Shown)]
    public void ALineEndsWhereItDoesWhateverItsLigatureIsReadAs(string content)
    {
        // The same glyphs, the code read as one letter and as the two letters of the ligature: the pen is where it is.
        var (one, _) = Line(content, "0054");
        var (two, text) = Line(content, "00540068");
        Assert.Contains("Th", text, StringComparison.Ordinal);
        // (counted once a letter, the spacing set the line's end 4 pt further right)
        Assert.InRange(two, one - 0.05, one + 0.05);
    }
}
