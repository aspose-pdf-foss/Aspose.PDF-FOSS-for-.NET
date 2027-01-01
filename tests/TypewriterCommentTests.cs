using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.Operators;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A typewriter comment is text typed onto the page: given an appearance, it breaks only where it was
/// broken, and a box its text overruns grows to the right to hold the line. Its intent is read under the
/// name the specification gives it and under the one viewers write.</summary>
public sealed class TypewriterCommentTests
{
    private const string Text = "This is a text comment";

    private static FreeTextAnnotation Comment(string? intentName)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        var comment = new FreeTextAnnotation(page, new Rectangle(100, 700, 150, 716), new DefaultAppearance("Courier", 12, System.Drawing.Color.Black))
        {
            Contents = Text,
        };
        if (intentName is not null) comment.Dict.Set("IT", new PdfName(intentName));
        return comment;
    }

    [Theory]
    [InlineData("FreeTextTypewriter")]
    [InlineData("FreeTextTypeWriter")]
    public void TheIntentIsReadUnderBothSpellings(string name) =>
        Assert.Equal(FreeTextIntent.FreeTextTypeWriter, Comment(name).Intent);

    [Fact]
    public void ATypewriterCommentStaysOnItsLineAndItsBoxGrowsToHoldIt()
    {
        var comment = Comment("FreeTextTypewriter");
        comment.SynthesiseMissingAppearance();
        Assert.Equal(new[] { Text }, comment.NormalAppearance!.Contents.OfType<ShowText>().Select(t => t.Text));
        Assert.Equal(100, comment.Rect!.LLX, 3);
        // Twenty-two characters of Courier at 12 pt are 158.4 pt wide.
        Assert.True(comment.Rect.Width >= 158.4, $"box {comment.Rect}");
    }

    [Fact]
    public void ATextBoxStillWrapsInsideItsBox()
    {
        var box = Comment(null);
        box.SynthesiseMissingAppearance();
        Assert.True(box.NormalAppearance!.Contents.OfType<ShowText>().Count() > 1);
        Assert.Equal(50, box.Rect!.Width, 3);
    }
}
