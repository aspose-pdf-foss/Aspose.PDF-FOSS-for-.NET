using System.Text;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A font's embedded program written as a TrueType file for another kind of document: as the face it is,
/// or as the regular face of a family the caller names.</summary>
public class FontSaveAsTrueTypeTests
{
    private const string Family = "Meadow Carried";

    private static Font FontOf(byte[] pdf, out Document document)
    {
        document = new Document(new MemoryStream(pdf));
        var absorber = new TextFragmentAbsorber();
        document.Pages[1].Accept(absorber);
        return absorber.TextFragments[1].TextState.Font!;
    }

    [Fact]
    public void AnEmbeddedTrueTypeProgramIsWrittenAsATrueTypeFile()
    {
        var font = FontOf(PdfBuilder.BuildWithEmbeddedTrueTypeFont("Hello"), out var document);
        using (document)
        {
            using var file = new MemoryStream();
            Assert.True(font.SaveAsTrueType(file));
            var program = file.ToArray();
            Assert.Equal(new byte[] { 0, 1, 0, 0 }, program.Take(4).ToArray());
            Assert.Contains("cmap", Encoding.ASCII.GetString(program));
        }
    }

    [Fact]
    public void WithAFamilyNamedTheFileIsThatFamilysRegularFace()
    {
        var font = FontOf(PdfBuilder.BuildWithEmbeddedTrueTypeFont("Hello"), out var document);
        using (document)
        {
            using var plain = new MemoryStream();
            using var named = new MemoryStream();
            Assert.True(font.SaveAsTrueType(plain));
            Assert.True(font.SaveAsTrueType(named, Family));
            Assert.DoesNotContain(Family, Encoding.BigEndianUnicode.GetString(plain.ToArray()));
            Assert.Contains(Family, Encoding.BigEndianUnicode.GetString(named.ToArray()));
            // the file's words add up to the sum a TrueType file states of itself
            Assert.Equal(0xB1B0AFBA, Sum(named.ToArray()));
        }
    }

    [Fact]
    public void AFontThatEmbedsNoProgramWritesNothing()
    {
        var font = FontOf(PdfBuilder.BuildWithNamedFont("F1", "Helvetica", "Hello"), out var document);
        using (document)
        {
            using var file = new MemoryStream();
            Assert.False(font.SaveAsTrueType(file));
            Assert.Equal(0, file.Length);
            Assert.Throws<ArgumentNullException>(() => font.SaveAsTrueType(null!));
        }
    }

    private static uint Sum(byte[] file)
    {
        uint sum = 0;
        for (var i = 0; i < file.Length; i += 4)
            for (var k = 0; k < 4; k++)
                sum = unchecked(sum + ((uint)(i + k < file.Length ? file[i + k] : 0) << (24 - 8 * k)));
        return sum;
    }
}
