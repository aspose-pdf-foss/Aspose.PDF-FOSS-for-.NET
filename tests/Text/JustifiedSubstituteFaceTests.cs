using Aspose.Pdf;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A justified paragraph in a face the page cannot show - a name no core face stands for and no
/// font program carries - is drawn in the core face the name maps to, and is measured in it too, so its
/// wrapped lines reach the box's right edge.</summary>
public sealed class JustifiedSubstituteFaceTests
{
    private const double Left = 25;
    private const double Width = 300;
    private const float Size = 8;
    private const string Text = "The ferry is a small wooden vessel which used to carry the farmers with their carts and cattle. It made a slower crossing than the old stone bridge upstream and had to wait for calm weather on most of the winter mornings.";

    [Fact]
    public void EveryWrappedLineReachesTheBoxsRightEdge()
    {
        var lines = Lines();
        Assert.True(lines.Count >= 3);
        var measurer = TextPaginator.CreateMeasurer("Helvetica", Size, null);
        for (var i = 0; i < lines.Count - 1; i++)
        {
            var (text, tw) = lines[i];
            var ink = text.TrimEnd();
            Assert.Equal(Width, measurer(ink) + tw * ink.Count(c => c == ' '), 1);
        }
    }

    /// <summary>Each shown line's text with the word spacing in force when it was shown.</summary>
    private static List<(string Text, double Tw)> Lines()
    {
        using var doc = new Document();
        var page = doc.Pages.Add();
        var fragment = new TextFragment(Text);
        fragment.TextState.FontName = "Unshown Sans";
        fragment.TextState.FontSize = Size;
        var paragraph = new TextParagraph
        {
            HorizontalAlignment = HorizontalAlignment.Justify,
            Rectangle = new Rectangle(Left, 500, Left + Width, 700),
            FormattingOptions = { WrapMode = TextFormattingOptions.WordWrapMode.ByWords },
        };
        paragraph.AppendLine(fragment);
        new TextBuilder(page).AppendParagraph(paragraph);
        using var reopened = Document.Open(doc.ToArray());
        var lines = new List<(string, double)>();
        double tw = 0;
        foreach (var op in reopened.Pages[1].Contents)
        {
            switch (op)
            {
                case SetWordSpacing w: tw = w.WordSpacing; break;
                case ShowText s when s.Text.Trim().Length > 0: lines.Add((s.Text, tw)); break;
            }
        }
        return lines;
    }
}
