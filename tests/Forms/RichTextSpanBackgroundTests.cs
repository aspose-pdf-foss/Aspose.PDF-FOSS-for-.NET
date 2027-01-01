using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A span of a rich text value that states a background-color is drawn on a filled box of that colour:
/// one box behind the span's words on their line, painted before the text object. The colour was read by nothing
/// and the span stood on the field's own ground.</summary>
public class RichTextSpanBackgroundTests
{
    private static string Appearance(string markup)
    {
        using var document = new Document();
        var page = document.Pages.Add();
        var field = new RichTextBoxField(page, new Rectangle(50, 600, 400, 760)) { PartialName = "rich" };
        document.Form.Add(field);
        field.RichTextValue = markup;
        var reader = document.Reader;
        var normal = reader.ResolveStream(reader.ResolveDict(field.Dict.Get("AP"))!.Get("N"))!;
        return Encoding.ASCII.GetString(reader.DecodeStream(normal));
    }

    [Fact]
    public void ASpanWithABackgroundColourStandsOnAFilledBox()
    {
        var content = Appearance("<html><body><p>Plain <span style='background-color: #ff0000;'>on red ground</span> plain</p></body></html>");
        var box = Regex.Match(content, @"1 0 0 rg\s+([\d.]+) ([\d.]+) ([\d.]+) ([\d.]+) re\s+f");
        Assert.True(box.Success, content);
        // One box for the three words of the span, before the text object.
        Assert.Single(Regex.Matches(content, @"\bre\b").Cast<Match>());
        Assert.True(box.Index < content.IndexOf("BT", System.StringComparison.Ordinal), content);
        double Number(int group) => double.Parse(box.Groups[group].Value, CultureInfo.InvariantCulture);
        // It starts where "Plain " ends and is as wide as the span's words, about a line of 12 pt type tall.
        Assert.InRange(Number(1), 30, 36);
        Assert.InRange(Number(3), 70, 80);
        Assert.InRange(Number(4), 12, 15);
    }

    [Fact]
    public void TextWithoutABackgroundDrawsNoBox()
    {
        var content = Appearance("<html><body><p>Plain <span style='color: #0000ff;'>blue</span></p></body></html>");
        Assert.DoesNotContain(" re", content);
    }
}
