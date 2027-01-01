using System.IO;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>Text written straight into the head element belongs to the body: the parser closes the head at it.</summary>
public class HtmlToPdfHeadTextTests
{
    private static string PageText(string html)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        using var back = new Document(saved);
        var absorber = new TextAbsorber();
        back.Pages.Accept(absorber);
        return absorber.Text;
    }

    [Theory]
    [InlineData("<html><head> Leading words</head><body>closing words</body></html>")]
    [InlineData("<HTML><Head> Leading words</Head><Body style=\"background-color:Silver; margin:0;\">closing words</Body></HTML>")]
    [InlineData("<html><head><meta charset=\"utf-8\">Leading words</head><body>closing words</body></html>")]
    public void TextInTheHeadIsDrawnBeforeTheBodysOwn(string html)
    {
        var text = PageText(html);
        var leading = text.IndexOf("Leading words", System.StringComparison.Ordinal);
        var closing = text.IndexOf("closing words", System.StringComparison.Ordinal);
        Assert.True(leading >= 0, "the text written into the head is missing: " + text);
        Assert.True(closing > leading, "the body's own text does not follow it: " + text);
    }

    [Fact]
    public void TheTitleAndTheSheetStayOutOfThePage()
    {
        var text = PageText("<html><head><title>Window title</title><style>p { color: red; }</style></head>"
            + "<body><p>closing words</p></body></html>");
        Assert.DoesNotContain("Window title", text);
        Assert.DoesNotContain("color", text);
        Assert.Contains("closing words", text);
    }
}
