using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;
using Aspose.Pdf.IO;
using Aspose.Pdf.IO.Filters;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A conversion to PDF/X-1a or PDF/X-3 restates what a document says in RGB in the
/// process inks a press prints with.</summary>
public class PrintStandardInkTests
{
    private const string Content =
        "1 0 0 rg 0 0 50 50 re f 0 0 1 RG 5 w 60 60 m 90 90 l S /CS0 cs 0 1 0 sc 100 0 50 50 re f 0.5 g 0 100 20 20 re f " +
        "0 0 0 rg 0 120 20 20 re f q 40 0 0 40 150 150 cm /Im1 Do Q q 40 0 0 40 100 150 cm /Im2 Do Q /Sh1 sh " +
        "q 10 0 0 10 60 0 cm BI /W 1 /H 1 /BPC 8 /CS /RGB ID ÿ\u0000\u0000 EI Q";

    private static readonly string[] Objects =
    [
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R /Resources << " +
            "/XObject << /Im1 5 0 R /Im2 6 0 R >> /ColorSpace << /CS0 [/CalRGB << /WhitePoint [0.95 1 1.09] >>] >> " +
            "/Shading << /Sh1 7 0 R >> >> >>",
        Stream("", Content),
        Stream("/Type /XObject /Subtype /Image /Width 2 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceRGB", "ÿ\u0000\u0000\u0000\u0000ÿ"),
        Stream("/Type /XObject /Subtype /Image /Width 2 /Height 1 /BitsPerComponent 8 /ColorSpace [/Indexed /DeviceRGB 1 <ff000000ff00>]", "\u0000\u0001"),
        "<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 200 0] /Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >>",
    ];

    private static string Stream(string entries, string data) => $"<< {entries} /Length {data.Length} >>\nstream\n{data}\nendstream";

