using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Facades;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A wrapped text stamp holding a word wider than its width: the word stays whole on a row of its own and
/// runs past the width, and only discretionary hyphenation cuts it, where the row fills. No hyphen is added either
/// way - the stamp shows the characters the caller wrote - where every mode cut the word and ended each piece
/// with one.</summary>
public sealed class TextStampLongWordTests
{
    private const int LongWord = 90;

    /// <summary>The strings the stamp's form shows, in order.</summary>
    private static string[] Shown(TextFormattingOptions.WordWrapMode? mode, bool scale, string text)
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        var stamp = new TextStamp(new FormattedText(text))
        {
            Background = false,
            Scale = scale,
            WordWrap = true,
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextState = { FontSize = 12 },
        };
        if (mode is { } stated) stamp.WordWrapMode = stated;
        page.AddStamp(stamp);
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(saved);
        var form = reopened.Pages[1].Resources.Forms.Cast<XForm>().Single();
        return form.Contents.OfType<ShowText>().Select(op => op.Text).ToArray();
    }

    /// <summary>The horizontal scale the stamp's form sets on its rows.</summary>
    private static double HorizontalScale(bool scale)
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.AddStamp(new TextStamp(new FormattedText(Sentence))
        {
            Background = false,
            Scale = scale,
            WordWrap = true,
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextState = { FontSize = 12 },
        });
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(saved);
        var form = reopened.Pages[1].Resources.Forms.Cast<XForm>().Single();
        return form.Contents.OfType<ConcatenateMatrix>().First().Matrix.A;
    }

    /// <summary>A stamp that is not scaled keeps its rows at their natural size, the long word running past the
    /// width; a scaled one is fitted to the width.</summary>
    [Fact]
    public void OnlyAScaledStampIsFittedToItsWidth()
    {
        Assert.Equal(1, HorizontalScale(scale: false), 6);
        Assert.InRange(HorizontalScale(scale: true), 0.3, 0.5);
    }

    private static readonly string Sentence = "one two " + new string('w', LongWord) + " three four";

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData(TextFormattingOptions.WordWrapMode.ByWords, false)]
    [InlineData(TextFormattingOptions.WordWrapMode.ByWords, true)]
    public void AWordWiderThanTheStampStaysWhole(TextFormattingOptions.WordWrapMode? mode, bool scale)
    {
        var shown = Shown(mode, scale, Sentence);
        Assert.Contains(new string('w', LongWord), shown);
        Assert.DoesNotContain(shown, piece => piece.Contains('-'));
        Assert.Equal(Sentence.Replace(" ", ""), string.Concat(shown).Replace(" ", ""));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiscretionaryHyphenationCutsTheWordWhereTheRowFillsAndAddsNoHyphen(bool scale)
    {
        var shown = Shown(TextFormattingOptions.WordWrapMode.DiscretionaryHyphenation, scale, Sentence);
        Assert.DoesNotContain(new string('w', LongWord), shown);
        Assert.DoesNotContain(shown, piece => piece.Contains('-'));
        Assert.Equal(Sentence.Replace(" ", ""), string.Concat(shown).Replace(" ", ""));
    }

    /// <summary>A stamp of one word past the limit a PDF/A file allows a string: the word is one string in the
    /// stamp, so the conversion finds it and does not claim a file it cannot write.</summary>
    [Fact]
    public void AWordPastTheStringLimitIsOneStringThePdfAConversionRefuses()
    {
        const int pastTheLimit = 32768;
        using var doc = new Document();
        var page = doc.Pages.Add();
        page.AddStamp(new TextStamp(new FormattedText(new string('c', pastTheLimit)))
        {
            Background = false,
            Scale = false,
            WordWrap = true,
            Width = 400,
            TextState = { FontSize = 12 },
        });
        using var log = new MemoryStream();
        Assert.False(doc.Convert(log, PdfFormat.PDF_A_2B, ConvertErrorAction.Delete));
        Assert.Contains("The PDF string object length is larger that allowed by implementation limits",
            System.Text.Encoding.UTF8.GetString(log.ToArray()));
    }
}
