using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>The QR Code and Data Matrix encoders behind paper-barcode field appearances, against the standards'
/// published examples and tables.</summary>
public class BarcodeSymbolTests
{
    [Fact]
    public void QrChecksMatchTheStandardsExample()
    {
        // ISO/IEC 18004 Annex I: "01234567" at 1-M - its 16 data codewords and their 10 check codewords.
        byte[] data = { 0x10, 0x20, 0x0C, 0x56, 0x61, 0x80, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11 };
        var checks = new GaloisReedSolomon(0x11D, 0).Checks(data, 10);
        Assert.Equal(new byte[] { 0xA5, 0x24, 0xD4, 0xC1, 0xED, 0x36, 0xC7, 0x87, 0x2C, 0x55 }, checks);
    }

    [Fact]
    public void DataMatrixChecksMatchTheStandardsExample()
    {
        // ISO/IEC 16022 Annex R: "123456" in a 10x10 symbol - three data codewords, five check codewords.
        var checks = new GaloisReedSolomon(0x12D, 1).Checks(new byte[] { 142, 164, 186 }, 5);
        Assert.Equal(new byte[] { 114, 25, 5, 88, 102 }, checks);
    }

    [Theory]
    [InlineData(1, 0, 19)]
    [InlineData(1, 1, 16)]
    [InlineData(1, 2, 13)]
    [InlineData(1, 3, 9)]
    [InlineData(15, 1, 415)]
    [InlineData(40, 0, 2956)]
    [InlineData(40, 3, 1276)]
    public void QrDataCapacityFollowsTheStandardsTable(int version, int level, int codewords) =>
        Assert.Equal(codewords, QrTables.DataCodewords(version, level));

    [Fact]
    public void QrAlignmentCentresFollowTheStandardsTable()
    {
        Assert.Empty(QrTables.AlignmentCentres(1));
        Assert.Equal(new[] { 6, 22, 38 }, QrTables.AlignmentCentres(7));
        Assert.Equal(new[] { 6, 34, 60, 86, 112, 138 }, QrTables.AlignmentCentres(32));
        Assert.Equal(new[] { 6, 30, 58, 86, 114, 142, 170 }, QrTables.AlignmentCentres(40));
    }

    [Theory]
    [InlineData("", 21)]
    [InlineData("HELLO WORLD", 21)]
    [InlineData("0123456789012345678901234567890123", 21)]
    [InlineData("https://example.com/a/fairly/long/path?with=query&and=more", 33)]
    public void QrTakesTheSmallestVersionThatHoldsTheValue(string value, int side)
    {
        var symbol = QrEncoder.Encode(value, 1)!;
        Assert.Equal(side, symbol.Length);
        Assert.All(symbol, row => Assert.Equal(side, row.Length));
    }

    [Fact]
    public void QrDrawsTheFinderPatternsAndTheDarkModule()
    {
        var symbol = QrEncoder.Encode("finder", 0)!;
        var size = symbol.Length;
        foreach (var (x0, y0) in new[] { (0, 0), (size - 7, 0), (0, size - 7) })
            for (var i = 0; i < 7; i++)
            {
                Assert.True(symbol[y0][x0 + i] && symbol[y0 + 6][x0 + i] && symbol[y0 + i][x0] && symbol[y0 + i][x0 + 6]);
                Assert.True(symbol[y0 + 3][x0 + 3]);
            }
        Assert.True(symbol[size - 8][8], "the dark module beside the bottom-left finder");
    }

    [Fact]
    public void QrRejectsAValueNoVersionHolds() => Assert.Null(QrEncoder.Encode(new string('a', 3000), 3));

    [Theory]
    [InlineData("", 10)]
    [InlineData("123456", 10)]
    [InlineData("EXP\tLOT\r2020-03-04\t123ABC", 20)]
    [InlineData("A value of fifty characters for a 32 module symbol!", 32)]
    public void DataMatrixTakesTheSmallestSquareThatHoldsTheValue(string value, int side)
    {
        var symbol = DataMatrixEncoder.Encode(value)!;
        Assert.Equal(side, symbol.Length);
        // The finder: the left column and the bottom row solid; the clock: the top row and right column alternate.
        for (var i = 0; i < side; i++)
        {
            Assert.True(symbol[i][0] && symbol[side - 1][i]);
            Assert.Equal(i % 2 == 0, symbol[0][i]);
            Assert.Equal(i % 2 == 1, symbol[i][side - 1]);
        }
    }
}
