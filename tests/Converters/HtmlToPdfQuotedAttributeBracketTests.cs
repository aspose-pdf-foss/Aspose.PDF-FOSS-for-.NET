using System.IO;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>An angle bracket inside a quoted attribute value ends no tag: a server template's tag left in a link's
/// address stays the address, and nothing of the tag is laid out as text.</summary>
public class HtmlToPdfQuotedAttributeBracketTests
{
    private static string TextOf(string html)
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());
        var absorber = new TextAbsorber();
        doc.Pages.Accept(absorber);
        return absorber.Text;
    }

    [Fact]
    public void ATemplateTagInAQuotedAddressIsNoText()
    {
        var text = TextOf("<!DOCTYPE html><html><head><link href='<wps:urlFindInTheme file=\"Portal.ico\"/>' rel=\"shortcut icon\" type=\"image/x-icon\" /></head>"
                          + "<body><p title=\"a > b\">Body text</p></body></html>");
        Assert.Contains("Body text", text);
        Assert.DoesNotContain("shortcut", text);
        Assert.DoesNotContain("a > b", text);
    }

    [Fact]
    public void AQuoteNeverClosedInItsTagLeavesTheMarkupAsItIs()
    {
        // (the quote after href closes only inside the next tag's class: no value is read across the two)
        var text = TextOf("<!DOCTYPE html><html><body><p><a href=\"x>first</a> <b class=\"y\">second</b></p><p>third</p></body></html>");
        Assert.Contains("third", text);
    }
}
