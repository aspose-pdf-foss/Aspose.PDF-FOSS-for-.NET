using System.Text;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>What Windows asks of a TrueType file before it loads it as a face, which a program embedded in a PDF need
/// not meet: the version number at its start, its Unicode map listed for the Windows platform, and - for a word
/// processor choosing a face for Latin text - the coverage stated in OS/2.</summary>
public class TrueTypeForWindowsTests
{
    // An sfnt's directory, a cmap's header and record, and the places in OS/2 the tests read.
    private const int Directory = 12, Entry = 16, CmapHeader = 4, CmapRecord = 8, UnicodeRangesAt = 42;
    private const uint FileSum = 0xB1B0AFBA;

    private static int U16(byte[] b, int o) => (b[o] << 8) | b[o + 1];
    private static int U32(byte[] b, int o) => (U16(b, o) << 16) | U16(b, o + 2);

    private static (int Offset, int Length) Table(byte[] sfnt, string tag)
    {
        for (var i = 0; i < U16(sfnt, 4); i++)
            if (Encoding.ASCII.GetString(sfnt, Directory + i * Entry, 4) == tag)
                return (U32(sfnt, Directory + i * Entry + 8), U32(sfnt, Directory + i * Entry + 12));
        throw new InvalidOperationException("no table " + tag);
    }

    private static uint Sum(byte[] file)
    {
        uint sum = 0;
        for (var i = 0; i < file.Length; i++) sum = unchecked(sum + ((uint)file[i] << (24 - 8 * (i % 4))));
        return sum;
    }

    [Fact]
    public void AFileUnderTheAppleTagIsWrittenUnderTheVersionNumber()
    {
        var apple = PdfBuilder.BuildMinimalTrueTypeFont();
        Encoding.ASCII.GetBytes("true").CopyTo(apple, 0);
        var file = CffToTrueType.UnderTheTrueTypeVersion(apple);
        Assert.Equal(new byte[] { 0, 1, 0, 0 }, file.Take(4).ToArray());
        Assert.Equal(FileSum, Sum(file));
        // the tables are the same ones
        var (was, length) = Table(apple, "glyf");
        Assert.Equal(apple.Skip(was).Take(length), file.Skip(Table(file, "glyf").Offset).Take(length));
        // a file already under the number is left as it is
        var plain = PdfBuilder.BuildMinimalTrueTypeFont();
        Assert.Same(plain, CffToTrueType.UnderTheTrueTypeVersion(plain));
    }

    [Fact]
    public void AUnicodeMapListedForTheUnicodePlatformAloneIsListedForWindowsToo()
    {
        var font = PdfBuilder.BuildMinimalTrueTypeFont();
        // a file listing its map for Windows keeps its table
        Assert.Same(font, CffToTrueType.WithAWindowsCharacterMap(font));
        var cmap = Table(font, "cmap").Offset;
        Assert.Equal(1, U16(font, cmap + 2));
        // the same map listed for the Unicode platform (0), basic plane (3)
        (font[cmap + CmapHeader + 1], font[cmap + CmapHeader + 3]) = (0, 3);
        var file = CffToTrueType.WithAWindowsCharacterMap(font);
        var table = Table(file, "cmap").Offset;
        Assert.Equal(2, U16(file, table + 2));
        var second = table + CmapHeader + CmapRecord;
        Assert.Equal((3, 1), (U16(file, second), U16(file, second + 2)));
        // both records lead to the one map, moved down by the record added
        Assert.Equal(U32(file, table + CmapHeader + 4), U32(file, second + 4));
        Assert.Equal(U32(font, cmap + CmapHeader + 4) + CmapRecord, U32(file, second + 4));
        Assert.Equal(FileSum, Sum(file));
    }

    [Fact]
    public void AFaceOfLatinLettersThatStatesNoCoverageStatesBasicLatin()
    {
        var font = PdfBuilder.BuildMinimalTrueTypeFont();
        var os2 = Table(font, "OS/2").Offset;
        Assert.All(Enumerable.Range(os2 + UnicodeRangesAt, 16), i => Assert.Equal(0, font[i]));
        var file = CffToTrueType.StatingLatinCoverage(font);
        Assert.Equal(1, U32(file, Table(file, "OS/2").Offset + UnicodeRangesAt));
        Assert.Equal(FileSum, Sum(file));
        // a face that states its own coverage keeps it
        Assert.Same(file, CffToTrueType.StatingLatinCoverage(file));
    }
}
