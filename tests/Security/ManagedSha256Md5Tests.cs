using System.Text;
using Aspose.Pdf.Security;
using Xunit;

namespace Aspose.Pdf.Tests.Security;

/// <summary>
/// The library's own SHA-256 and MD5 are what <c>Compat.Sha256</c> and <c>Compat.Md5</c> answer with where the
/// platform has no cryptography (the WebAssembly build), so resource and image optimization find duplicate streams
/// by them there. They must give the same digests as the platform's.
/// </summary>
public class ManagedSha256Md5Tests
{
    [Theory]
    [InlineData("", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    [InlineData("abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq", "248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1")]
    public void ManagedSha256_MatchesTheStandardVectors(string text, string hex)
    {
        Assert.Equal(hex, Compat.ToHexString(ShaDigest.Sha256(Encoding.ASCII.GetBytes(text))).ToLowerInvariant());
    }

    [Theory]
    [InlineData("", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("abc", "900150983cd24fb0d6963f7d28e17f72")]
    [InlineData("message digest", "f96b697d7cb7938d525a2f31aaf161d0")]
    public void ManagedMd5_MatchesTheStandardVectors(string text, string hex)
    {
        Assert.Equal(hex, Compat.ToHexString(Md5Digest.Hash(Encoding.ASCII.GetBytes(text))).ToLowerInvariant());
    }

    [Fact]
    public void CompatSha256AndMd5_AgreeWithTheManagedHashes()
    {
        var data = new byte[1000];
        for (var i = 0; i < data.Length; i++) data[i] = (byte)(i * 31 + 7);
        Assert.Equal(ShaDigest.Sha256(data), Compat.Sha256(data));
        Assert.Equal(Md5Digest.Hash(data), Compat.Md5(data));
    }
}
