using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A data grid on a sheet of its own face, painted by its classes: the header band, its links' ink, the striped rows.</summary>
public class HtmlToPdfGridClassPaintTests
{
    // The grid of a widget library: the header section and its cells carry the band's fill, the cells' links are
    // white by a link rule, the alternate rows are tinted - under a body face and size of the page's own sheet.
    private const string Page = "<html><head><style>.t-icon { background-repeat: no-repeat } "
        + "html, body { font-family: Arial; font-size: 0.9em; } body { margin: 0 } a { color: #0293de } "
        + ".t-header, .t-grid-header { background: #1399e6; } .t-link:link { color: #fff } .t-alt { background-color: #f7f7f7 } "
        + ".t-grid-header .t-header { color: #fff; }</style></head><body><h1>head</h1><a class=\"t-icon\" href=\"x\">R</a>"
        + "<div class=\"t-widget t-grid\"><table cellspacing=\"0\"><thead class=\"t-grid-header\"><tr>"
        + "<th class=\"t-header\"><a class=\"t-link\" href=\"/sort\">Counterparty</a></th><th class=\"t-header\">Product</th></tr></thead>"
        + "<tbody><tr><td>EnLink</td><td>IFERC</td></tr><tr class=\"t-alt\"><td>Twin</td><td>Waha</td></tr></tbody></table></div></body></html>";

    private static string PageContent()
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(Page)), new HtmlLoadOptions());
        var saved = new MemoryStream();
        doc.Save(saved);
        using var reopened = new Document(new MemoryStream(saved.ToArray()));
        var page = reopened.Pages[1];
        var reader = page.Reader;
        var contents = reader.Resolve(page.Dict.Get("Contents"));
        var text = new StringBuilder();
        if (contents is Core.PdfStream s) text.Append(Compat.Latin1.GetString(reader.DecodeStream(s)));
        else if (contents is Core.PdfArray parts)
            foreach (var part in parts)
                if (reader.ResolveStream(part) is { } ps) text.Append(Compat.Latin1.GetString(reader.DecodeStream(ps)));
        return text.ToString();
    }

    [Fact]
    public void TheHeaderBand_AndTheStripedRow_AreFilledByTheirClasses()
    {
        var content = PageContent();
        Assert.Contains("0.075 0.6 0.902 rg", content);
        Assert.Contains("0.969 0.969 0.969 rg", content);
    }

    [Fact]
    public void TheHeaderText_AndItsLink_AreInkedWhiteByTheirRules()
    {
        var content = PageContent();
        Assert.Contains("1 1 1 rg", content);
        Assert.DoesNotContain("0.008 0.576 0.871 rg", content);
    }
}
