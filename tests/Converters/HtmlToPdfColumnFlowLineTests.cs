using System;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>Lines and block margins of a page the column formatter lays out (it holds a flex row).</summary>
public class HtmlToPdfColumnFlowLineTests
{
    private const double LinePt = 11.25;   // a 10 pt Arial line of the page below

    private static Document Load(string body)
    {
        var html = "<!DOCTYPE html><html><head><style>"
            + "body { font-family: Arial; font-size: 10pt; margin: 0 } .row { display: flex } .row div { width: 50% }"
            + ".narrow { width: 150pt } .wide { width: 400pt } p { margin: 0 } p.a { margin-bottom: 10pt } p.b { margin-top: 15pt }"
            + "</style></head><body><div class=\"row\"><div>Left</div><div>Right</div></div>" + body
            + "<div class=\"narrow\"><p>Closing words.</p></div></body></html>";
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());
        var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static double Baseline(Document doc, string text)
    {
        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        var fragment = absorber.TextFragments!.Cast<TextFragment>().FirstOrDefault(f => f.Text.Contains(text, StringComparison.Ordinal));
        Assert.True(fragment is not null, "the page shows '" + text + "'");
        return (fragment!.BaselinePosition ?? fragment.Position)!.YIndent;
    }

    [Fact]
    public void ALineBreaksAfterAHyphenInsideAWord()
    {
        using var doc = Load("<div class=\"narrow\"><p>See the page at alpha-beta-gamma-delta-epsilon-zeta-eta-theta for more.</p></div>");
        var first = Baseline(doc, "See the page");
        Assert.Equal(first, Baseline(doc, "alpha-beta-"), 1);
        Assert.Equal(first - LinePt, Baseline(doc, "gamma-delta-"), 1);
        Assert.Equal(first - 2 * LinePt, Baseline(doc, "theta for more"), 1);
    }

    [Fact]
    public void ALineBreaksAfterAHyphenBetweenDigits()
    {
        using var doc = Load("<div class=\"narrow\"><p>Call 1-800-243-1574-0000-1111-2222-3333-4444 now.</p></div>");
        var first = Baseline(doc, "Call 1-800-");
        Assert.Equal(first - LinePt, Baseline(doc, "2222-3333-4444 now"), 1);
    }

    [Fact]
    public void AHyphenatedWordThatFitsStaysOnItsLine()
    {
        using var doc = Load("<div class=\"wide\"><p>See the page at alpha-beta-gamma-delta-epsilon-zeta-eta-theta for more.</p></div>");
        Assert.Equal(Baseline(doc, "See the page"), Baseline(doc, "for more"), 1);
    }

    [Fact]
    public void ALastChildsBottomMarginCollapsesThroughItsWrapper()
    {
        // the paragraph closing one pair of wrappers and the one opening the next stand the larger margin apart
        using var doc = Load("<div><div><p class=\"a\">First block</p></div></div><div><div><p class=\"b\">Second block</p></div></div>");
        Assert.Equal(LinePt + 15, Baseline(doc, "First block") - Baseline(doc, "Second block"), 1);
    }

    [Fact]
    public void AWrappersPaddingKeepsTheMarginInside()
    {
        using var doc = Load("<div style=\"padding-bottom: 4pt\"><p class=\"a\">First block</p></div><div><p class=\"b\">Second block</p></div>");
        Assert.Equal(LinePt + 10 + 4 + 15, Baseline(doc, "First block") - Baseline(doc, "Second block"), 1);
    }
}
