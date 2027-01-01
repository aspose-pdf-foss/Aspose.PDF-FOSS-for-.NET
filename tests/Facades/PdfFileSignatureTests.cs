using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Facades;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Facades;

public class PdfFileSignatureTests
{
    [Fact]
    public void IsContainSignature_UnsignedPdf_ReturnsFalse()
    {
        var pdf = PdfBuilder.BuildMinimal();
        var facade = new PdfFileSignature();
        facade.BindPdf(pdf);
        Assert.False(facade.IsContainSignature());
    }

    [Fact]
    public void IsContainSignature_SignedPdf_ReturnsTrue()
    {
        var pdf = BuildSignedPdf();
        var facade = new PdfFileSignature();
        facade.BindPdf(pdf);
        Assert.True(facade.IsContainSignature());
    }

    [Fact]
    public void GetSignNames_ReturnsList()
    {
        var pdf = BuildSignedPdf();
        var facade = new PdfFileSignature();
        facade.BindPdf(pdf);
        var names = facade.GetSignNames();
        Assert.Single(names);
        Assert.Equal("sig", names[0]);
    }

    [Fact]
    public void GetSignerName_ReturnsName()
    {
        var pdf = BuildSignedPdf();
        var facade = new PdfFileSignature();
        facade.BindPdf(pdf);
        Assert.Equal("Jane Smith", facade.GetSignerName("sig"));
    }

    /// <summary>A signature as most signers write it states no name of its own; the signer is then who the
    /// certificate was issued to, as a reader shows it.</summary>
    [Fact]
    public void GetSignerName_OfASignatureThatStatesNone_IsTheCommonNameOfItsCertificate()
    {
        var signed = Aspose.Pdf.Security.PdfSigner.Sign(PdfBuilder.BuildMinimal(),
            Aspose.Pdf.Tests.Security.PdfSignerTests.CreateTestCertificate(), new Aspose.Pdf.Security.SignatureOptions());
        // The name entry of the signature dictionary is spelt away, byte for byte, so nothing else in the file moves.
        var text = Encoding.GetEncoding("ISO-8859-1").GetString(signed);
        var dictionary = text.IndexOf("/Type /Sig", System.StringComparison.Ordinal);
        if (dictionary < 0) dictionary = text.IndexOf("/Type/Sig", System.StringComparison.Ordinal);
        var name = text.IndexOf("/Name", dictionary, System.StringComparison.Ordinal);
        Assert.True(dictionary >= 0 && name > dictionary && name < text.IndexOf("endobj", dictionary, System.StringComparison.Ordinal));
        signed[name + 1] = (byte)'Q';

        var facade = new PdfFileSignature();
        facade.BindPdf(signed);
        var field = Assert.Single(facade.GetSignNames());

        Assert.Equal("Test Signer", facade.GetSignerName(field));
    }

    [Fact]
    public void GetSignerName_OfASignatureWithNoNameAndNoCertificate_IsEmpty()
    {
        var pdf = Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(BuildSignedPdf()).Replace("/Name (Jane Smith)", "/Qame (Jane Smith)"));
        var facade = new PdfFileSignature();
        facade.BindPdf(pdf);

        Assert.Equal(string.Empty, facade.GetSignerName("sig"));
    }

    [Fact]
    public void GetReason_ReturnsReason()
    {
        var pdf = BuildSignedPdf();
        var facade = new PdfFileSignature();
        facade.BindPdf(pdf);
        Assert.Equal("Reviewed", facade.GetReason("sig"));
    }

    [Fact]
    public void GetLocation_ReturnsLocation()
    {
        var pdf = BuildSignedPdf();
        var facade = new PdfFileSignature();
        facade.BindPdf(pdf);
        Assert.Equal("London", facade.GetLocation("sig"));
    }

    private static byte[] BuildSignedPdf()
    {
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s));

        Write("%PDF-1.4\n");

        var catalogOffset = ms.Position;
        Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R /AcroForm 5 0 R >>\nendobj\n");

        var pagesOffset = ms.Position;
        Write("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");

        var sigValOffset = ms.Position;
        Write("6 0 obj\n<< /Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached " +
              "/Name (Jane Smith) /Reason (Reviewed) /Location (London) " +
              "/ByteRange [0 50 100 200] /Contents <CAFE> >>\nendobj\n");

        var fieldOffset = ms.Position;
        Write("4 0 obj\n<< /Type /Annot /Subtype /Widget /FT /Sig /T (sig) /V 6 0 R " +
              "/Rect [0 0 0 0] >>\nendobj\n");

        var pageOffset = ms.Position;
        Write("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [4 0 R] >>\nendobj\n");

        var formOffset = ms.Position;
        Write("5 0 obj\n<< /Fields [4 0 R] /SigFlags 3 >>\nendobj\n");

        var xrefOffset = ms.Position;
        Write("xref\n0 7\n");
        Write("0000000000 65535 f \n");
        Write($"{catalogOffset:D10} 00000 n \n");
        Write($"{pagesOffset:D10} 00000 n \n");
        Write($"{pageOffset:D10} 00000 n \n");
        Write($"{fieldOffset:D10} 00000 n \n");
        Write($"{formOffset:D10} 00000 n \n");
        Write($"{sigValOffset:D10} 00000 n \n");
        Write("trailer\n<< /Size 7 /Root 1 0 R >>\nstartxref\n");
        Write($"{xrefOffset}\n%%EOF\n");

        return ms.ToArray();
    }
}
