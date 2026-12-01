using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.Facades;
using Aspose.Pdf.IO;
using Aspose.Pdf.Security;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Tests.Security;
using Xunit;

namespace Aspose.Pdf.Tests.IO;

/// <summary>
/// A large file is read where it lies: objects from windows at their offsets, stream data left in the
/// file until used, a save that copies it from the file, a signature that appends to it. The tests
/// open small files that way through <c>Document.OpenInPlace</c>.
/// </summary>
public sealed class FileReadInPlaceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "foss-inplace-" + Guid.NewGuid().ToString("N"));

    public FileReadInPlaceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* a file still open fails its own test */ }
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>A one-page file with one stream object (number 4) written exactly as given, and a big array (number 5).</summary>
    private static byte[] FileWithStream(string dictEntries, byte[] data, string afterStreamKeyword = "\n",
        string beforeEndstream = "\n", int arrayItems = 0, string? lengthObject = null)
    {
        using var ms = new MemoryStream();
        var offsets = new List<long>();
        void Text(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        void Obj(string body) { offsets.Add(ms.Position); Text($"{offsets.Count} 0 obj\n{body}\nendobj\n"); }

        Text("%PDF-1.4\n");
        Obj("<< /Type /Catalog /Pages 2 0 R /Extra 4 0 R /Many 5 0 R >>");
        Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>");
        offsets.Add(ms.Position);
        Text($"4 0 obj\n<< {dictEntries} >>\nstream{afterStreamKeyword}");
        ms.Write(data, 0, data.Length);
        Text($"{beforeEndstream}endstream\nendobj\n");
        Obj("[" + string.Join(" ", Enumerable.Range(0, arrayItems)) + "]");
        if (lengthObject is not null) Obj(lengthObject);

        var xref = ms.Position;
        Text($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Text($"{o:D10} 00000 n \n");
        Text($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static byte[] Pattern(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < length; i++) data[i] = (byte)(i * 31 + 7);
        return data;
    }

    private static PdfStream ExtraStream(Document doc)
        => (PdfStream)doc.Reader.Resolve(doc.Reader.Catalog.Get("Extra"))!;

    private static string WithoutDates(byte[] pdf)
        => Regex.Replace(Compat.Latin1.GetString(pdf), @"D:\d{14}", "D:0");

    [Fact]
    public void OpensTheSameDocumentAsFromBytes()
    {
        var pdf = PdfBuilder.BuildWithDocumentInfo(title: "In place", author: "Reader");
        using var doc = Document.OpenInPlace(Write("info.pdf", pdf));

        Assert.True(doc.ReadsFileInPlace);
        Assert.Equal("In place", doc.Info.Title);
        Assert.Equal("Reader", doc.Info.Author);
        Assert.Single(doc.Pages);
        Assert.Equal("1.4", doc.Version);
    }

    [Fact]
    public void StreamDataStaysInTheFileUntilRead()
    {
        var data = Pattern(5000);
        using var doc = Document.OpenInPlace(Write("stream.pdf", FileWithStream($"/Length {data.Length} /Filter /DCTDecode", data)));

        var stream = ExtraStream(doc);
        Assert.True(stream.IsDeferred);
        Assert.Equal(data.Length, stream.RawLength);
        Assert.Equal(data, stream.RawData);
        Assert.False(stream.IsDeferred);
    }

    [Fact]
    public void ASaveCopiesStreamDataWithoutKeepingIt()
    {
        var data = Pattern(200_000);
        var pdf = FileWithStream($"/Length {data.Length} /Filter /DCTDecode", data);
        var output = Path.Combine(_dir, "saved.pdf");
        using (var doc = Document.OpenInPlace(Write("copy.pdf", pdf)))
        {
            var stream = ExtraStream(doc);
            doc.Save(output);
            Assert.True(stream.IsDeferred, "the save read the stream's data into memory and kept it");
        }

        using var reopened = Document.Open(File.ReadAllBytes(output));
        Assert.Equal(data, ExtraStream(reopened).RawData);
    }

    [Fact]
    public void ASaveWritesWhatASaveFromBytesWrites()
    {
        var data = Pattern(3000);
        var pdf = FileWithStream($"/Length {data.Length}", data, arrayItems: 50);
        byte[] fromBytes, inPlace;
        using (var doc = Document.Open(pdf)) { doc.Info.Title = "T"; fromBytes = doc.ToArray(); }
        using (var doc = Document.OpenInPlace(Write("same.pdf", pdf))) { doc.Info.Title = "T"; inPlace = doc.ToArray(); }

        Assert.Equal(WithoutDates(fromBytes), WithoutDates(inPlace));
    }

    [Fact]
    public void AnObjectLongerThanTheFirstWindowIsReadWhole()
    {
        var data = Pattern(64);
        using var doc = Document.OpenInPlace(Write("long.pdf", FileWithStream($"/Length {data.Length}", data, arrayItems: 40_000)));

        var many = (PdfArray)doc.Reader.Resolve(doc.Reader.Catalog.Get("Many"))!;
        Assert.Equal(40_000, many.Count);
        Assert.Equal(39_999, ((PdfInteger)many[39_999]).Value);
        Assert.True(doc.ReadsFileInPlace);
    }

    public static TheoryData<string, string, string, string, string?> StreamShapes() => new()
    {
        { "declared length", "/Length 700", "\n", "\n", null },
        { "carriage return and line feed", "/Length 700", "\r\n", "\r\n", null },
        { "space before the end of line", "/Length 700", " \r\n", "\n", null },
        { "no length", "/Filter /DCTDecode", "\n", "\n", null },
        { "length too short", "/Length 300", "\n", "\n", null },
        { "length too long", "/Length 900", "\n", "\n", null },
        { "length in another object", "/Length 6 0 R", "\n", "\n", "700" },
        { "no end of line before endstream", "/Length 700", "\n", "", null },
    };

    [Theory]
    [MemberData(nameof(StreamShapes))]
    public void AStreamIsBoundedAsWhenReadFromBytes(string shape, string dict, string afterKeyword, string beforeEnd, string? lengthObject)
    {
        var pdf = FileWithStream(dict, Pattern(700), afterKeyword, beforeEnd, lengthObject: lengthObject);
        byte[] expected;
        using (var fromBytes = Document.Open(pdf)) expected = ExtraStream(fromBytes).RawData;

        using var doc = Document.OpenInPlace(Write("shape.pdf", pdf));
        Assert.True(expected.AsSpan().SequenceEqual(ExtraStream(doc).RawData), shape);
    }

    [Fact]
    public void AnUpdatedFileIsReadThroughItsChainOfTables()
    {
        byte[] updated;
        using (var doc = Document.Open(PdfBuilder.BuildWithDocumentInfo(title: "Before")))
        {
            var info = new PdfDictionary();
            info.Set("Title", new PdfString(Compat.Latin1.GetBytes("After")));
            updated = doc.SaveIncremental((4, info));
        }

        using var inPlace = Document.OpenInPlace(Write("updated.pdf", updated));
        Assert.True(inPlace.ReadsFileInPlace);
        Assert.Equal("After", inPlace.Info.Title);
    }

    [Fact]
    public void AFileWhoseTableDoesNotReadIsLoadedWholeAndRepaired()
    {
        var pdf = PdfBuilder.BuildWithDocumentInfo(title: "Damaged");
        var text = Compat.Latin1.GetString(pdf);
        var broken = Compat.Latin1.GetBytes(Regex.Replace(text, @"startxref\n\d+", "startxref\n7"));

        using var doc = Document.OpenInPlace(Write("broken.pdf", broken));
        Assert.False(doc.ReadsFileInPlace);
        Assert.Equal("Damaged", doc.Info.Title);
    }

    [Fact]
    public void ASaveOntoTheOpenFileReplacesIt()
    {
        var path = Write("own.pdf", PdfBuilder.BuildWithDocumentInfo(title: "Old"));
        using (var doc = Document.OpenInPlace(path))
        {
            doc.Info.Title = "New";
            doc.Save(path);
            Assert.Equal("New", doc.Info.Title);
        }

        using (var reopened = Document.Open(File.ReadAllBytes(path))) Assert.Equal("New", reopened.Info.Title);
        Assert.Equal(["own.pdf"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public void ASaveOntoTheOpenFileReadsOnFromTheBytesTheFileHad()
    {
        var data = Pattern(5000);
        var path = Write("reads-on.pdf", FileWithStream($"/Length {data.Length} /Filter /DCTDecode", data));
        using (var doc = Document.OpenInPlace(path))
        {
            var stream = ExtraStream(doc);
            doc.Info.Title = "New";
            doc.Save(path);
            Assert.True(stream.IsDeferred, "the save read the stream's data into memory");
            Assert.Equal(data, stream.RawData);
            doc.Save(path);
        }

        using (var reopened = Document.Open(File.ReadAllBytes(path)))
        {
            Assert.Equal("New", reopened.Info.Title);
            Assert.Equal(data, ExtraStream(reopened).RawData);
        }
        Assert.Equal(["reads-on.pdf"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public void ASaveOntoTheOpenFileThatFailsPutsTheFileBack()
    {
        var data = Pattern(5000);
        var original = FileWithStream($"/Length {data.Length} /Filter /DCTDecode", data);
        var path = Write("fails.pdf", original);
        using (var doc = Document.OpenInPlace(path))
        {
            var failure = Assert.Throws<IOException>(() => doc.WriteFile(path, output =>
            {
                output.Write(original, 0, 100);
                throw new IOException("the disk is full");
            }));
            Assert.Equal("the disk is full", failure.Message);
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Equal(data, ExtraStream(doc).RawData);
        }

        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(["fails.pdf"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public void ALoneReadableInputOfALargeMergeIsHandedBackAsItIs()
    {
        var pdf = PdfBuilder.BuildMinimal();
        var readable = Write("readable.pdf", pdf);
        var unreadable = Path.Combine(_dir, "unreadable.pdf");
        using (var file = new FileStream(unreadable, FileMode.Create)) file.SetLength(PdfSource.LargeFileThreshold);
        var output = Path.Combine(_dir, "merged.pdf");
        var editor = new PdfFileEditor
        {
            CorruptedFileAction = PdfFileEditor.ConcatenateCorruptedFileAction.ConcatenateIgnoringCorruptedObjects,
        };

        Assert.True(editor.Concatenate([readable, unreadable], output));
        Assert.Equal(pdf, File.ReadAllBytes(output));
    }

    [Fact]
    public void TheFileIsSharedForReadingAndReleasedOnDispose()
    {
        var path = Write("shared.pdf", PdfBuilder.BuildMinimal());
        var doc = Document.OpenInPlace(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) { }
        doc.Dispose();
        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void AFileThatDoesNotOpenIsNotLeftOpen()
    {
        var path = Write("not.pdf", Encoding.ASCII.GetBytes("this is no document at all, whatever its name says"));
        Assert.Throws<InvalidPdfFileFormatException>(() => Document.OpenInPlace(path));
        File.Delete(path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASignatureIsAppendedToTheFileAndVerifies(bool visible)
    {
        var pdf = PdfBuilder.BuildMinimal();
        var cert = PdfSignerTests.CreateTestCertificate();
        using var source = PdfSource.OpenFile(Write("sign.pdf", pdf));
        var appearance = visible ? new SignatureAppearance { PageNumber = 1, Rect = new Rectangle(10, 10, 200, 60) } : null;

        var appended = PdfSigner.SignAppending(source, cert, new SignatureOptions(), appearance);

        var signed = pdf.Concat(appended).ToArray();
        Assert.True(PdfSigner.Verify(signed));
        using var facade = new PdfFileSignature();
        facade.BindPdf(signed);
        var name = Assert.Single(facade.GetSignNames());
        Assert.True(facade.CoversWholeDocument(name));
    }

    [Fact]
    public void AnAppendedSignatureIsAsLongAsOneWrittenWithTheWholeFile()
    {
        var pdf = PdfBuilder.BuildMinimal();
        var cert = PdfSignerTests.CreateTestCertificate();
        using var source = PdfSource.OpenFile(Write("length.pdf", pdf));

        var whole = PdfSigner.Sign(pdf, cert);
        var appended = PdfSigner.SignAppending(source, cert, new SignatureOptions(), appearance: null);

        Assert.Equal(whole.Length, pdf.Length + appended.Length);
    }

    [Fact]
    public void TheSignatureFacadeSignsADocumentReadInPlaceWithoutLoadingIt()
    {
        var pdf = PdfBuilder.BuildMinimal();
        var output = Path.Combine(_dir, "facade-signed.pdf");
        var pfx = Path.Combine(_dir, "test.pfx");
        File.WriteAllBytes(pfx, TestPfx());
        using (var doc = Document.OpenInPlace(Write("facade.pdf", pdf)))
        using (var signature = new PdfFileSignature(doc))
        {
            signature.Sign(1, "reason", string.Empty, "location", true,
                new System.Drawing.Rectangle(0, 0, 200, 100), new Aspose.Pdf.Forms.PKCS7(pfx, "test"));
            signature.Save(output);
            Assert.True(doc.ReadsFileInPlace, "signing loaded the whole file");
        }

        var signed = File.ReadAllBytes(output);
        Assert.True(signed.AsSpan(0, pdf.Length).SequenceEqual(pdf), "the original bytes are not the start of the signed file");
        using var check = new PdfFileSignature();
        check.BindPdf(signed);
        var name = Assert.Single(check.GetSignNames());
        Assert.True(check.VerifySignature(name));
        Assert.True(check.CoversWholeDocument(name));
    }

    private static byte[] TestPfx()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=In Place Signer", rsa,
            System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));
        return cert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, "test");
    }

    [Fact]
    public void ASourceReadsAcrossItsBlocksAndFindsAcrossThem()
    {
        var data = Pattern(200_000);
        var needle = Encoding.ASCII.GetBytes("endstream");
        needle.CopyTo(data, 65_536 - 4);            // straddles the first block boundary
        using var source = PdfSource.OpenFile(Write("blocks.bin", data));

        Assert.Equal(data.Length, source.Length);
        Assert.Equal(data.AsSpan(65_000, 2000).ToArray(), source.ReadBytes(65_000, 2000));
        Assert.Equal(data.AsSpan(199_990, 10).ToArray(), source.ReadBytes(199_990, 500));
        Assert.Empty(source.ReadBytes(200_000, 10));
        Assert.Equal(65_532, source.IndexOf(needle, 0, source.Length));
        Assert.Equal(-1, source.IndexOf(needle, 65_533, source.Length));
        using var copy = new MemoryStream();
        source.CopyTo(copy, 100, 150_000);
        Assert.Equal(data.AsSpan(100, 150_000).ToArray(), copy.ToArray());
    }
}
