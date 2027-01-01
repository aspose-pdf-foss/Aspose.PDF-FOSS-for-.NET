using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Facades;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A text stamp of several lines whose text alignment is justified stretches its lines to the width of
/// the widest one by the gaps between their words - every line but the last, and the last as well when it is
/// fully justified; any other alignment adds no word spacing.</summary>
public sealed class JustifiedTextStampTests
{
    /// <summary>The word spacings the stamp's form sets, in the order its rows are shown.</summary>
    private static double[] WordSpacings(HorizontalAlignment alignment)
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        var text = new FormattedText();
        text.AddNewLineText("Stamp text with");
        text.AddNewLineText("multiple lines");
        text.AddNewLineText("that are not aligned");
        page.AddStamp(new TextStamp(text)
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = alignment,
        });
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(saved);
        var form = reopened.Pages[1].Resources.Forms.Cast<XForm>().Single();
        return form.Contents.OfType<SetWordSpacing>().Select(op => op.WordSpacing).ToArray();
    }

    [Fact]
    public void AJustifiedStampStretchesEveryLineButTheLast()
    {
        var spacings = WordSpacings(HorizontalAlignment.Justify);
        Assert.Equal(3, spacings.Length);
        // The third line is the widest: the first two are stretched to it, each by its own share.
        Assert.True(spacings[0] > 0.5 && spacings[1] > 0.5, string.Join(" ", spacings));
        Assert.Equal(0, spacings[2], 3);
    }

    [Fact]
    public void AFullyJustifiedStampOfTheSameLinesStretchesTheSameOnes()
    {
        // (its last line is its widest, so there is nothing to add to it)
        var spacings = WordSpacings(HorizontalAlignment.FullJustify);
        Assert.Equal(3, spacings.Length);
        Assert.True(spacings[0] > 0.5 && spacings[1] > 0.5, string.Join(" ", spacings));
    }

    [Fact]
    public void AnyOtherAlignmentAddsNoWordSpacing() =>
        Assert.Empty(WordSpacings(HorizontalAlignment.Center));
}
