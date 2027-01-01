using System.Text;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Fonts;

/// <summary>What a font's descriptor says of its kind - serifs, one width for every glyph - is read off its /Flags.</summary>
public class FontDescriptorKindTests
{
    // /Flags: fixed pitch 1, serif 2, nonsymbolic 32.
    private const int Nonsymbolic = 32, Serif = 2, FixedPitch = 1;

    /// <summary>A page of one line set in a simple font named <paramref name="baseFont"/> whose descriptor states
    /// <paramref name="flags"/>; no descriptor at all when <paramref name="flags"/> is null.</summary>
    private static Document Build(string baseFont, int? flags)
    {
        const string content = "BT /F1 12 Tf 72 700 Td (Readings) Tj ET";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            $"<< /Type /Font /Subtype /Type1 /BaseFont /{baseFont} /Encoding /WinAnsiEncoding{(flags is null ? "" : " /FontDescriptor 6 0 R")} >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            $"<< /Type /FontDescriptor /FontName /{baseFont} /Flags {flags ?? 0} /FontBBox [0 -200 1000 800] /ItalicAngle 0 /Ascent 800 /Descent -200 /CapHeight 700 /StemV 80 >>",
        };
        var ms = new MemoryStream();
        void Write(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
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
        ms.Position = 0;
        return new Document(ms);
    }

    private static Font FontOf(Document doc)
    {
        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments).TextState.Font!;
    }

    [Theory]
    [InlineData(Nonsymbolic | Serif, true, false)]
    [InlineData(Nonsymbolic | FixedPitch, false, true)]
    [InlineData(Nonsymbolic, false, false)]
    [InlineData(null, false, false)]
    public void AFontSaysItsKindAsItsDescriptorDoes(int? flags, bool serif, bool fixedPitch)
    {
        using var doc = Build("Readings-Regular", flags);
        var font = FontOf(doc);
        Assert.Equal(serif, font.IsSerif);
        Assert.Equal(fixedPitch, font.IsFixedPitch);
    }
}
