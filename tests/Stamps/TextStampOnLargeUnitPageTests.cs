using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A page whose unit is two points (/UserUnit 2): a text stamp's font size and margins are points,
/// so a 10 pt page number is drawn at 5 units there - the size it is shown at on every other page - centred
/// on the page and its margin's points above the bottom.</summary>
public sealed class TextStampOnLargeUnitPageTests
{
    private static TextFragment StampedNumber(double userUnit)
    {
        using var doc = new Document();
        var page = doc.Pages.Add(300, 400);
        if (userUnit != 1) page.UserUnit = userUnit;
        page.AddStamp(new TextStamp("7")
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            BottomMargin = 10,
        });
        var saved = new MemoryStream();
        doc.Save(saved);
        var reopened = new Document(saved);
        var absorber = new TextFragmentAbsorber("7");
        reopened.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments.Cast<TextFragment>());
    }

    [Fact]
    public void TheStampIsItsPointSizeOnAPageOfALargerUnit()
    {
        var plain = StampedNumber(1);
        var large = StampedNumber(2);
        // In the page's own units everything a point measures is halved; the centre stays the page's centre.
        Assert.Equal(plain.TextState.FontSize / 2, large.TextState.FontSize, 1);
        Assert.Equal(plain.Rectangle!.LLY / 2, large.Rectangle!.LLY, 0);
        Assert.Equal(150, (large.Rectangle!.LLX + large.Rectangle!.URX) / 2, 0);
    }
}
