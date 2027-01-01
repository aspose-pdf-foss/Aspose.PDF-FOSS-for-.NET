using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO.Filters;
using Aspose.Pdf.Optimization;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>An optimization deflates again the content streams another program deflated more weakly than the
/// library does - a document that is one long content stream lost nothing before - and leaves alone what it cannot
/// vouch for: a stream under other filters, an image, data whose checksum does not hold.</summary>
public class ContentStreamRedeflateTests
{
    private const int ContentObject = 4;
    private const int FormObject = 5;
    private const int ImageObject = 6;

    /// <summary>Repetitive drawing, as a report's ruled table is: it deflates to a fraction of itself.</summary>
    private static byte[] Drawing(string show = "(Text of the page) Tj")
    {
        var sb = new StringBuilder("BT /F1 12 Tf 72 700 Td " + show + " ET\n");
        for (var row = 0; row < 400; row++) sb.Append(72 + row % 7).Append(' ').Append(100 + row).Append(" 203 1 re\nf*\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    /// <summary>Data in a zlib stream that compresses nothing, as the weakest writer leaves it.</summary>
    private static byte[] WeaklyDeflated(byte[] data) => ManagedDeflater.DeflateZlib(data, DeflateLevel.Store);

    private static byte[] File(byte[] content, string contentEntries = "/Filter /FlateDecode", byte[]? form = null, byte[]? image = null)
    {
        var objects = new List<(int Number, string Dict, byte[]? Data)>
        {
            (1, "<< /Type /Catalog /Pages 2 0 R >>", null),
            (2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>", null),
            (3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 7 0 R >>"
                + " /XObject << " + (form is null ? "" : "/Fm 5 0 R ") + (image is null ? "" : "/Im 6 0 R ") + ">> >> >>", null),
            (ContentObject, "<< " + contentEntries + " /Length " + content.Length + " >>", content),
            (7, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>", null),
        };
        if (form is not null)
            objects.Add((FormObject, "<< /Type /XObject /Subtype /Form /BBox [0 0 612 792] /Filter /FlateDecode /Length " + form.Length + " >>", form));
        if (image is not null)
            objects.Add((ImageObject, "<< /Type /XObject /Subtype /Image /Width 64 /Height 64 /ColorSpace /DeviceGray /BitsPerComponent 8"
                + " /Filter /FlateDecode /Length " + image.Length + " >>", image));

        var output = new MemoryStream();
        void Write(string s) { var b = Encoding.ASCII.GetBytes(s); output.Write(b, 0, b.Length); }
        Write("%PDF-1.4\n");
        var offsets = new SortedDictionary<int, long>();
        foreach (var (number, dict, data) in objects.OrderBy(o => o.Number))
        {
            offsets[number] = output.Position;
            Write(number + " 0 obj\n" + dict + "\n");
            if (data is not null)
            {
                Write("stream\n");
                output.Write(data, 0, data.Length);
                Write("\nendstream\n");
            }
            Write("endobj\n");
        }
        var xref = output.Position;
        var size = offsets.Keys.Max() + 1;
        Write("xref\n0 " + size + "\n0000000000 65535 f \n");
        for (var number = 1; number < size; number++)
            Write(offsets.TryGetValue(number, out var at) ? at.ToString("D10") + " 00000 n \n" : "0000000000 65535 f \n");
        Write("trailer\n<< /Size " + size + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
        return output.ToArray();
    }

    private static PdfStream Stream(Document document, int number) =>
        (PdfStream)document.Reader.Resolve(new PdfIndirectRef(number, 0))!;

    private static byte[] Inflated(Document document, int number) => document.Reader.DecodeStream(Stream(document, number));

    [Fact]
    public void AWeaklyDeflatedPageContentIsDeflatedAgainAndReadsTheSame()
    {
        var drawing = Drawing();
        var weak = WeaklyDeflated(drawing);
        var saved = new MemoryStream();
        using (var document = new Document(new MemoryStream(File(weak))))
        {
            document.OptimizeResources();
            document.Save(saved);
        }

        using var reopened = new Document(new MemoryStream(saved.ToArray()));
        Assert.True(Stream(reopened, ContentObject).RawLength < weak.Length / 4, "the content stream is as large as it was");
        Assert.Equal(drawing, Inflated(reopened, ContentObject));
        Assert.True(saved.Length < weak.Length / 2);
        var absorber = new TextAbsorber();
        reopened.Pages.Accept(absorber);
        Assert.Contains("Text of the page", absorber.Text);
    }

    [Fact]
    public void AFormXObjectIsDeflatedAgainAndAnImageIsNot()
    {
        var drawing = Drawing();
        var pixels = WeaklyDeflated(new byte[64 * 64]);
        using var document = new Document(new MemoryStream(File(WeaklyDeflated(Encoding.ASCII.GetBytes("/Fm Do /Im Do")), form: WeaklyDeflated(drawing), image: pixels)));

        document.OptimizeResources(new OptimizationOptions { CompressAllContentStreams = true, LinkDuplicateStreams = false });

        Assert.True(Stream(document, FormObject).RawLength < drawing.Length / 4);
        Assert.Equal(drawing, Inflated(document, FormObject));
        Assert.Equal(pixels.Length, Stream(document, ImageObject).RawLength);
    }

    [Fact]
    public void AnOptimizationThatNeitherLinksStreamsNorCompressesContentLeavesTheStreamAsItIs()
    {
        var weak = WeaklyDeflated(Drawing());
        using var document = new Document(new MemoryStream(File(weak)));

        document.OptimizeResources(new OptimizationOptions { LinkDuplicateStreams = false, RemoveUnusedObjects = true });

        Assert.Equal(weak, Stream(document, ContentObject).RawData);
    }

    [Fact]
    public void AStreamTheLibraryWouldNotMakeSmallerKeepsItsBytes()
    {
        var strong = ManagedDeflater.DeflateZlib(Drawing(), DeflateLevel.Best);
        using var document = new Document(new MemoryStream(File(strong)));

        document.OptimizeResources();

        Assert.Equal(strong, Stream(document, ContentObject).RawData);
    }

    [Fact]
    public void AStreamWhoseChecksumDoesNotHoldIsLeftAsItIsStored()
    {
        // Damaged or cut short: what it inflates to cannot be vouched for, so the stored bytes stay for a reader
        // that may recover more of them.
        var weak = WeaklyDeflated(Drawing());
        weak[weak.Length - 1] ^= 0x55;
        using var document = new Document(new MemoryStream(File(weak)));

        document.OptimizeResources();

        Assert.Equal(weak, Stream(document, ContentObject).RawData);
    }

    [Fact]
    public void AStreamUnderAFilterChainIsLeftAsItIs()
    {
        var hex = Encoding.ASCII.GetBytes(string.Concat(WeaklyDeflated(Drawing()).Select(b => b.ToString("X2"))) + ">");
        using var document = new Document(new MemoryStream(File(hex, "/Filter [/ASCIIHexDecode /FlateDecode]")));

        document.OptimizeResources();

        Assert.Equal(hex, Stream(document, ContentObject).RawData);
    }

    [Fact]
    public void TheContentOfAnEncryptedFileIsDeflatedAgainAndStillReads()
    {
        var drawing = Drawing();
        var encrypted = new MemoryStream();
        using (var plain = new Document(new MemoryStream(File(WeaklyDeflated(drawing)))))
        {
            plain.Encrypt("", "owner", Aspose.Pdf.Facades.DocumentPrivilege.AllowAll, CryptoAlgorithm.AESx128, false);
            plain.Save(encrypted);
        }
        var before = encrypted.Length;

        var saved = new MemoryStream();
        using (var document = new Document(new MemoryStream(encrypted.ToArray()), ""))
        {
            document.OptimizeResources();
            document.Save(saved);
        }

        using var reopened = new Document(new MemoryStream(saved.ToArray()), "");
        var content = reopened.Pages[1].Dict.Get("Contents") as PdfIndirectRef;
        Assert.NotNull(content);
        Assert.Equal(drawing, reopened.Reader.DecodeStream((PdfStream)reopened.Reader.Resolve(content!)!, content!.ObjectNumber, content.Generation));
        Assert.True(saved.Length < before / 2, $"{before} -> {saved.Length}");
    }
}
