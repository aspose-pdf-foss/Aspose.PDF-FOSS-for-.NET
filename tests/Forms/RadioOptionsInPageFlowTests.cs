using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Forms;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>Radio options added to a page's paragraphs are their widgets, of the options' own size, each with
/// its caption beside it: one under the other, or - inline - side by side on one line.</summary>
public sealed class RadioOptionsInPageFlowTests
{
    private static Page Laid(bool inline)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        var group = new RadioButtonField(doc) { PartialName = "YesNo" };
        doc.Form.Add(group, 1);
        foreach (var name in new[] { "YES", "NO" })
        {
            var option = new RadioButtonOptionField { OptionName = name, Width = 12, Height = 12, IsInLineParagraph = inline };
            group.Add(option);
            option.Caption = new TextFragment(name);
            page.Paragraphs.Add(option);
        }
        return new Document(new MemoryStream(doc.ToArray())).Pages[1];
    }

    private static (Rectangle Yes, Rectangle No) Widgets(Page page)
    {
        var widgets = page.Annotations.Select(a => a.Rect!).ToList();
        Assert.Equal(2, widgets.Count);
        Assert.All(widgets, r => Assert.Equal((12, 12), (System.Math.Round(r.Width, 3), System.Math.Round(r.Height, 3))));
        return (widgets[0], widgets[1]);
    }

    private static TextFragment Caption(Page page, string text)
    {
        var absorber = new TextFragmentAbsorber(text);
        page.Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().Single();
    }

    [Fact]
    public void InlineOptionsStandSideBySideEachBeforeItsCaption()
    {
        var page = Laid(inline: true);
        var (yes, no) = Widgets(page);
        Assert.Equal(yes.LLY, no.LLY, 3);
        var yesCaption = Caption(page, "YES").Rectangle!;
        Assert.True(yes.URX < yesCaption.LLX && yesCaption.URX < no.LLX, $"widget {yes}, caption {yesCaption}, next widget {no}");
        Assert.True(Caption(page, "NO").Rectangle!.LLX > no.URX);
    }

    [Fact]
    public void OptionsThatAreNotInlineStandOneUnderTheOther()
    {
        var page = Laid(inline: false);
        var (yes, no) = Widgets(page);
        Assert.Equal(yes.LLX, no.LLX, 3);
        Assert.Equal(yes.LLY, no.URY, 3);
    }
}
