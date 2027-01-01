using Aspose.Pdf.IO;
using Xunit;

namespace Aspose.Pdf.Tests.Drawing;

/// <summary>A Windows metafile that is one bitmap in a wrapper is read as that bitmap on every system; a metafile
/// that draws is declined.</summary>
public class WmfBitmapReaderTests
{
    private const ushort Rectangle = 0x041B;

    private static void Word(List<byte> to, int value)
    {
        to.Add((byte)value);
        to.Add((byte)(value >> 8));
    }

    private static void Record(List<byte> to, ushort kind, params int[] words)
    {
        var size = 3 + words.Length;
        Word(to, size);
        Word(to, size >> 16);
        Word(to, kind);
        foreach (var word in words) Word(to, word);
    }

    /// <summary>A placeable metafile of a 2 x 2 frame holding a 2 x 2 bitmap: red and green above blue and white.</summary>
    private static byte[] Metafile(bool withShape = false, int shownWidth = 2)
    {
        var file = new List<byte>();
        foreach (var word in new[] { 0xCDD7, 0x9AC6, 0, 0, 0, 2, 2, 96, 0, 0, 0 }) Word(file, word);
        foreach (var word in new[] { 1, 9, 0x0300, 0, 0, 0, 0, 0, 0 }) Word(file, word);
        Record(file, 0x0103, 8);
        Record(file, 0x020B, 0, 0);
        Record(file, 0x020C, 2, 2);
        if (withShape) Record(file, Rectangle, 1, 1, 0, 0);

        var bitmap = new List<int> { 40, 0, 2, 0, 2, 0, 1, 24, 0, 0, 16, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        // Rows bottom-up, each padded to four bytes: blue, white; then red, green.
        byte[] rows = { 255, 0, 0, 255, 255, 255, 0, 0, 0, 0, 255, 0, 255, 0, 0, 0 };
        for (var i = 0; i < rows.Length; i += 2) bitmap.Add(rows[i] | rows[i + 1] << 8);
        var words = new List<int> { 0x0020, 0x00CC, 0, 2, shownWidth, 0, 0, 2, 2, 0, 0 };
        words.AddRange(bitmap);
        Record(file, 0x0F43, words.ToArray());
        Record(file, 0x0000);
        return file.ToArray();
    }

    [Fact]
    public void AMetafileOfOneBitmapIsReadAsThatBitmap()
    {
        var bmp = WmfBitmapReader.TryReadAsBmp(Metafile());
        Assert.NotNull(bmp);
        var (rgb, width, height) = ImageStamp.DecodeBmp(bmp!);
        Assert.Equal((2, 2), (width, height));
        Assert.Equal(new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 }, rgb);
    }

    [Fact]
    public void AMetafileThatDrawsIsDeclined() => Assert.Null(WmfBitmapReader.TryReadAsBmp(Metafile(withShape: true)));

    [Fact]
    public void ABitmapShownInPartIsDeclined() => Assert.Null(WmfBitmapReader.TryReadAsBmp(Metafile(shownWidth: 1)));

    [Fact]
    public void BytesThatAreNoMetafileAreDeclined() => Assert.Null(WmfBitmapReader.TryReadAsBmp(new byte[64]));

    [Fact]
    public void TheBitmapGoesOntoAPageAsAPicture()
    {
        var saved = new MemoryStream();
        using (var document = new Document())
        {
            var page = document.Pages.Add();
            page.Paragraphs.Add(new Image { ImageStream = new MemoryStream(Metafile()) });
            document.Save(saved);
        }

        using var reopened = new Document(new MemoryStream(saved.ToArray()));
        Assert.Single(reopened.Pages[1].Resources.Images);
    }
}
