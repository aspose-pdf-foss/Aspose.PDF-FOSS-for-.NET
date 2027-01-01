using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Converters;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A drawing's style rules reach an element through the elements above it - a descendant and a child
/// combinator, as a diagram library's sheet writes them - and a group's opacity holds for all it holds.</summary>
public class SvgStyleRuleTests
{
    private const string Green = "0 1 0 rg";
    private const string Red = "1 0 0 rg";
    private const string Black = "0 0 0 rg";
    private const double Quarter = 0.25;
    private const double Tolerance = 0.01;

    private static Document Converted(string sheet, string body) => SvgToPdfConverter.Convert(Encoding.UTF8.GetBytes(
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"100\"><style>" + sheet + "</style>" + body + "</svg>"));

    private static string Content(string sheet, string body)
    {
        using var doc = Converted(sheet, body);
        var page = doc.Pages[1];
        return page.Reader.Resolve(page.Dict.Get("Contents")) is Core.PdfStream stream
            ? Compat.Latin1.GetString(page.Reader.DecodeStream(stream))
            : "";
    }

    private const string Nested = "<g class=\"a\"><g><rect class=\"b\" width=\"10\" height=\"10\"/></g></g>";
    private const string Child = "<g class=\"a\"><rect class=\"b\" width=\"10\" height=\"10\"/></g>";
    private const string Outside = "<g class=\"a\"/><rect class=\"b\" width=\"10\" height=\"10\"/>";

    [Theory]
    [InlineData(".a .b { fill: #00ff00 }", Nested, true)]
    [InlineData(".a .b { fill: #00ff00 }", Child, true)]
    [InlineData(".a .b { fill: #00ff00 }", Outside, false)]
    [InlineData(".a > .b { fill: #00ff00 }", Child, true)]
    [InlineData(".a>.b { fill: #00ff00 }", Child, true)]
    [InlineData(".a > .b { fill: #00ff00 }", Nested, false)]
    [InlineData("g.a g rect { fill: #00ff00 }", Nested, true)]
    [InlineData("g.a g rect { fill: #00ff00 }", Child, false)]
    [InlineData("svg > .a rect.b { fill: #00ff00 }", Nested, true)]
    [InlineData(".a > { fill: #00ff00 }", Child, false)]
    public void ARuleOfSeveralCompounds_ReachesTheElementUnderTheElementsItNames(string sheet, string body, bool reached)
    {
        var content = Content(sheet, body);
        Assert.Contains(reached ? Green : Black, content);
        Assert.DoesNotContain(reached ? Black : Green, content);
    }

    [Fact]
    public void ARuleOfMoreCompounds_OutweighsALaterRuleOfOne()
    {
        var content = Content(".a .b { fill: #00ff00 } .b { fill: #ff0000 }", Child);
        Assert.Contains(Green, content);
        Assert.DoesNotContain(Red, content);
    }

    [Fact]
    public void AGroupOfNoOpacity_ShowsNothing_WhateverOpacityItsElementsState()
    {
        var content = Content("", "<g opacity=\"0\"><rect opacity=\"0.5\" fill=\"#ff0000\" width=\"10\" height=\"10\"/></g>"
                                  + "<rect fill=\"#00ff00\" x=\"20\" width=\"10\" height=\"10\"/>");
        Assert.DoesNotContain(Red, content);
        Assert.Contains(Green, content);
    }

    [Fact]
    public void AnElementsOwnOpacity_IsUnderThatOfTheGroupsRoundIt()
    {
        using var doc = Converted("", "<g opacity=\"0.5\"><g><rect fill-opacity=\"0.5\" fill=\"#ff0000\" width=\"10\" height=\"10\"/></g></g>");
        var states = Aspose.Pdf.Content.ExtGState.ResolveRawFromPage(doc.Pages[1].Dict, doc.Pages[1].Reader);
        var fills = states.Values.Select(s => s.Get("ca")).OfType<Core.PdfReal>().Select(r => r.Value).ToList();
        Assert.Contains(fills, alpha => System.Math.Abs(alpha - Quarter) < Tolerance);
    }
}
