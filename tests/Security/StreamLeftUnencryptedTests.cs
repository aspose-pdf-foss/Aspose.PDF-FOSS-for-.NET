using System;
using System.Text;
using Aspose.Pdf.Facades;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Security;

/// <summary>An encrypted file one of whose deflated streams its producer left out of the encryption: the stream is
/// read as stored, where its bytes were decrypted all the same and inflated to nothing - a report whose fonts kept
/// their character maps so gave its header out as control codes. A stream that is encrypted is read as before.</summary>
public class StreamLeftUnencryptedTests
{
    private const string Content = "BT /F1 12 Tf 72 720 Td (Left out of the encryption) Tj ET";

    /// <summary>The file encrypted, and the stored bytes and the plain bytes of its page's content stream.</summary>
    private static (byte[] File, byte[] Stored, byte[] Plain) Encrypted(CryptoAlgorithm algorithm)
    {
        using var source = Document.Open(PdfBuilder.BuildWithFlateStream(Encoding.ASCII.GetBytes(Content)));
        source.Encrypt("", "owner", algorithm: algorithm);
        var file = source.ToArray();
        using var reopened = Document.Open(file, "");
        var stream = reopened.Reader.ResolveStream(reopened.Pages[1].Dict.Get("Contents"))!;
        return (file, (byte[])stream.RawData.Clone(), reopened.Reader.PlaintextRawData(stream));
    }

    private static string PageContent(byte[] file)
    {
        using var document = Document.Open(file, "");
        return Encoding.ASCII.GetString(document.Pages[1].GetContentStreamBytes()!);
    }

    [Theory]
    [InlineData(CryptoAlgorithm.RC4x128)]
    [InlineData(CryptoAlgorithm.RC4x40)]
    public void ADeflatedStreamStoredUnencryptedIsReadAsStored(CryptoAlgorithm algorithm)
    {
        var (file, stored, plain) = Encrypted(algorithm);
        Assert.Equal(stored.Length, plain.Length);
        Assert.NotEqual(stored, plain);
        var at = file.AsSpan().IndexOf(stored);
        Assert.True(at > 0);
        plain.CopyTo(file, at); // the producer's slip: the stream's own bytes, never encrypted

        Assert.Contains("Left out of the encryption", PageContent(file));
    }

    private static Aspose.Pdf.Core.PdfDictionary Deflated()
    {
        var dict = new Aspose.Pdf.Core.PdfDictionary();
        dict.Set("Filter", new Aspose.Pdf.Core.PdfName("FlateDecode"));
        return dict;
    }

    /// <summary>Noise that opens like a zlib stream: the header of one, then bytes no inflater accepts.</summary>
    private static byte[] NoiseWithAZlibHeader()
    {
        var noise = new byte[64];
        for (var i = 0; i < noise.Length; i++) noise[i] = (byte)(i * 37 + 11);
        noise[0] = 0x78;
        noise[1] = 0x9C;
        noise[2] = 0x07; // a block of the reserved type
        return noise;
    }

    [Fact]
    public void WhatTheCipherMakesOfAnUnencryptedStreamMayOpenLikeDeflateDataAndIsStillNoise()
    {
        // One stream in five hundred: the two bytes the cipher happens to make are a zlib header. The stream is
        // still the one stored - it was taken for an encrypted one and read as the noise (this test's sibling
        // above failed once in some hundreds of runs, by the key of the day).
        var stored = Aspose.Pdf.IO.Filters.ManagedDeflater.DeflateZlib(Encoding.ASCII.GetBytes("BT (Left out of the encryption) Tj ET"));

        Assert.True(Aspose.Pdf.IO.PdfReader.StoredUnencrypted(Deflated(), stored, NoiseWithAZlibHeader()));
    }

    [Fact]
    public void AnEncryptedStreamWhoseCiphertextOpensLikeDeflateDataIsStillDecrypted()
    {
        var plain = Aspose.Pdf.IO.Filters.ManagedDeflater.DeflateZlib(Encoding.ASCII.GetBytes("BT (Encrypted as it should be) Tj ET"));

        Assert.False(Aspose.Pdf.IO.PdfReader.StoredUnencrypted(Deflated(), NoiseWithAZlibHeader(), plain));
    }

    [Fact]
    public void AnEncryptedStreamIsStillDecrypted()
    {
        var (file, _, _) = Encrypted(CryptoAlgorithm.RC4x128);
        Assert.Contains("Left out of the encryption", PageContent(file));
    }
}
