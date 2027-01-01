using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.Tests.Redaction;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>What a PDF/A conversion left in the file while it reported success, and the validation passed: integers
/// past the range in page content, strings past the longest, overprint mode 1 with an ICC-based CMYK space, metadata
/// of an object whose title names no language, and the version of a PDF 2.0 source.</summary>
public class PdfAContentRuleTests
{
    private static byte[] Edited(string content, string resources, string catalog = "", params RawPage.Obj[] extra) =>
        RawPage.Build(content, resources, catalog, string.Empty, extra);

    private static (Document Converted, string Log, bool Verdict) Convert(byte[] pdf, PdfFormat format,
        ConvertErrorAction action = ConvertErrorAction.Delete)
    {
        using var document = Document.Open(pdf);
        using var log = new MemoryStream();
        var verdict = document.Convert(new PdfFormatConversionOptions(log, format, action));
        var saved = new MemoryStream();
        document.Save(saved);
        return (new Document(new MemoryStream(saved.ToArray())), Encoding.UTF8.GetString(log.ToArray()), verdict);
    }

    private static string Problems(byte[] pdf, PdfFormat format)
    {
        using var document = Document.Open(pdf);
        using var log = new MemoryStream();
        document.Validate(log, format);
        return Encoding.UTF8.GetString(log.ToArray());
    }

    [Theory]
    [InlineData(PdfFormat.PDF_A_1B)]
    [InlineData(PdfFormat.PDF_A_2B)]
    [InlineData(PdfFormat.PDF_A_3B)]
    public void IntegersOfTheContentTakeTheirLimit(PdfFormat format)
    {
        const string integer = "Integer value is out of range";
        var form = new RawPage.Obj("<< /Type /XObject /Subtype /Form /BBox [0 0 100 100] >>",
            Encoding.ASCII.GetBytes("0 0 m 98765432101 5 l S"));
        var pdf = Edited("q -20254426988 24817606396 m 10 2147483647 l S Q /Fm Do (12345678901) pop", "<< /XObject << /Fm 5 0 R >> >>", "", form);
        Assert.Contains(integer, Problems(pdf, format));

        var (converted, log, verdict) = Convert(pdf, format);
        using (converted)
        {
            Assert.True(verdict, log);
            Assert.Contains(integer, log);
            var content = Encoding.ASCII.GetString(converted.Pages[1].GetContentStreamBytes()!);
            Assert.Contains("-2147483648 2147483647 m", content);
            Assert.Contains("10 2147483647 l", content);
            var resources = converted.Reader.ResolveDict(converted.Pages[1].Dict.Get("Resources"))!;
            var drawn = converted.Reader.ResolveStream(converted.Reader.ResolveDict(resources.Get("XObject"))!.Get("Fm"))!;
            Assert.Contains("2147483647 5 l", Encoding.ASCII.GetString(converted.Reader.DecodeStream(drawn)));
        }
    }

    private static string AltOf(Document document)
    {
        var action = document.Reader.ResolveDict(document.Reader.Catalog.Get("PieceInfo"))!;
        return Encoding.GetEncoding("ISO-8859-1").GetString(((PdfString)action.Get("Note")!).Value);
    }

    [Theory]
    [InlineData(PdfFormat.PDF_A_1B, 65536, 65535)]
    [InlineData(PdfFormat.PDF_A_2B, 32768, 32767)]
    [InlineData(PdfFormat.PDF_A_2B, 32767, 32767)]
    public void AStringPastTheLongestIsCutToIt(PdfFormat format, int length, int kept)
    {
        const string tooLong = "string object length";
        var pdf = Edited("q Q", "<< >>", $"/PieceInfo << /Note ({new string('a', length)}) >>");
        Assert.Equal(length > kept, Problems(pdf, format).Contains(tooLong));

        var (converted, log, verdict) = Convert(pdf, format);
        using (converted)
        {
            Assert.True(verdict, log);
            Assert.Equal(length > kept, log.Contains(tooLong));
            Assert.Equal(kept, AltOf(converted).Length);
        }
    }

    [Fact]
    public void AStringOfTwoByteCharactersIsCutBetweenThem()
    {
        var pdf = Edited("q Q", "<< >>", $"/PieceInfo << /Note <FEFF{string.Concat(Enumerable.Repeat("05D0", 20000))}> >>");
        var (converted, _, _) = Convert(pdf, PdfFormat.PDF_A_2B);
        using (converted)
        {
            var text = AltOf(converted);
            Assert.Equal(32766, text.Length);
            Assert.EndsWith("\u0005\u00D0", text);
        }
    }

    [Fact]
    public void AStringPastTheLongestIsReportedWhereNothingMayBeDeleted()
    {
        var note = new string('a', 40000);
        var (converted, log, verdict) = Convert(Edited("q Q", "<< >>", $"/PieceInfo << /Note ({note}) >>"), PdfFormat.PDF_A_2B, ConvertErrorAction.None);
        using (converted) Assert.Equal(note, AltOf(converted));
        Assert.False(verdict);
        Assert.Contains("Convertable=\"False\">The PDF string object length", log);
    }

