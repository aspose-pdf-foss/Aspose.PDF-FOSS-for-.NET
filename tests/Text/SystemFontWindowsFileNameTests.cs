using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>The Windows font file a font name a PDF does not embed leads to: the file of the named style,
/// however the name spells the family.</summary>
public class SystemFontWindowsFileNameTests
{
    [Theory]
    // The PDF's spelling of the family, without its space, in each style: the bold, italic and bold
    // italic names found no file of their own and were drawn in the regular face.
    [InlineData("SegoeUI", "segoeui.ttf")]
    [InlineData("SegoeUI-Bold", "segoeuib.ttf")]
    [InlineData("SegoeUI-Italic", "segoeuii.ttf")]
    [InlineData("SegoeUI-BoldItalic", "segoeuiz.ttf")]
    [InlineData("SegoeUI,Bold", "segoeuib.ttf")]
    [InlineData("MalgunGothic", "malgun.ttf")]
    // The face's own spelling, and the spellings the table already knew, resolve as before.
    [InlineData("Segoe UI Bold", "segoeuib.ttf")]
    [InlineData("TrebuchetMS-Italic", "trebucit.ttf")]
    [InlineData("ComicSansMS-Bold", "comicbd.ttf")]
    [InlineData("PalatinoLinotype-BoldItalic", "palabi.ttf")]
    [InlineData("MS-UI-Gothic", "msgothic.ttc")]
    [InlineData("SimSun-ExtB", "simsunb.ttf")]
    public void AFontNameLeadsToTheWindowsFileOfItsStyle(string baseFont, string file)
    {
        // The file chosen, not a face installed: the test holds where the Windows fonts are absent.
        var (_, family, bold, italic) = SystemFontResolver.MapFontName(baseFont);
        Assert.Equal(file, SystemFontResolver.WindowsShortFileName(family, bold, italic));
    }
}
