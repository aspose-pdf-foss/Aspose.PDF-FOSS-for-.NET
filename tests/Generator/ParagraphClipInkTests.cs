using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>A page paragraph is clipped to a box of its line boxes - and to the ink of its glyphs where a face
/// stands above that box: a script face's capitals are not cut at the line box, while a face that fits keeps
/// the box exactly.</summary>
public sealed class ParagraphClipInkTests
{
    private const double Size = 20;
    private const double LineBoxClipHeight = 23.2; // 1.16 line boxes of a 20 pt line

    /// <summary>The clip rectangle (bottom, height) of a one-line paragraph in <paramref name="face"/>, or null
    /// when the machine has no such face to draw with.</summary>
    private static (double Bottom, double Height)? ClipOf(string face, string text)
    {
        Font font;
        try { font = FontRepository.FindFont(face); }
        catch { return null; }
        if (font?.SourceFontData?.TtfData is null || !string.Equals(font.FontName.Replace(" ", ""), face.Replace(" ", ""), System.StringComparison.OrdinalIgnoreCase))
            return null;
        var doc = new Document();
        var fragment = new TextFragment(text);
        fragment.TextState.Font = font;
        fragment.TextState.FontSize = (float)Size;
        doc.Pages.Add().Paragraphs.Add(fragment);
        using var saved = new Document(new MemoryStream(doc.ToArray()));
        var content = Encoding.GetEncoding("ISO-8859-1").GetString(saved.Pages[1].GetContentStreamBytes()!);
        var clip = Regex.Match(content, @"([\d.]+) ([\d.]+) ([\d.]+) ([\d.]+) re\s+W n");
        Assert.True(clip.Success, content);
        return (double.Parse(clip.Groups[2].Value, CultureInfo.InvariantCulture), double.Parse(clip.Groups[4].Value, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("Segoe Script")]
    [InlineData("Segoe Print")]
    public void AFaceThatStandsAboveItsLineBoxIsClippedAtItsInk(string face)
    {
        if (ClipOf(face, "Signature \u00C1y") is not { } clip) return; // the face is not installed here
        Assert.True(clip.Height > LineBoxClipHeight + 1, $"{face}: clip height {clip.Height}");
    }

    [Fact]
    public void AFaceThatFitsItsLineBoxKeepsTheBox()
    {
        if (ClipOf("Arial", "Signature Áy") is not { } clip) return; // the face is not installed here
        Assert.Equal(LineBoxClipHeight, clip.Height, 3);
    }
}
