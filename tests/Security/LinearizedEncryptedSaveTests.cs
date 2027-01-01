using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.Facades;
using Aspose.Pdf.IO;
using Aspose.Pdf.Security;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Security;

/// <summary>A document optimized for the web and encrypted is saved both linearized and encrypted: the linearizer
/// renumbers the objects of a body written plain and encrypts each under its new number, the encryption dictionary
/// standing with the catalog and named by the first-page trailer, the hint stream encrypted like any stream. Such a
/// save used to drop the linearization. A body the linearizer cannot lay out is still written encrypted.</summary>
public class LinearizedEncryptedSaveTests
{
    private const string Title = "A title nobody reads without the key";

    private static byte[] Saved(CryptoAlgorithm algorithm, bool encryptMetadata = true)
    {
        using var document = new Document();
        for (var number = 1; number <= 3; number++)
            document.Pages.Add().Paragraphs.Add(new TextFragment("Text of page " + number));
        document.Info.Title = Title;
        document.Metadata["dc:format"] = "application/pdf";
        document.Optimize();
        document.EncryptMetadata = encryptMetadata;
        var privilege = DocumentPrivilege.ForbidAll;
        privilege.AllowScreenReaders = true;
        document.Encrypt("", "owner", privilege, algorithm, false);
        var saved = new MemoryStream();
        document.Save(saved);
        return saved.ToArray();
    }

    private static string Latin(byte[] bytes) => Encoding.GetEncoding("ISO-8859-1").GetString(bytes);

    /// <summary>The metadata stream's data inflated as it is stored, without any key; empty when that is no deflate
    /// data - which is what encrypted data is.</summary>
    private static string StoredMetadata(byte[] file)
    {
        var text = Latin(file);
        var dict = Regex.Match(text, @"/Type\s*/Metadata[^>]*?/Length (\d+)[^>]*>>\s*stream\r?\n");
        Assert.True(dict.Success, "no metadata stream");
        var data = new MemoryStream(file, dict.Index + dict.Length, int.Parse(dict.Groups[1].Value));
        try
        {
            using var inflated = new System.IO.Compression.ZLibStream(data, System.IO.Compression.CompressionMode.Decompress);
            using var packet = new MemoryStream();
            inflated.CopyTo(packet);
            return Encoding.UTF8.GetString(packet.ToArray());
        }
        catch (InvalidDataException) { return string.Empty; }
    }

    private static void AssertLinearizedAndEncrypted(byte[] file)
    {
        var text = Latin(file);
        var head = text.Substring(0, 1024);
        Assert.Contains("/Linearized 1", head);
        // The parameter dictionary's length is the file's, and its hint stream lies where it says.
        Assert.Equal(file.Length, long.Parse(Regex.Match(head, @"/L (\d+)").Groups[1].Value));
        var hint = int.Parse(Regex.Match(head, @"/H \[ (\d+) ").Groups[1].Value);
        Assert.Matches(@"^\d+ 0 obj", text.Substring(hint, 20));
        // One trailer names the encryption dictionary: the first page's, which a reader starts from.
        Assert.Single(Regex.Matches(text, @"/Encrypt \d+ 0 R"));
        Assert.DoesNotContain(Title, text);
    }

    [Theory]
    [InlineData(CryptoAlgorithm.RC4x40)]
    [InlineData(CryptoAlgorithm.RC4x128)]
    [InlineData(CryptoAlgorithm.AESx128)]
    [InlineData(CryptoAlgorithm.AESx256)]
    public void AnOptimizedDocumentThatIsEncryptedIsSavedLinearizedAndEncrypted(CryptoAlgorithm algorithm)
    {
        var file = Saved(algorithm);
        AssertLinearizedAndEncrypted(file);

        using var reopened = Document.Open(file, "");
        Assert.True(reopened.IsEncrypted);
        Assert.True(reopened.IsLinearized);
        Assert.Equal(3, reopened.Pages.Count);
        Assert.Equal(Title, reopened.Info.Title);
        var absorber = new TextAbsorber();
        reopened.Pages.Accept(absorber);
        Assert.Contains("Text of page 1", absorber.Text);
        Assert.Contains("Text of page 3", absorber.Text);
    }

