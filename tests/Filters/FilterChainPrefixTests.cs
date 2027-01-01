using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO.Filters;
using Xunit;

namespace Aspose.Pdf.Tests.Filters;

/// <summary>The start of a stream is decoded through a chain of filters without the rest of it: a payload deflated
/// twice was inflated whole to read its first bytes, so listing the attachments of a small file could take
/// gigabytes.</summary>
public class FilterChainPrefixTests
{
    private const int PrefixLength = 4096;

    private static byte[] Deflate(byte[] data)
    {
        using var deflated = new MemoryStream();
        using (var zlib = new System.IO.Compression.DeflateStream(deflated, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(data, 0, data.Length);
        // a zlib header before the deflate data; readers do without its checksum
        return [0x78, 0x9C, .. deflated.ToArray()];
    }

    private static PdfDictionary Filtered(params string[] names)
    {
        var dict = new PdfDictionary();
        dict.Set("Filter", new PdfArray(names.Select(name => (PdfObject)new PdfName(name)).ToList()));
        return dict;
    }

    private static byte[] Hex(byte[] data) =>
        Encoding.ASCII.GetBytes(string.Concat(data.Select(b => b.ToString("X2"))) + ">");

    private static byte[] Text(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < length; i++) data[i] = (byte)(i * 7919 >> 5);
        return data;
    }

    [Theory]
    [InlineData(100)]
    [InlineData(PrefixLength)]
    [InlineData(300_000)]
    public void TheStartOfAChainIsTheStartOfWhatItDecodesTo(int length)
    {
        var data = Text(length);
        foreach (var (dict, encoded) in new[]
        {
            (Filtered("FlateDecode"), Deflate(data)),
            (Filtered("FlateDecode", "FlateDecode"), Deflate(Deflate(data))),
            (Filtered("ASCIIHexDecode", "FlateDecode"), Hex(Deflate(data))),
            (Filtered("FlateDecode", "ASCIIHexDecode"), Deflate(Hex(data))),
            (Filtered(), data),
        })
            Assert.Equal(data.Take(PrefixLength).ToArray(), StreamFilter.DecodePrefix(encoded, dict, PrefixLength));
    }

#if NET8_0_OR_GREATER
    [Fact]
    public void TheStartOfAChainDoesNotTakeTheWholeOfIt()
    {
        const int size = 64 << 20;
        var encoded = Deflate(Deflate(new byte[size]));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var start = StreamFilter.DecodePrefix(encoded, Filtered("FlateDecode", "FlateDecode"), PrefixLength);
        Assert.Equal(PrefixLength, start.Length);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, size / 16);
    }
#endif
}
