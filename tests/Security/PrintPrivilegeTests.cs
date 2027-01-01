using Aspose.Pdf.Facades;
using Xunit;

namespace Aspose.Pdf.Tests.Security;

/// <summary>The two bits of a file's permissions that govern printing (ISO 32000-1 table 22): bit 3 permits
/// printing, bit 12 its full quality. The ready-made privilege for printing gave the low quality only, the one for
/// degraded printing gave the quality bit alone - no printing at all - and asking a privilege that forbids
/// everything for degraded printing changed nothing.</summary>
public class PrintPrivilegeTests
{
    private const int PrintBit = 1 << 2;
    private const int QualityBit = 1 << 11;

    [Fact]
    public void ThePrintPrivilegePrintsAtFullQuality()
    {
        var privilege = DocumentPrivilege.Print;
        Assert.Equal(PrintBit | QualityBit, privilege.Value);
        Assert.True(privilege.AllowPrint);
        Assert.False(privilege.AllowDegradedPrinting);
        Assert.Equal(2, privilege.PrintAllowLevel);
    }

    [Fact]
    public void TheDegradedPrintingPrivilegePrintsAtLowQuality()
    {
        var privilege = DocumentPrivilege.DegradedPrinting;
        Assert.Equal(PrintBit, privilege.Value);
        Assert.True(privilege.AllowPrint);
        Assert.True(privilege.AllowDegradedPrinting);
        Assert.Equal(1, privilege.PrintAllowLevel);
    }

    [Fact]
    public void DegradedPrintingAskedOfAPrivilegeThatForbidsAllPermitsPrinting()
    {
        var privilege = DocumentPrivilege.ForbidAll;
        privilege.AllowDegradedPrinting = true;
        Assert.Equal(PrintBit, privilege.Value);
        Assert.True(privilege.AllowDegradedPrinting);

        using var document = new Document();
        document.Pages.Add();
        document.Encrypt("", "owner", privilege, CryptoAlgorithm.AESx128, false);
        using var saved = new System.IO.MemoryStream();
        document.Save(saved);
        using var info = new PdfFileInfo(new System.IO.MemoryStream(saved.ToArray()));
        var read = info.GetDocumentPrivilege()!;
        Assert.True(read.AllowPrint);
        Assert.True(read.AllowDegradedPrinting);
        Assert.False(read.AllowCopy);
    }

    [Fact]
    public void DegradedPrintingTakenBackGivesTheFullQuality()
    {
        var privilege = DocumentPrivilege.AllowAll;
        privilege.AllowDegradedPrinting = true;
        Assert.Equal(1, privilege.PrintAllowLevel);
        privilege.AllowDegradedPrinting = false;
        Assert.Equal(2, privilege.PrintAllowLevel);
    }
}