    [Fact]
    public void ThePrivilegesAreTheOnesAsked()
    {
        using var info = new PdfFileInfo(new MemoryStream(Saved(CryptoAlgorithm.AESx128)));
        var privilege = info.GetDocumentPrivilege()!;
        Assert.True(privilege.AllowScreenReaders);
        Assert.False(privilege.AllowPrint);
        Assert.False(privilege.AllowCopy);
    }

    [Fact]
    public void MetadataLeftOutOfTheEncryptionStaysPlainInTheLinearizedFile()
    {
        var file = Saved(CryptoAlgorithm.AESx128, encryptMetadata: false);
        AssertLinearizedAndEncrypted(file);
        // The packet's stream is deflated but not encrypted: its bytes inflate as they are stored.
        Assert.Contains("<?xpacket", StoredMetadata(file));
        Assert.DoesNotContain("<?xpacket", StoredMetadata(Saved(CryptoAlgorithm.AESx128)));
        using var reopened = Document.Open(file, "");
        Assert.Equal(Title, reopened.Info.Title);
        Assert.Equal("application/pdf", reopened.Metadata["dc:format"]?.ToString());
    }

    [Fact]
    public void ASecondSaveKeepsTheFileLinearizedAndEncrypted()
    {
        byte[] again;
        using (var reopened = Document.Open(Saved(CryptoAlgorithm.AESx128), ""))
        {
            var saved = new MemoryStream();
            reopened.Save(saved);
            again = saved.ToArray();
        }
        AssertLinearizedAndEncrypted(again);
        using var third = Document.Open(again, "");
        Assert.Equal(Title, third.Info.Title);
        Assert.Equal(3, third.Pages.Count);
    }

    /// <summary>A body whose page tree names one page twice cannot be linearized: it is written encrypted as it lies,
    /// never plain.</summary>
    [Fact]
    public void ABodyThatCannotBeLinearizedIsStillWrittenEncrypted()
    {
        var fileId = new byte[16];
        var encryptor = PdfEncryptor.CreateRC4x128("", "owner", -4, fileId);
        var body = new MemoryStream();
        var writer = new PdfWriter(body);
        writer.WriteHeader("1.4");
        PdfDictionary Dict(params (string Key, PdfObject Value)[] entries)
        {
            var dict = new PdfDictionary();
            foreach (var (key, value) in entries) dict.Set(key, value);
            return dict;
        }
        PdfArray Array(params PdfObject[] items)
        {
            var array = new PdfArray();
            foreach (var item in items) array.Add(item);
            return array;
        }
        var page = new PdfIndirectRef(3, 0);
        writer.WriteIndirectObject(1, Dict(("Type", new PdfName("Catalog")), ("Pages", new PdfIndirectRef(2, 0))));
        writer.WriteIndirectObject(2, Dict(("Type", new PdfName("Pages")), ("Kids", Array(page, page)), ("Count", new PdfInteger(2))));
        writer.WriteIndirectObject(3, Dict(("Type", new PdfName("Page")), ("Parent", new PdfIndirectRef(2, 0)),
            ("MediaBox", Array(new PdfInteger(0), new PdfInteger(0), new PdfInteger(200), new PdfInteger(200)))));
        writer.WriteIndirectObject(4, Dict(("Title", new PdfString(Encoding.ASCII.GetBytes(Title)))));
        writer.WriteIndirectObject(5, encryptor.BuildEncryptDict());
        var trailer = Dict(("Root", new PdfIndirectRef(1, 0)), ("Info", new PdfIndirectRef(4, 0)),
            ("ID", Array(new PdfString(fileId, isHex: true), new PdfString(fileId, isHex: true))));
        writer.WriteXRefAndTrailer(trailer);

        var file = PdfLinearizer.LinearizeEncrypted(body.ToArray(), new PdfLinearizer.Encryption(encryptor, 5, []));

        var text = Latin(file);
        Assert.DoesNotContain("/Linearized", text);
        Assert.DoesNotContain(Title, text);
        Assert.Contains("/Encrypt 5 0 R", text);
        using var reopened = Document.Open(file, "");
        Assert.True(reopened.IsEncrypted);
        Assert.Equal(Title, reopened.Info.Title);
    }
}
