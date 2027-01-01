using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Images;

/// <summary>
/// A picture its soft mask makes translucent, saved from the document. A format with no
/// transparency (the default save writes JPEG) takes it as it lies on white paper; the colour
/// planes alone hold a pre-blended black under the mask, so dark text saved from them stood
/// on a black ground. A format with transparency takes the colours un-blended from their matte.
/// </summary>
public class MaskedImageSaveTests
{
    private const int Side = 16;
    private const int Opaque = 255;
    private const int Half = 128;

    // Left half: nothing (coverage 0, the planes hold the matte's black). Right half: a dark
    // blue shape at full coverage; its last column at half coverage, pre-blended against black.
    private static readonly (byte r, byte g, byte b) Shape = (20, 40, 120);

    private static (byte[] rgb, byte[] alpha) Planes()
    {
        var rgb = new byte[Side * Side * 3];
        var alpha = new byte[Side * Side];
        for (var y = 0; y < Side; y++)
            for (var x = Side / 2; x < Side; x++)
            {
                var a = x == Side - 1 ? Half : Opaque;
                var i = (y * Side + x) * 3;
                rgb[i] = (byte)(Shape.r * a / Opaque);
                rgb[i + 1] = (byte)(Shape.g * a / Opaque);
                rgb[i + 2] = (byte)(Shape.b * a / Opaque);
                alpha[y * Side + x] = (byte)a;
            }
        return (rgb, alpha);
    }

    private static byte[] Pdf(byte[] imageData, string imageFilter, byte[] alpha, string matte = "/Matte [0 0 0] ")
    {
        var content = Encoding.ASCII.GetBytes($"q {Side} 0 0 {Side} 10 10 cm /Im0 Do Q\n");
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Contents 4 0 R /Resources << /XObject << /Im0 5 0 R >> >> >>"),
            Stream("<< /Length " + content.Length + " >>", content),
            Stream($"<< /Type /XObject /Subtype /Image /Width {Side} /Height {Side} /ColorSpace /DeviceRGB /BitsPerComponent 8 {imageFilter}/SMask 6 0 R /Length {imageData.Length} >>", imageData),
            Stream($"<< /Type /XObject /Subtype /Image /Width {Side} /Height {Side} /ColorSpace /DeviceGray /BitsPerComponent 8 {matte}/Length {alpha.Length} >>", alpha),
        };
        using var ms = new MemoryStream();
        void Write(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        Write("%PDF-1.6\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            Write($"{i + 1} 0 obj\n");
            ms.Write(objects[i], 0, objects[i].Length);
            Write("\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static byte[] Stream(string dict, byte[] data)
    {
        using var ms = new MemoryStream();
        var head = Encoding.ASCII.GetBytes(dict + "\nstream\n");
        var tail = Encoding.ASCII.GetBytes("\nendstream");
        ms.Write(head, 0, head.Length);
        ms.Write(data, 0, data.Length);
        ms.Write(tail, 0, tail.Length);
        return ms.ToArray();
    }

    private static byte[] RawImagePdf()
    {
        var (rgb, alpha) = Planes();
        return Pdf(rgb, "", alpha);
    }

    private static byte[] JpegImagePdf()
    {
        var (rgb, alpha) = Planes();
        var jpeg = Aspose.Pdf.IO.JpegEncoderImpl.Encode(
            (x, y) => (rgb[(y * Side + x) * 3], rgb[(y * Side + x) * 3 + 1], rgb[(y * Side + x) * 3 + 2]), Side, Side, 100);
        return Pdf(jpeg, "/Filter /DCTDecode ", alpha);
    }

    private static (byte r, byte g, byte b) JpegPixel(byte[] jpeg, int x, int y)
    {
        var (pixels, width, _, components) = Aspose.Pdf.IO.Filters.JpegDecoder.Decode(jpeg);
        var i = (y * width + x) * components;
        return components >= 3 ? (pixels[i], pixels[i + 1], pixels[i + 2]) : (pixels[i], pixels[i], pixels[i]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheDefaultSaveShowsAMaskedPictureOnWhite(bool jpegSource)
    {
        using var doc = new Document(new MemoryStream(jpegSource ? JpegImagePdf() : RawImagePdf()));
        using var saved = new MemoryStream();
        doc.Pages[1].Resources.Images[1].Save(saved);

        var bytes = saved.ToArray();
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xD8, bytes[1]);
        var ground = JpegPixel(bytes, 2, Side / 2);
        Assert.True(ground.r > 235 && ground.g > 235 && ground.b > 235, $"the ground under the mask is {ground}, not white");
        var shape = JpegPixel(bytes, Side - 4, Side / 2);
        Assert.True(shape.r < 60 && shape.b > 80, $"the shape is {shape}");
    }

    [Fact]
    public void AJpegNoMaskMakesTranslucentIsSavedAsItsOwnBytes()
    {
        var (rgb, _) = Planes();
        var opaque = new byte[Side * Side];
        for (var i = 0; i < opaque.Length; i++) opaque[i] = Opaque;
        var jpeg = Aspose.Pdf.IO.JpegEncoderImpl.Encode(
            (x, y) => (rgb[(y * Side + x) * 3], rgb[(y * Side + x) * 3 + 1], rgb[(y * Side + x) * 3 + 2]), Side, Side, 100);
        using var doc = new Document(new MemoryStream(Pdf(jpeg, "/Filter /DCTDecode ", opaque)));
        using var saved = new MemoryStream();
        doc.Pages[1].Resources.Images[1].Save(saved);

        Assert.Equal(jpeg, saved.ToArray());
    }

    [Fact]
    public void APngKeepsTheColourOfATranslucentEdge()
    {
        using var doc = new Document(new MemoryStream(RawImagePdf()));
        using var saved = new MemoryStream();
        doc.Pages[1].Resources.Images[1].Save(saved, Aspose.Pdf.Drawing.ImageFormat.Png);

        var (pixels, width, _, hasAlpha) = Aspose.Pdf.Facades.PdfFileMend.DecodePng(saved.ToArray());
        Assert.True(hasAlpha);
        var edge = ((Side / 2) * width + Side - 1) * 4;
        Assert.Equal(Half, pixels[edge + 3]);
        // The half-covered column is the shape's own blue, not that blue halved toward the matte.
        Assert.InRange(pixels[edge], Shape.r - 3, Shape.r + 3);
        Assert.InRange(pixels[edge + 2], Shape.b - 3, Shape.b + 3);
        Assert.Equal(0, pixels[(Side / 2) * width * 4 + 3]);
    }

    [Fact]
    public void AJpegUnderASoftMaskOfNoMatteIsSavedAsItsOwnBytes()
    {
        // Its samples are the picture's own colours: the default save writes them as they are,
        // the file's own density with them; the transparency is a PNG's to carry.
        var (rgb, alpha) = Planes();
        var jpeg = Aspose.Pdf.IO.JpegEncoderImpl.Encode(
            (x, y) => (rgb[(y * Side + x) * 3], rgb[(y * Side + x) * 3 + 1], rgb[(y * Side + x) * 3 + 2]), Side, Side, 100);
        using var doc = new Document(new MemoryStream(Pdf(jpeg, "/Filter /DCTDecode ", alpha, matte: "")));
        using var saved = new MemoryStream();
        doc.Pages[1].Resources.Images[1].Save(saved);

        Assert.Equal(jpeg, saved.ToArray());
    }
}
