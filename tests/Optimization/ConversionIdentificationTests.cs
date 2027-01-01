using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Core;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>What a conversion states about the standard it converts to: a PDF/X file carries one PDF/X output
/// intent - the document's own, or the caller's in its place - where a document that stated one got a second;
/// and an XMP packet the caller set is the one the conversion identifies, and the one a validation before the
/// save reads, where the save wrote the raw packet over the conversion's identification and a validation saw
/// no packet at all.</summary>
public class ConversionIdentificationTests
{
    /// <summary>A one-page PDF whose catalog carries <paramref name="catalogExtra"/>.</summary>
    private static Document Build(string catalogExtra = "")
    {
        const string content = "BT /F1 12 Tf 72 700 Td (Invoice) Tj ET";
        var objects = new[]
        {
            $"<< /Type /Catalog /Pages 2 0 R {catalogExtra} >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var body = new StringBuilder("%PDF-1.4\n");
        var offsets = new int[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = body.Length;
            body.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = body.Length;
        body.Append("xref\n0 ").Append(objects.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) body.Append(offset.ToString("D10")).Append(" 00000 n \n");
        body.Append("trailer\n<< /Size ").Append(objects.Length + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xref).Append("\n%%EOF\n");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(body.ToString())));
    }

    private const string PressIntent =
        "/OutputIntents [<< /Type /OutputIntent /S /GTS_PDFX /OutputConditionIdentifier (CGATS TR001) /RegistryName (http://www.color.org) >>]";

    /// <summary>The output condition of each PDF/X intent the catalog carries.</summary>
    private static string[] PdfXConditions(Document document)
    {
        var reader = document.Reader;
        if (reader.Resolve(reader.Catalog.Get("OutputIntents")) is not PdfArray intents) return [];
        return intents.Select(reader.ResolveDict)
            .Where(intent => intent?.GetName("S") == "GTS_PDFX")
            .Select(intent => ((PdfString)reader.Resolve(intent!.Get("OutputConditionIdentifier"))!).ToText())
            .ToArray();
    }

    [Fact]
    public void PdfX_ADocumentsOwnIntentIsTheOnlyOne()
    {
        using var document = Build(PressIntent);
        document.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_X_1A, ConvertErrorAction.Delete));
        Assert.Equal(["CGATS TR001"], PdfXConditions(document));
    }

    [Fact]
    public void PdfX_TheCallersIntentTakesTheDocumentsPlace()
    {
        using var document = Build(PressIntent);
        document.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_X_1A, ConvertErrorAction.Delete)
        {
            OutputIntent = new OutputIntent("FOGRA39"),
        });
        Assert.Equal(["FOGRA39"], PdfXConditions(document));
    }

    // A packet of the caller's: no PDF/A identification, one property of an invoice schema of its own.
    private const string InvoicePacket =
        "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" +
        "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
        "<rdf:Description rdf:about=\"\" xmlns:fx=\"urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#\">" +
        "<fx:DocumentType>INVOICE</fx:DocumentType></rdf:Description>" +
        "</rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>";

    private static bool Validates(Document document, PdfFormat format)
        => document.Validate(new MemoryStream(), format);

    [Fact]
    public void Xmp_TheCallersPacketCarriesTheConversionsIdentification()
    {
        using var document = Build();
        document.SetXmpMetadata(new MemoryStream(Encoding.UTF8.GetBytes(InvoicePacket)));
        Assert.True(document.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_A_3B, ConvertErrorAction.Delete)));
        Assert.True(Validates(document, PdfFormat.PDF_A_3B));

        var saved = new MemoryStream();
        document.Save(saved);
        using var reread = new Document(new MemoryStream(saved.ToArray()));
        using var packet = new MemoryStream();
        reread.GetXmpMetadata(packet);
        var xml = Encoding.UTF8.GetString(packet.ToArray());
        Assert.Contains("<pdfaid:part>3</pdfaid:part>", xml);
        Assert.Contains("<fx:DocumentType>INVOICE</fx:DocumentType>", xml);
        Assert.True(Validates(reread, PdfFormat.PDF_A_3B));
    }

    [Fact]
    public void Xmp_AValidationBeforeTheSaveReadsTheConversionsPacket()
    {
        using var document = Build();
        Assert.True(document.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_A_1B, ConvertErrorAction.Delete)));
        Assert.True(Validates(document, PdfFormat.PDF_A_1B));
    }

    [Fact]
    public void Xmp_AnEmptyInfoStringGoesSoNoPacketHasToMirrorIt()
    {
        using var document = new Document();
        document.Pages.Add();
        document.Info.Title = "";
        document.Info.Author = "";
        document.Info.Subject = "";
        document.Info.Keywords = "";
        Assert.True(document.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_A_1B, ConvertErrorAction.Delete)));

        var saved = new MemoryStream();
        document.Save(saved);
        using var reread = new Document(new MemoryStream(saved.ToArray()));
        var info = reread.Reader.ResolveDict(reread.Reader.Trailer.Get("Info"))!;
        foreach (var key in new[] { "Title", "Author", "Subject", "Keywords" })
            Assert.False(info.Get(key) is PdfString { Value.Length: 0 }, key + " is kept empty");
    }

    [Fact]
    public void Xmp_ADocumentWithoutAPacketStillFailsValidation()
    {
        using var document = Build();
        Assert.False(Validates(document, PdfFormat.PDF_A_1B));
    }
}
