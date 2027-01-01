using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>An auto-numbered heading prints the number of every level above it in the style of the heading
/// that numbered that level, and its own level in its own.</summary>
public sealed class HeadingNumberStylesTests
{
    private static string[] Numbered(params (int Level, NumberingStyle Style)[] headings)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        for (var i = 0; i < headings.Length; i++)
            page.Paragraphs.Add(new Heading(headings[i].Level) { Text = "Title" + i, IsAutoSequence = true, Style = headings[i].Style });
        using var saved = new Document(new MemoryStream(doc.ToArray()));
        var absorber = new TextAbsorber();
        saved.Pages[1].Accept(absorber);
        return absorber.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => l.Split(' ')[0]).ToArray();
    }

    [Fact]
    public void ALetteredSubheadingStandsUnderItsNumeralSection()
    {
        var numbers = Numbered(
            (1, NumberingStyle.NumeralsArabic), (2, NumberingStyle.LettersLowercase), (2, NumberingStyle.LettersLowercase),
            (1, NumberingStyle.NumeralsArabic), (2, NumberingStyle.LettersLowercase), (3, NumberingStyle.NumeralsRomanLowercase));
        Assert.Equal(new[] { "1", "1.a", "1.b", "2", "2.a", "2.a.i" }, numbers);
    }

    [Fact]
    public void HeadingsOfOneStyleAreNumberedAsBefore()
    {
        var numbers = Numbered((1, NumberingStyle.LettersLowercase), (2, NumberingStyle.LettersLowercase), (1, NumberingStyle.LettersLowercase), (2, NumberingStyle.LettersLowercase));
        Assert.Equal(new[] { "a", "a.a", "b", "b.a" }, numbers);
    }
}
