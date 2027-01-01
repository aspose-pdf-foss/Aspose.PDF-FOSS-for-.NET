using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Tests.Redaction;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A line drawn as one text object whose show operators follow each other at the pen: under the
/// adjustment that keeps the rest of the line in place, deleting or replacing one run - a whole operator or a
/// part of an array - leaves every run after it where it stood.</summary>
public sealed class DeleteKeepsTheLineInPlaceTests
{
    private const string Fonts = "<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >>";

    private const string Line =
        "BT /F1 12 Tf 1 0 0 1 100 700 Tm (Head ) Tj (KEY) Tj ( mid ) Tj [(one )(LOCK)( two)] TJ ( tail) Tj ET\n";

    private static double XOf(Document doc, string word)
    {
        var absorber = new TextFragmentAbsorber(word);
        doc.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments.Cast<TextFragment>()).Position!.XIndent;
    }

    private static (Document before, Document after) Edit(string match, string replacement)
    {
        var pdf = RawPage.Build(Line, Fonts);
        var before = new Document(new MemoryStream(pdf));
        var doc = new Document(new MemoryStream(pdf));
        var absorber = new TextFragmentAbsorber(match);
        absorber.TextReplaceOptions.ReplaceAdjustmentAction = TextReplaceOptions.ReplaceAdjustment.None;
        doc.Pages[1].Accept(absorber);
        Assert.Single(absorber.TextFragments.Cast<TextFragment>()).Text = replacement;
        var saved = new MemoryStream();
        doc.Save(saved);
        return (before, new Document(saved));
    }

    [Theory]
    [InlineData("KEY", "")]   // a whole show operator
    [InlineData("LOCK", "")]  // a part of an array
    [InlineData("LOCK", "L")] // a part of an array, replaced by narrower text
    public void TheRunsAfterTheEditStayWhereTheyStood(string match, string replacement)
    {
        var (before, after) = Edit(match, replacement);
        using (before)
        using (after)
        {
            foreach (var word in new[] { "Head", "mid", "one", "two", "tail" })
                Assert.Equal(XOf(before, word), XOf(after, word), 1);
        }
    }
}