    private static RawPage.Obj CmykProfile()
    {
        // The header of a printer profile for CMYK, and an empty table of tags.
        var profile = new byte[132];
        profile[3] = 132;
        profile[8] = 2;
        Encoding.ASCII.GetBytes("prtrCMYKLab ").CopyTo(profile, 12);
        Encoding.ASCII.GetBytes("acsp").CopyTo(profile, 36);
        return new RawPage.Obj("<< /N 4 >>", profile);
    }

    [Theory]
    [InlineData("/Icc cs 0 0 0 1 scn /Over gs 10 10 50 50 re f", true)]
    [InlineData("/Icc CS 0 0 0 1 SCN /Over gs 10 10 50 50 re S", true)]
    [InlineData("q /Icc cs /Over gs Q 0 0 0 rg 10 10 50 50 re f", false)]
    [InlineData("/Icc cs 0 0 0 1 scn 10 10 50 50 re f /Over gs 0 0 0 rg 10 10 50 50 re f", false)]
    public void OverprintModeOneIsTakenBackWhereAnIccCmykPaintOverprints(string content, bool atFault)
    {
        const string mode = "Overprint mode is 1";
        var pdf = Edited(content, "<< /ColorSpace << /Icc [/ICCBased 5 0 R] >> /ExtGState << /Over << /OP true /op true /OPM 1 >> >> >>",
            "", CmykProfile());
        Assert.Equal(atFault, Problems(pdf, PdfFormat.PDF_A_2B).Contains(mode));

        var (converted, log, _) = Convert(pdf, PdfFormat.PDF_A_2B);
        using (converted)
        {
            Assert.Equal(atFault, log.Contains(mode));
            var resources = converted.Reader.ResolveDict(converted.Pages[1].Dict.Get("Resources"))!;
            var states = converted.Reader.ResolveDict(resources.Get("ExtGState"))!;
            Assert.Equal(atFault ? 0 : 1, converted.Reader.ResolveDict(states.Get("Over"))!.GetInt("OPM"));
        }
    }

    private static byte[] Packet(string title) => Encoding.UTF8.GetBytes(
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
        $"<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\">{title}</rdf:Description></rdf:RDF></x:xmpmeta>");

    [Theory]
    [InlineData("<dc:title><rdf:Alt><rdf:li>Name</rdf:li></rdf:Alt></dc:title>", true)]
    [InlineData("<dc:title>Name</dc:title>", true)]
    [InlineData("<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">Name</rdf:li></rdf:Alt></dc:title>", false)]
    public void TheMetadataOfAnObjectStatesTheTypesOfItsSchema(string title, bool atFault)
    {
        const string type = "does not have the value type";
        var image = new RawPage.Obj("<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 /Metadata 6 0 R >>", [0]);
        var pdf = Edited("q 10 0 0 10 0 0 cm /Im Do Q", "<< /XObject << /Im 5 0 R >> >>", "", image,
            new RawPage.Obj("<< /Type /Metadata /Subtype /XML >>", Packet(title)));
        Assert.Equal(atFault, Problems(pdf, PdfFormat.PDF_A_2B).Contains(type));

        var (converted, log, _) = Convert(pdf, PdfFormat.PDF_A_2B);
        using (converted)
        {
            Assert.Equal(atFault, log.Contains(type));
            var resources = converted.Reader.ResolveDict(converted.Pages[1].Dict.Get("Resources"))!;
            var drawn = converted.Reader.ResolveStream(converted.Reader.ResolveDict(resources.Get("XObject"))!.Get("Im"))!;
            var packet = Encoding.UTF8.GetString(converted.Reader.DecodeStream(converted.Reader.ResolveStream(drawn.Dict.Get("Metadata"))!));
            Assert.Contains("<rdf:li xml:lang=\"x-default\">Name</rdf:li>", packet);
        }
    }

    [Theory]
    [InlineData(PdfFormat.PDF_A_1B, "1.4")]
    [InlineData(PdfFormat.PDF_A_2B, "1.7")]
    [InlineData(PdfFormat.PDF_A_3B, "1.7")]
    public void APdf20SourceComesDownToTheVersionOfItsPart(PdfFormat format, string version)
    {
        var packet = new RawPage.Obj("<< /Type /Metadata /Subtype /XML >>", Packet("<dc:date>2026-01-02</dc:date><dc:language>en</dc:language>"));
        var pdf = Edited("q Q", "<< >>", "/Version /2.0 /Metadata 5 0 R", packet);
        Assert.Contains("PDF version 2.0 is above", Problems(pdf, format));

        using var document = Document.Open(pdf);
        Assert.True(document.Convert(new PdfFormatConversionOptions(new MemoryStream(), format, ConvertErrorAction.Delete)));
        var saved = document.ToArray();
        Assert.StartsWith("%PDF-" + version, Encoding.ASCII.GetString(saved, 0, 16));
        using var converted = Document.Open(saved);
        Assert.Equal(version, converted.Version);
        var xmp = Encoding.UTF8.GetString(converted.Reader.DecodeStream(converted.Reader.ResolveStream(converted.Reader.Catalog.Get("Metadata"))!));
        Assert.DoesNotContain("xmp:CreationDate", xmp);
        Assert.DoesNotContain("<dc:date>2026", xmp);
        Assert.DoesNotContain("<dc:language>en", xmp);
    }
}
