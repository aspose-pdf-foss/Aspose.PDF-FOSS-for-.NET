using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.Optimization;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>A composite font's /CIDSet names the CIDs its program holds (PDF/A-1 6.3.5, PDF/UA-1
/// 7.21.4.2): when font subsetting cuts the program to the glyphs in use, the set is restated
/// for the cut program, where it kept naming the whole face and a valid PDF/UA file failed.</summary>
public class SubsetCidSetTests
{
    private const int FaceGlyphs = 96;  // the minimal face: .notdef and ASCII 32-126

    /// <summary>A tagged PDF/UA page showing "Hi" in the minimal face as a Type0 font under
    /// Identity-H, its descriptor stating a /CIDSet of <paramref name="statedCids"/> CIDs (the whole
    /// face by default), or none; with <paramref name="mappedCids"/> its /CIDToGIDMap is a stream
    /// mapping that many CIDs to the glyphs of the same number.</summary>
    private static byte[] TaggedPage(bool statesCidSet, int mappedCids = 0, int statedCids = FaceGlyphs)
    {
        var face = PdfBuilder.BuildMinimalTrueTypeFont();
        var cidSet = new byte[(statedCids + 7) / 8];
        for (var gid = 0; gid < statedCids; gid++) cidSet[gid / 8] |= (byte)(0x80 >> (gid % 8));
        var map = new byte[mappedCids * 2];
        for (var cid = 0; cid < mappedCids; cid++) map[cid * 2 + 1] = (byte)cid;
        const string content = "/P <</MCID 0>> BDC BT /F1 18 Tf 72 700 Td <0029004A> Tj ET EMC";
        const string xmp = "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" +
            "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description rdf:about=\"\" " +
            "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:pdfuaid=\"http://www.aiim.org/pdfua/ns/id/\">" +
            "<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">CIDSet</rdf:li></rdf:Alt></dc:title><pdfuaid:part>1</pdfuaid:part>" +
            "</rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>";
        var latin1 = Encoding.GetEncoding("ISO-8859-1");
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /StructTreeRoot 11 0 R /MarkInfo << /Marked true >> /Lang (en-US) " +
                "/Metadata 15 0 R /ViewerPreferences << /DisplayDocTitle true >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /StructParents 0 /Tabs /S " +
                "/Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type0 /BaseFont /Minimal /Encoding /Identity-H /DescendantFonts [6 0 R] /ToUnicode 10 0 R >>",
            "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Minimal /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) " +
                "/Supplement 0 >> /FontDescriptor 7 0 R /CIDToGIDMap " + (mappedCids > 0 ? "16 0 R" : "/Identity") + " /DW 600 >>",
            "<< /Type /FontDescriptor /FontName /Minimal /Flags 32 /FontBBox [0 -200 1000 800] /ItalicAngle 0 /Ascent 800 " +
                "/Descent -200 /CapHeight 700 /StemV 80 /FontFile2 8 0 R" + (statesCidSet ? " /CIDSet 9 0 R" : "") + " >>",
            $"<< /Length {face.Length} /Length1 {face.Length} >>\nstream\n{latin1.GetString(face)}\nendstream",
            $"<< /Length {cidSet.Length} >>\nstream\n{latin1.GetString(cidSet)}\nendstream",
            "<< /Length 0 >>\nstream\n\nendstream",
            "<< /Type /StructTreeRoot /K 12 0 R /ParentTree 14 0 R /ParentTreeNextKey 1 >>",
            "<< /Type /StructElem /S /Document /P 11 0 R /K [13 0 R] >>",
            "<< /Type /StructElem /S /P /P 12 0 R /Pg 3 0 R /K 0 /ActualText (Hi) >>",
            "<< /Nums [0 [13 0 R]] >>",
            $"<< /Type /Metadata /Subtype /XML /Length {xmp.Length} >>\nstream\n{xmp}\nendstream",
            $"<< /Length {map.Length} >>\nstream\n{latin1.GetString(map)}\nendstream",
        };
        var toUnicode = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /U def " +
            "1 begincodespacerange <0000> <FFFF> endcodespacerange 2 beginbfchar <0029> <0048> <004A> <0069> endbfchar " +
            "endcmap CMapName currentdict /CMap defineresource pop end end";
        objects[9] = $"<< /Length {toUnicode.Length} >>\nstream\n{toUnicode}\nendstream";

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
        return latin1.GetBytes(body.ToString());
    }

    private static PdfDictionary DescriptorOf(Document document)
    {
        var reader = document.Reader;
        var fonts = reader.ResolveDict(reader.ResolveDict(document.Pages[1].Dict.Get("Resources"))!.Get("Font"))!;
        var type0 = reader.ResolveDict(fonts.Get("F1"))!;
        var cidFont = reader.ResolveDict(((PdfArray)reader.Resolve(type0.Get("DescendantFonts"))!)[0])!;
        return reader.ResolveDict(cidFont.Get("FontDescriptor"))!;
    }

    private static int Marked(byte[] bits) => bits.Sum(b => Enumerable.Range(0, 8).Count(i => (b >> i & 1) == 1));

    private static string UaLog(Document document)
    {
        using var log = new MemoryStream();
        document.Validate(log, PdfFormat.PDF_UA_1);
        return Encoding.UTF8.GetString(log.ToArray());
    }

    [Fact]
    public void SubsetFonts_RestatesTheCidSetForTheCutProgram()
    {
        using (var source = new Document(new MemoryStream(TaggedPage(statesCidSet: true))))
            Assert.DoesNotContain("7.21.4.2", UaLog(source));

        using var document = new Document(new MemoryStream(TaggedPage(statesCidSet: true)));
        document.OptimizeResources(new OptimizationOptions { SubsetFonts = true });
        var saved = new MemoryStream();
        document.Save(saved);

        using var reread = new Document(new MemoryStream(saved.ToArray()));
        var descriptor = DescriptorOf(reread);
        var program = reread.Reader.DecodeStream(reread.Reader.ResolveStream(descriptor.Get("FontFile2"))!);
        var glyphs = PdfAValidator.EmbeddedGlyphCount(program);
        Assert.True(glyphs < FaceGlyphs, $"the program was not cut: {glyphs} glyphs");
        var cidSet = reread.Reader.DecodeStream(reread.Reader.ResolveStream(descriptor.Get("CIDSet"))!);
        Assert.Equal(glyphs, Marked(cidSet));
        Assert.DoesNotContain("7.21.4.2", UaLog(reread));
    }

    /// <summary>Under a /CIDToGIDMap stream the CIDs a program holds are the ones the map sends to
    /// a glyph of it, not its glyph count: a set naming those passes, one naming the whole face does
    /// not. The conversion states the set that way, and validation of what it wrote failed.</summary>
    [Fact]
    public void Validate_CountsTheCidsAMapSendsToAGlyph()
    {
        const int mapped = 80; // past CID 0x4A, the "i" shown
        using (var stated = new Document(new MemoryStream(TaggedPage(statesCidSet: true, mapped, statedCids: mapped))))
            Assert.DoesNotContain("7.21.4.2", UaLog(stated));
        using (var whole = new Document(new MemoryStream(TaggedPage(statesCidSet: true, mapped))))
            Assert.Contains("7.21.4.2", UaLog(whole));
    }

    [Fact]
    public void SubsetFonts_AFontStatingNoCidSetGetsNone()
    {
        using var document = new Document(new MemoryStream(TaggedPage(statesCidSet: false)));
        document.OptimizeResources(new OptimizationOptions { SubsetFonts = true });
        var saved = new MemoryStream();
        document.Save(saved);

        using var reread = new Document(new MemoryStream(saved.ToArray()));
        Assert.Null(DescriptorOf(reread).Get("CIDSet"));
    }
}
