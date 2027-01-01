using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Forms;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A multiline text box shows the blank lines its value asks for: a value that opens with a line
/// break starts on the second line, whether or not it holds a space anywhere.</summary>
public sealed class MultilineBlankLineTests
{
    /// <summary>The baseline of each word of the field's value, by the word, once the field is flattened.</summary>
    private static Dictionary<string, double> BaselinesOf(string value)
    {
        var document = new Document();
        var page = document.Pages.Add();
        var field = new TextBoxField(page, new Rectangle(60, 640, 236, 700)) { PartialName = "company", Multiline = true };
        document.Form.Add(field, 1);
        field.Value = value;
        field.Flatten();
        using var saved = new MemoryStream();
        document.Save(saved);
        using var reopened = new Document(new MemoryStream(saved.ToArray()));
        var absorber = new TextFragmentAbsorber(new System.Text.RegularExpressions.Regex(@"\S+"), new TextSearchOptions(true));
        reopened.Pages[1].Accept(absorber);
        return absorber.TextFragments.Cast<TextFragment>().ToDictionary(f => f.Text, f => f.Position!.YIndent);
    }

    [Fact]
    public void AValueOpeningWithALineBreakStartsOnTheSecondLine()
    {
        var second = BaselinesOf("first\nsecond")["second"];
        Assert.Equal(second, BaselinesOf("\nWalmart")["Walmart"], 1);
        Assert.Equal(second, BaselinesOf("\r\nWalmart")["Walmart"], 1);
    }

    [Fact]
    public void ABlankLineBetweenTwoLinesIsKept()
    {
        var spaced = BaselinesOf("one\n\nthree");
        var plain = BaselinesOf("one\ntwo\nthree");
        Assert.Equal(plain["three"], spaced["three"], 1);
    }
}
