using System.IO;
using System.Linq;
using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A radio group added to a form with its options is listed by those options before the document is
/// saved, as a document opened on the saved file lists it; the group's indexer gives the options too. The form
/// used to list the group alone, so a loop renaming the options found none until the file was read back.</summary>
public class RadioOptionsListedBeforeSaveTests
{
    private static (Document Document, RadioButtonField Group, RadioButtonOptionField[] Options) Build()
    {
        var document = new Document();
        var page = document.Pages.Add();
        var group = new RadioButtonField(page) { Rect = new Rectangle(40, 650, 100, 720), PartialName = "Choice" };
        var options = new[]
        {
            new RadioButtonOptionField { Rect = new Rectangle(40, 650, 60, 670), OptionName = "Item1" },
            new RadioButtonOptionField { Rect = new Rectangle(70, 650, 90, 670), OptionName = "Item2" },
        };
        foreach (var option in options) group.Add(option);
        document.Form.Add(group);
        return (document, group, options);
    }

    [Fact]
    public void TheFormListsTheOptionsTheCallerAdded()
    {
        var (document, group, options) = Build();
        using (document)
        {
            Assert.Equal(options, document.Form.Fields);
            Assert.Same(options[0], group[1]);
            Assert.Same(options[1], group[2]);
        }
    }

    [Fact]
    public void AnOptionRenamedBeforeTheSaveKeepsItsNewName()
    {
        var (document, _, _) = Build();
        var saved = new MemoryStream();
        using (document)
        {
            foreach (var option in document.Form.Fields.OfType<RadioButtonOptionField>())
                option.OptionName += "_renamed";
            document.Save(saved);
        }
        using var reopened = new Document(new MemoryStream(saved.ToArray()));
        Assert.Equal(new[] { "Item1_renamed", "Item2_renamed" },
            reopened.Form.Fields.OfType<RadioButtonOptionField>().Select(option => option.OptionName));
    }
}
