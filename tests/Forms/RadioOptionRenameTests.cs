using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Core;
using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A radio option is read with its name and renamed in place: its /Opt entry, the on-state of its
/// widget and, when it is the option chosen, the group's value follow the new name.</summary>
public sealed class RadioOptionRenameTests
{
    private static Document Group(out RadioButtonOptionField first)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        var group = new RadioButtonField(page) { PartialName = "choice" };
        first = new RadioButtonOptionField(page, new Rectangle(40, 650, 60, 670)) { OptionName = "Item1" };
        group.Add(first);
        group.Add(new RadioButtonOptionField(page, new Rectangle(70, 650, 90, 670)) { OptionName = "Item2" });
        doc.Form.Add(group);
        return doc;
    }

    private static Document Reloaded(Document doc) => new(new MemoryStream(doc.ToArray()));

    [Fact]
    public void TheOptionsOfALoadedGroupAreReadWithTheirNames()
    {
        using var doc = Reloaded(Group(out _));
        Assert.Equal(new[] { "Item1", "Item2" }, doc.Form.Fields.OfType<RadioButtonOptionField>().Select(o => o.OptionName));
    }

    [Fact]
    public void ARenamedOptionOfALoadedGroupKeepsItsNewName()
    {
        using var doc = Reloaded(Group(out _));
        var option = doc.Form.Fields.OfType<RadioButtonOptionField>().First();
        option.OptionName = "Renamed";
        Assert.Equal("Renamed", option.OptionName);

        using var saved = Reloaded(doc);
        var options = saved.Form.Fields.OfType<RadioButtonOptionField>().ToList();
        Assert.Equal(new[] { "Renamed", "Item2" }, options.Select(o => o.OptionName));
        var states = options[0].Dict.Get("AP") is PdfDictionary ap && ap.Get("N") is PdfDictionary normal ? normal.Keys.ToList() : null;
        Assert.Contains("Renamed", states ?? saved.Pages[1].Annotations[1].Dict.Keys.ToList());
    }

    [Fact]
    public void AnOptionRenamedAfterItWasAddedIsSavedUnderItsNewName()
    {
        var doc = Group(out var first);
        first.OptionName = "Renamed";
        using var saved = Reloaded(doc);
        Assert.Equal(new[] { "Renamed", "Item2" }, saved.Form.Fields.OfType<RadioButtonOptionField>().Select(o => o.OptionName));
    }

    [Fact]
    public void AnOptionsRectangleCanBeSet()
    {
        var option = new RadioButtonOptionField { Rect = new Rectangle(10, 20, 30, 40) };
        Assert.Equal((10, 20, 30, 40), (option.Rect!.LLX, option.Rect.LLY, option.Rect.URX, option.Rect.URY));
    }
}
