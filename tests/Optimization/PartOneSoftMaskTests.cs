using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Core;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>A PDF/A-1 conversion settles the soft masks of every image a page can draw, the ones inside a tiling
/// pattern's cell included (ISO 19005-1 6.4), where it settled only the images a page names itself and reported
/// success over a soft-masked logo a pattern paints. A conversion that strips what part 1 cannot keep cuts partial
/// alpha into a hard mask; one that does not keeps the soft mask and reports it; a pattern no page paints goes.</summary>
public class PartOneSoftMaskTests
{
    private const int Side = 4;

    /// <summary>Two pages sharing one pattern dictionary, each with resources of its own; page
    /// <paramref name="paintingPage"/> fills with the pattern, whose cell draws a 4x4 image under a soft mask of
    /// <paramref name="alpha"/> samples. <paramref name="paintingPage"/> 0: no page paints it.</summary>
    private static Document Build(byte[] alpha, int paintingPage, string maskEntries = "", bool drawnByPage = false,
        string space = "/DeviceRGB")
    {
        // Drawn by the page: the image straight over a blue ground filling the page.
        string Page(int number) => number != paintingPage ? "0 0 1 rg 0 0 10 10 re f"
            : drawnByPage ? "0 0 1 rg 0 0 200 200 re f q 200 0 0 200 0 0 cm /Im1 Do Q" : "/Pattern cs /P1 scn 0 0 100 100 re f";
        var resources = drawnByPage ? "<< /Pattern 7 0 R /XObject << /Im1 9 0 R >> >>" : "<< /Pattern 7 0 R >>";
        string Stream(string dict, string data) => $"<< {dict} /Length {data.Length} >>\nstream\n{data}\nendstream";
        var image = new string('\x80', Side * Side * 3);
        var mask = Compat.Latin1.GetString(alpha);
        const string cell = "q 4 0 0 4 0 0 cm /Im1 Do Q";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R /Resources {resources} >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 6 0 R /Resources {resources} >>",
            Stream("", Page(1)),
            Stream("", Page(2)),
            "<< /P1 8 0 R >>",
            Stream("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 4 4] /XStep 4 /YStep 4 /Resources << /XObject << /Im1 9 0 R >> >>", cell),
            Stream($"/Type /XObject /Subtype /Image /Width {Side} /Height {Side} /ColorSpace {space} /BitsPerComponent 8 /SMask 10 0 R", image),
            Stream($"/Type /XObject /Subtype /Image /Width {Side} /Height {Side} /ColorSpace /DeviceGray /BitsPerComponent 8 {maskEntries}", mask),
        };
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
        body.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xref).Append("\n%%EOF\n");
        return new Document(new MemoryStream(Compat.Latin1.GetBytes(body.ToString())));
    }

    // A disc of opaque samples whose edge is half transparent, in a clear corner.
    private static readonly byte[] SoftEdge = [0, 90, 200, 255, 90, 255, 255, 255, 200, 255, 255, 255, 255, 255, 255, 255];

    private static (Document Converted, string Log, bool Verdict) Convert(Document document, ConvertErrorAction action,
        ConvertSoftMaskAction softMasks = ConvertSoftMaskAction.Default)
    {
        using var log = new MemoryStream();
        var verdict = document.Convert(new PdfFormatConversionOptions(log, PdfFormat.PDF_A_1B, action) { ConvertSoftMaskAction = softMasks });
        var saved = new MemoryStream();
        document.Save(saved);
        return (new Document(new MemoryStream(saved.ToArray())), Encoding.UTF8.GetString(log.ToArray()), verdict);
    }

    /// <summary>The image the pattern's cell draws, or null when no page's pattern dictionary holds the pattern.</summary>
    private static PdfDictionary? CellImage(Document document)
    {
        var reader = document.Reader;
        var resources = reader.ResolveDict(document.Pages[1].Dict.Get("Resources"))!;
        if (reader.ResolveDict(resources.Get("Pattern")) is not { } patterns || patterns.Get("P1") is null) return null;
        var cell = reader.ResolveStream(patterns.Get("P1"))!;
        var xobjects = reader.ResolveDict(reader.ResolveDict(cell.Dict.Get("Resources"))!.Get("XObject"))!;
        return reader.ResolveStream(xobjects.Get("Im1"))!.Dict;
    }

    [Fact]
    public void AStrippingConversionDrawsTheSoftEdgeOfAnImageAPatternPaintsOverWhite()
    {
        using var source = Build(SoftEdge, paintingPage: 2);
        var (converted, log, verdict) = Convert(source, ConvertErrorAction.Delete);
        using (converted)
        {
            var reader = converted.Reader;
            var image = CellImage(converted)!;
            Assert.Null(image.Get("SMask"));
            var stencil = reader.ResolveStream(image.Get("Mask"))!;
            // A set bit masks the sample out: the clear corner alone.
            Assert.Equal([0b1000, 0, 0, 0], reader.DecodeStream(stencil).Select(b => b >> 4));
            // The grey of 128 over white by each sample's alpha (0, 90, 200, 255) along the first row.
            var cell = reader.ResolveDict(reader.ResolveDict(converted.Pages[1].Dict.Get("Resources"))!.Get("Pattern"))!;
            var cellStream = reader.ResolveStream(cell.Get("P1"))!;
            var xobjects = reader.ResolveDict(reader.ResolveDict(cellStream.Dict.Get("Resources"))!.Get("XObject"))!;
            var samples = reader.DecodeStream(reader.ResolveStream(xobjects.Get("Im1"))!);
            Assert.Equal([128, 210, 155, 128], Enumerable.Range(0, Side).Select(x => (int)samples[x * 3]));
        }
        Assert.True(verdict, log);
    }

    [Fact]
    public void AnInvertedAllOrNothingSoftMaskIsRestatedWithoutLoss()
    {
        var hard = SoftEdge.Select(a => a < 128 ? (byte)0 : (byte)255).ToArray();
        using var source = Build(hard, paintingPage: 2, "/Decode [1 0]");
        var (converted, log, verdict) = Convert(source, ConvertErrorAction.None);
        using (converted)
        {
            var image = CellImage(converted)!;
            Assert.Null(image.Get("SMask"));
            var stencil = converted.Reader.ResolveStream(image.Get("Mask"))!;
            // Read the other way, a full sample is clear: those are the ones masked out.
            Assert.Equal([0b0011, 0b0111, 0b1111, 0b1111], converted.Reader.DecodeStream(stencil).Select(b => b >> 4));
        }
        Assert.True(verdict, log);
    }

    [Fact]
    public void AStrippingConversionGivesAnImageAPageDrawsTheColoursOfThePageBeneathIt()
    {
        using var source = Build(SoftEdge, paintingPage: 1, drawnByPage: true);
        var (converted, log, verdict) = Convert(source, ConvertErrorAction.Delete);
        using (converted)
        {
            var reader = converted.Reader;
            var xobjects = reader.ResolveDict(reader.ResolveDict(converted.Pages[1].Dict.Get("Resources"))!.Get("XObject"))!;
            var image = reader.ResolveStream(xobjects.Get("Im1"))!;
            Assert.Null(image.Dict.Get("SMask"));
            var samples = reader.DecodeStream(image);
            // The clear corner is the blue ground; the sample of alpha 90 is the grey over blue, not over white.
            Assert.True(samples[0] < 40 && samples[2] > 215, $"corner {samples[0]} {samples[1]} {samples[2]}");
            Assert.True(samples[3] < 100 && samples[5] > 150, $"edge {samples[3]} {samples[4]} {samples[5]}");
        }
        Assert.True(verdict, log);
    }

    /// <summary>A line drawn as an image one sample wide keeps its ink wherever it falls between the page's
    /// pixels.</summary>
    [Theory]
    [InlineData(440.949, 1, 60)]
    [InlineData(469.955, 1, 60)]
    [InlineData(270.911, 1, 60)]
    [InlineData(241.645, 60, 1)]
    public void AStrippingConversionKeepsALineDrawnAsAnImageOneSampleWide(double at, int width, int height)
    {
        var samples = DrawnSamples(width, height, 204,
            System.FormattableString.Invariant($"q {width} 0 0 {height} {at} 241.645 cm /Im1 Do Q"));
        // Black at an alpha of 204 over white is a grey of 51.
        Assert.All(samples, sample => Assert.InRange(sample, 48, 54));
    }

    /// <summary>What is drawn over an image after it stays out of its samples: it is drawn again over them.</summary>
    [Fact]
    public void AStrippingConversionLeavesWhatIsDrawnOverAnImageOutOfIt()
    {
        var samples = DrawnSamples(4, 4, 51, "0 1 0 rg 0 0 400 400 re f q 200 0 0 200 100 100 cm /Im1 Do Q 1 0 0 rg 100 100 200 200 re f");
        // Black at an alpha of 51 over the green ground drawn before it: no red.
        for (var at = 0; at < samples.Length; at += 3)
        {
            Assert.InRange(samples[at], 0, 3);
            Assert.InRange(samples[at + 1], 201, 207);
        }
    }

    /// <summary>A caller that asks for stencil masks gets one, whatever the conversion strips: the samples of an alpha
    /// under 30 of 255 masked out, the others drawn over white by their alpha - not redrawn from the page, whose
    /// ground here is blue.</summary>
    [Theory]
    [InlineData(ConvertErrorAction.Delete)]
    [InlineData(ConvertErrorAction.None)]
    public void AConversionAskedForStencilMasksGivesEachSoftMaskedImageOne(ConvertErrorAction action)
    {
        byte[] alpha = [0, 29, 30, 90, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255];
        using var source = Build(alpha, paintingPage: 2, drawnByPage: true);
        var (converted, log, verdict) = Convert(source, action, ConvertSoftMaskAction.ConvertToStencilMask);
        Assert.True(verdict, log);
        using (converted)
        {
            var reader = converted.Reader;
            var drawn = reader.ResolveStream(reader.ResolveDict(
                reader.ResolveDict(converted.Pages[2].Dict.Get("Resources"))!.Get("XObject"))!.Get("Im1"))!;
            Assert.Null(drawn.Dict.Get("SMask"));
            // The first two of the sixteen samples are masked out.
            Assert.Equal(new byte[] { 0xC0, 0, 0, 0 }, reader.DecodeStream(reader.ResolveStream(drawn.Dict.Get("Mask"))!));
            var samples = reader.DecodeStream(drawn);
            // The grey of 128 at an alpha of 90 over white is 210, in every channel; at full alpha it is itself.
            Assert.Equal(new byte[] { 210, 210, 210 }, samples.Skip(3 * 3).Take(3));
            Assert.Equal(new byte[] { 128, 128, 128 }, samples.Skip(4 * 3).Take(3));
        }
    }

    /// <summary>An image drawn over the page keeps the calibrated space its colours are in.</summary>
    [Fact]
    public void AStrippingConversionKeepsTheCalibratedSpaceOfAnImage()
    {
        using var source = Build(SoftEdge, paintingPage: 2, drawnByPage: true,
            space: "[/CalRGB << /WhitePoint [0.9505 1 1.089] /Gamma [1.8 1.8 1.8] >>]");
        var (converted, log, verdict) = Convert(source, ConvertErrorAction.Delete);
        Assert.True(verdict, log);
        using (converted)
        {
            var reader = converted.Reader;
            var drawn = reader.ResolveStream(reader.ResolveDict(
                reader.ResolveDict(converted.Pages[2].Dict.Get("Resources"))!.Get("XObject"))!.Get("Im1"))!;
            Assert.Null(drawn.Dict.Get("SMask"));
            Assert.Equal("CalRGB", (Assert.IsType<PdfArray>(reader.Resolve(drawn.Dict.Get("ColorSpace")))[0] as PdfName)?.Value);
        }
    }

    /// <summary>A clear sample is masked out, not painted with what lies beneath it: one image drawn in two places
    /// shows the ground of each.</summary>
    [Fact]
    public void AStrippingConversionKeepsTheClearSamplesOfAnImageClear()
    {
        using var source = Build(SoftEdge, paintingPage: 2, drawnByPage: true);
        var (converted, log, verdict) = Convert(source, ConvertErrorAction.Delete);
        Assert.True(verdict, log);
        using (converted)
        {
            var reader = converted.Reader;
            var drawn = reader.ResolveStream(reader.ResolveDict(
                reader.ResolveDict(converted.Pages[2].Dict.Get("Resources"))!.Get("XObject"))!.Get("Im1"))!;
            var stencil = reader.ResolveStream(drawn.Dict.Get("Mask"));
            Assert.NotNull(stencil);
            // The first of the sixteen samples alone is clear.
            Assert.Equal(new byte[] { 0x80, 0, 0, 0 }, reader.DecodeStream(stencil!));
        }
    }

    /// <summary>The samples a stripping conversion leaves of a black image under a soft mask of one alpha, on a page
    /// of a landscape sheet drawing <paramref name="content"/>.</summary>
    private static byte[] DrawnSamples(int width, int height, byte alpha, string content)
    {
        using var document = new Document();
        var page = document.Pages.Add();
        page.SetPageSize(841.89, 595.28);
        var mask = new PdfDictionary();
        var image = new PdfDictionary();
        foreach (var (dict, space) in new[] { (mask, "DeviceGray"), (image, "DeviceRGB") })
        {
            dict.Set("Type", new PdfName("XObject"));
            dict.Set("Subtype", new PdfName("Image"));
            dict.Set("Width", new PdfInteger(width));
            dict.Set("Height", new PdfInteger(height));
            dict.Set("ColorSpace", new PdfName(space));
            dict.Set("BitsPerComponent", new PdfInteger(8));
        }
        image.Set("SMask", new PdfStream(mask, Enumerable.Repeat(alpha, width * height).ToArray()));
        var xobjects = new PdfDictionary();
        xobjects.Set("Im1", new PdfStream(image, new byte[width * height * 3]));
        var resources = new PdfDictionary();
        resources.Set("XObject", xobjects);
        page.Dict.Set("Resources", resources);
        page.Dict.Set("Contents", new PdfStream(new PdfDictionary(), Encoding.ASCII.GetBytes(content)));
        var source = new MemoryStream();
        document.Save(source);

        var (converted, log, verdict) = Convert(new Document(new MemoryStream(source.ToArray())), ConvertErrorAction.Delete);
        Assert.True(verdict, log);
        using (converted)
        {
            var reader = converted.Reader;
            var drawn = reader.ResolveStream(reader.ResolveDict(
                reader.ResolveDict(converted.Pages[1].Dict.Get("Resources"))!.Get("XObject"))!.Get("Im1"))!;
            Assert.Null(drawn.Dict.Get("SMask"));
            return reader.DecodeStream(drawn);
        }
    }

    [Fact]
    public void AStrippingConversionReadsAJpegCodedSoftMask()
    {
        // A uniform half alpha, coded as a grey JPEG: its samples are read, not its coded bytes.
        var jpeg = Aspose.Pdf.IO.JpegEncoderImpl.EncodeGray(Enumerable.Repeat((byte)128, Side * Side).ToArray(), Side, Side, 100);
        using var source = Build(jpeg, paintingPage: 2, "/Filter /DCTDecode");
        var (converted, log, verdict) = Convert(source, ConvertErrorAction.Delete);
        using (converted)
        {
            var image = CellImage(converted)!;
            Assert.Null(image.Get("SMask"));
            Assert.Null(image.Get("Mask"));
        }
        Assert.True(verdict, log);
    }

    [Fact]
    public void AConversionThatKeepsWhatItCannotRepairReportsTheSoftMask()
    {
        using var source = Build(SoftEdge, paintingPage: 2);
        var (converted, log, verdict) = Convert(source, ConvertErrorAction.None);
        using (converted)
            Assert.NotNull(CellImage(converted)!.Get("SMask"));
        Assert.False(verdict);
        Assert.Contains("Convertable=\"False\">An XObject dictionary shall not contain the SMask key", log);
    }

    [Fact]
    public void APatternNoPagePaintsGoesWithItsSoftMask()
    {
        using var source = Build(SoftEdge, paintingPage: 0);
        var (converted, log, verdict) = Convert(source, ConvertErrorAction.None);
        using (converted)
            Assert.Null(CellImage(converted));
        Assert.True(verdict, log);
    }

    [Fact]
    public void AnAllOrNothingSoftMaskIsRestatedWithoutLoss()
    {
        var hard = SoftEdge.Select(a => a < 128 ? (byte)0 : (byte)255).ToArray();
        using var source = Build(hard, paintingPage: 1);
        var (converted, log, verdict) = Convert(source, ConvertErrorAction.None);
        using (converted)
        {
            var image = CellImage(converted)!;
            Assert.Null(image.Get("SMask"));
            Assert.NotNull(image.Get("Mask"));
        }
        Assert.True(verdict, log);
    }
}