    private static byte[] Pdf(IReadOnlyList<string> objects)
    {
        var latin1 = Encoding.GetEncoding("ISO-8859-1");
        var body = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(body.Length);
            body.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = body.Length;
        body.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) body.Append(offset.ToString("D10")).Append(" 00000 n \n");
        body.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return latin1.GetBytes(body.ToString());
    }

    private static Document Converted(PdfFormat format, IReadOnlyList<string>? objects = null)
    {
        using var source = new Document(new MemoryStream(Pdf(objects ?? Objects)));
        Assert.True(source.Convert(new MemoryStream(), format, ConvertErrorAction.Delete));
        var saved = new MemoryStream();
        source.Save(saved);
        return new Document(new MemoryStream(saved.ToArray()));
    }

    private static string ContentOf(Document document) =>
        Encoding.GetEncoding("ISO-8859-1").GetString(document.Pages[1].GetContentStreamBytes()!);

    private static PdfDictionary ResourcesOf(Document document) => document.Reader.ResolveDict(document.Pages[1].Dict.Get("Resources"))!;

    private static PdfStream ImageOf(Document document, string name) =>
        document.Reader.ResolveStream(document.Reader.ResolveDict(ResourcesOf(document).Get("XObject"))!.Get(name))!;

    [Theory]
    [InlineData(PdfFormat.PDF_X_1A)]
    [InlineData(PdfFormat.PDF_X_3)]
    public void ContentSetsItsColoursInInks(PdfFormat format)
    {
        using var document = Converted(format);
        var content = ContentOf(document);
        Assert.DoesNotMatch(new Regex(@"(?<![A-Za-z])(rg|RG)(?![A-Za-z])"), content);
        Assert.Equal(2, Regex.Matches(content, @"(?<![A-Za-z])k(?![A-Za-z])").Count);
        Assert.Single(Regex.Matches(content, @"(?<![A-Za-z])K(?![A-Za-z])"));
        Assert.Contains("/DeviceCMYK cs", content);
        Assert.DoesNotContain("/CS0", content);
        Assert.Contains("0.5 g", content);
    }

    [Fact]
    public void BlackStaysTheBlackInkAlone() =>
        Assert.Contains("0 0 0 1 k", ContentOf(Converted(PdfFormat.PDF_X_1A)));

    [Fact]
    public void ARedFillIsMagentaAndYellow()
    {
        var first = Regex.Match(ContentOf(Converted(PdfFormat.PDF_X_1A)), @"^([\d.]+) ([\d.]+) ([\d.]+) ([\d.]+) k");
        Assert.True(first.Success);
        double Ink(int i) => double.Parse(first.Groups[i].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(Ink(1), 0, 0.15);
        Assert.InRange(Ink(2), 0.8, 1);
        Assert.InRange(Ink(3), 0.8, 1);
        Assert.InRange(Ink(4), 0, 0.15);
    }

    [Fact]
    public void AnImageOfRgbSamplesCarriesInkSamples()
    {
        using var document = Converted(PdfFormat.PDF_X_1A);
        var image = ImageOf(document, "Im1");
        Assert.Equal("DeviceCMYK", image.Dict.GetName("ColorSpace"));
        var inks = document.Reader.DecodeStream(image);
        Assert.Equal(8, inks.Length);
        // red: magenta and yellow, no cyan; blue: cyan and magenta, no yellow
        Assert.True(inks[0] < 40 && inks[1] > 200 && inks[2] > 200, string.Join(",", inks));
        Assert.True(inks[4] > 200 && inks[5] > 180 && inks[6] < 40, string.Join(",", inks));
    }

    [Fact]
    public void APaletteImageKeepsItsIndicesAndGetsAnInkPalette()
    {
        using var document = Converted(PdfFormat.PDF_X_1A);
        var image = ImageOf(document, "Im2");
        var space = Assert.IsType<PdfArray>(document.Reader.Resolve(image.Dict.Get("ColorSpace")));
        Assert.Equal("DeviceCMYK", ((PdfName)document.Reader.Resolve(space[1])!).Value);
        Assert.Equal(8, ((PdfString)document.Reader.Resolve(space[3])!).Value.Length);
        Assert.Equal(new byte[] { 0, 1 }, document.Reader.DecodeStream(image));
    }

    [Fact]
    public void AShadingRunsBetweenInks()
    {
        using var document = Converted(PdfFormat.PDF_X_1A);
        var shading = document.Reader.ResolveDict(document.Reader.ResolveDict(ResourcesOf(document).Get("Shading"))!.Get("Sh1"))!;
        Assert.Equal("DeviceCMYK", shading.GetName("ColorSpace"));
        var function = Aspose.Pdf.Functions.PdfFunction.Parse(shading.Get("Function"), document.Reader)!;
        var start = function.Evaluate([0]);
        var end = function.Evaluate([1]);
        Assert.Equal(4, start.Length);
        Assert.True(start[0] < 0.15 && start[1] > 0.8 && start[2] > 0.8, string.Join(",", start));
        Assert.True(end[0] > 0.8 && end[2] < 0.15, string.Join(",", end));
    }

    [Fact]
    public void AnInlineImageCarriesInkSamples()
    {
        var content = ContentOf(Converted(PdfFormat.PDF_X_1A));
        Assert.Contains("/CS /CMYK", content);
        Assert.DoesNotContain("/CS /RGB", content);
    }

    [Fact]
    public void AJpegStaysAJpegOfFourInks()
    {
        const int Side = 16;
        var rgba = new byte[Side * Side * 4];
        for (var i = 0; i < rgba.Length; i += 4) { rgba[i] = 230; rgba[i + 1] = 30; rgba[i + 2] = 40; rgba[i + 3] = 255; }
        var jpeg = Encoding.GetEncoding("ISO-8859-1").GetString(JpegEncoderImpl.Encode(rgba, Side, Side, 90));
        var objects = Objects.ToArray();
        objects[4] = Stream($"/Type /XObject /Subtype /Image /Width {Side} /Height {Side} /BitsPerComponent 8 /ColorSpace /DeviceRGB /Filter /DCTDecode", jpeg);
        using var document = Converted(PdfFormat.PDF_X_1A, objects);
        var image = ImageOf(document, "Im1");
        Assert.Equal("DCTDecode", image.Dict.GetName("Filter"));
        Assert.Equal("DeviceCMYK", image.Dict.GetName("ColorSpace"));
        var (inks, width, height, components) = JpegDecoder.Decode(document.Reader.DecodeStream(image), keepCmyk: true);
        Assert.Equal((Side, Side, 4), (width, height, components));
        // The red of the picture: magenta and yellow - not turned round into cyan and black.
        Assert.True(inks[0] < 50 && inks[1] > 190 && inks[2] > 190 && inks[3] < 50, $"{inks[0]},{inks[1]},{inks[2]},{inks[3]}");
    }

    [Fact]
    public void TheFileSaysWhatAPrintFileSaysOfItself()
    {
        using var document = Converted(PdfFormat.PDF_X_1A);
        Assert.Equal("PDF/X-1a:2003", document.Info.GetCustom("GTS_PDFXVersion"));
        Assert.Equal("False", document.Info.Trapped);
        Assert.False(string.IsNullOrEmpty(document.Info.Title));
        Assert.True(document.Pages[1].Dict.ContainsKey("TrimBox"));
    }

    [Fact]
    public void TheConvertedFileValidatesAndTheSourceDoesNot()
    {
        using var converted = Converted(PdfFormat.PDF_X_1A);
        var log = new MemoryStream();
        Assert.True(converted.Validate(log, PdfFormat.PDF_X_1A), Encoding.UTF8.GetString(log.ToArray()));

        using var source = new Document(new MemoryStream(Pdf(Objects)));
        log = new MemoryStream();
        Assert.False(source.Validate(log, PdfFormat.PDF_X_1A));
        var problems = Encoding.UTF8.GetString(log.ToArray());
        Assert.Contains("RGB", problems);
        Assert.Contains("TrimBox", problems);
    }

    [Fact]
    public void APressProfileGivesTheInksItStates()
    {
        // A profile whose perceptual table has two grid points per axis and prints lightness
        // alone: no ink at L* 100, full black at L* 0.
        var profile = TwoPointLightnessProfile();
        var inks = ProcessInks.FromProfile(profile);
        Assert.NotNull(inks);
        var paper = new byte[4];
        var night = new byte[4];
        inks!.Convert(255, 255, 255, paper, 0);
        inks.Convert(0, 0, 0, night, 0);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, paper);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, night);
        Assert.Null(ProcessInks.FromProfile(new byte[200]));
    }

    private static byte[] TwoPointLightnessProfile()
    {
        const int Header = 128, TagTable = 4 + 12, Lut = 48 + 3 * 256 + 8 * 4 + 4 * 256;
        var p = new byte[Header + TagTable + Lut];
        Encoding.ASCII.GetBytes("CMYK").CopyTo(p, 16);
        Encoding.ASCII.GetBytes("Lab ").CopyTo(p, 20);
        p[Header + 3] = 1;                                          // one tag
        Encoding.ASCII.GetBytes("B2A0").CopyTo(p, Header + 4);
        var at = Header + TagTable;
        p[Header + 11] = (byte)at; p[Header + 10] = (byte)(at >> 8);  // its offset
        Encoding.ASCII.GetBytes("mft1").CopyTo(p, at);
        p[at + 8] = 3; p[at + 9] = 4; p[at + 10] = 2;               // three inputs, four outputs, two grid points
        var pos = at + 48;
        for (var channel = 0; channel < 3; channel++)
            for (var i = 0; i < 256; i++) p[pos++] = (byte)i;       // input curves: identity
        for (var node = 0; node < 8; node++)
        {
            pos += 3;                                               // no cyan, magenta, yellow
            p[pos++] = (byte)(node < 4 ? 255 : 0);                  // black at the dark end of L*
        }
        for (var channel = 0; channel < 4; channel++)
            for (var i = 0; i < 256; i++) p[pos++] = (byte)i;       // output curves: identity
        return p;
    }
}
