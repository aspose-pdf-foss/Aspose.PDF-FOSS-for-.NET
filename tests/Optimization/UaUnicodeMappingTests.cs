using System.IO;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

public class UaUnicodeMappingTests
{
    /// <summary>A page in a Type 1 font whose /Differences give its codes the producer's own
    /// glyph names ("g18" for code 65) over an explicit WinAnsi base encoding.</summary>
    private static byte[] BuildProducerNamedFont()
    {
        const string content = "BT /F1 24 Tf 72 700 Td (AB) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /FirstChar 65 /LastChar 66 /Widths [667 667] " +
                "/Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [65 /g18 /g19] >> >>",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    [Fact]
    public void ProducerGlyphNames_AreMappedToTheBaseEncodingsCharacters_TheTextReadsTheSame()
    {
        using var source = new Document(new MemoryStream(BuildProducerNamedFont()));
        var before = new TextAbsorber();
        source.Pages[1].Accept(before);
        Assert.Equal("AB", before.Text.Trim());

        using var doc = new Document(new MemoryStream(BuildProducerNamedFont()));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None));
        using var output = new MemoryStream();
        doc.Save(output);

        using var saved = new Document(new MemoryStream(output.ToArray()));
        var after = new TextAbsorber();
        saved.Pages[1].Accept(after);
        Assert.Equal(before.Text.Trim(), after.Text.Trim());
        Assert.Contains("<41> <0041>", ToUnicodeText(saved));
    }

    /// <summary>A page in an embedded Identity-H TrueType font whose /ToUnicode maps its two codes
    /// (<c>&lt;0024&gt;</c> "A", <c>&lt;0025&gt;</c> "B") but declares a code space narrower than the font's
    /// codes, so the conversion writes the map again, as a new object.</summary>
    private static byte[] BuildNarrowCodeSpaceIdentityFont()
    {
        const string content = "BT /F1 24 Tf 72 700 Td <00240025> Tj ET";
        const string toUnicode = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /T def /CMapType 2 def"
            + " 1 begincodespacerange <0003> <005C> endcodespacerange"
            + " 2 beginbfchar <0024> <0041> <0025> <0042> endbfchar endcmap"
            + " CMapName currentdict /CMap defineresource pop end end";
        var program = PdfBuilder.BuildMinimalTrueTypeFont();
        var objects = new object[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type0 /BaseFont /ABCDEF+TestFont /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 8 0 R >>",
            "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /ABCDEF+TestFont /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >>"
                + " /DW 500 /CIDToGIDMap /Identity /FontDescriptor 7 0 R >>",
            "<< /Type /FontDescriptor /FontName /ABCDEF+TestFont /Flags 4 /FontBBox [0 -200 1000 800] /ItalicAngle 0"
                + " /Ascent 800 /Descent -200 /CapHeight 700 /StemV 80 /FontFile2 9 0 R >>",
            $"<< /Length {toUnicode.Length} >>\nstream\n{toUnicode}\nendstream",
            program,
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Length];
        for (var i = 0; i < objects.Length; i++)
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
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    [Fact]
    public void AMapTheConversionWritesAgain_ReadsTheSameTextBeforeTheDocumentIsSaved()
    {
        using var doc = new Document(new MemoryStream(BuildNarrowCodeSpaceIdentityFont()));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        // The map was written again over the whole code space, as a new object.
        Assert.Contains("<0000> <FFFF>", ToUnicodeText(doc));

        var absorber = new TextAbsorber();
        doc.Pages[1].Accept(absorber);
        Assert.Equal("AB", absorber.Text.Trim());
        var marked = doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true)
            .Where(i => i.Kind == Aspose.Pdf.LogicalStructure.MarkedContentKind.Text);
        Assert.Equal("AB", string.Concat(marked.Select(i => i.Text)).Trim());
    }

    /// <summary>A page in a composite SimSun the file does not embed, declared over the Unicode CMap
    /// UniGB-UTF16-H: its two-byte codes are the characters it shows. The conversion embeds the installed
    /// face and restates the font over Identity-H, its map from character to glyph and its /ToUnicode new
    /// objects.</summary>
    private static byte[] BuildUnicodeCMapCjkFont(string text)
    {
        var codes = string.Concat(text.Select(c => ((int)c).ToString("X4")));
        var content = $"BT /F1 24 Tf 72 700 Td <{codes}> Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type0 /BaseFont /SimSun /Encoding /UniGB-UTF16-H /DescendantFonts [6 0 R] >>",
            "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /SimSun /CIDSystemInfo << /Registry (Adobe) /Ordering (GB1) /Supplement 2 >>"
                + " /DW 1000 /FontDescriptor 7 0 R >>",
            "<< /Type /FontDescriptor /FontName /SimSun /Flags 6 /FontBBox [0 -141 997 856] /ItalicAngle 0"
                + " /Ascent 856 /Descent -141 /CapHeight 684 /StemV 80 >>",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    [Fact]
    public void AUnicodeCMapFontTheConversionRestates_ReadsItsCharactersBeforeAndAfterTheSave()
    {
        if (Aspose.Pdf.Text.SystemFontResolver.ResolveDocumentFont("SimSun") is null) return; // Skip where SimSun is not installed
        const string text = "高等教育出版社";
        using var doc = new Document(new MemoryStream(BuildUnicodeCMapCjkFont(text)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        // Restated over Identity-H: its codes stay the characters, and the map that says so reads at once.
        Assert.Contains("Identity-H", doc.Reader.ResolveDict(doc.Reader.ResolveDict(doc.Reader.ResolveDict(
            doc.Pages[1].Dict.Get("Resources"))?.Get("Font"))?.Get("F1"))?.GetName("Encoding") ?? "");
        var absorber = new TextAbsorber();
        doc.Pages[1].Accept(absorber);
        Assert.Equal(text, absorber.Text.Trim());

        using var output = new MemoryStream();
        doc.Save(output);
        using var saved = new Document(new MemoryStream(output.ToArray()));
        var after = new TextAbsorber();
        saved.Pages[1].Accept(after);
        Assert.Equal(text, after.Text.Trim());
    }

    private static string ToUnicodeText(Document doc)
    {
        var reader = doc.Reader;
        var resources = reader.ResolveDict(doc.Pages[1].Dict.Get("Resources"));
        var font = reader.ResolveDict(reader.ResolveDict(resources?.Get("Font"))?.Get("F1"));
        var stream = reader.ResolveStream(font?.Get("ToUnicode"));
        return stream is null ? "" : Compat.Latin1.GetString(reader.DecodeStream(stream));
    }
}
