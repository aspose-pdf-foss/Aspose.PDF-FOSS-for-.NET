using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>An HTML form's controls carry the text of the label that names them (<c>label for</c>) as the field's
/// alternate name, which assistive technology reads and PDF/UA asks every field for, where the fields came out
/// unnamed; and a select of a flow that sets no control line is a combo box of its entries, where it was drawn as
/// its chosen entry's text and left no field.</summary>
public class HtmlToPdfControlLabelTests
{
    private const string Form = """
        <html><head><style>
        fieldset { border: 1px solid #999; padding: 8px }
        ol li { margin: 4px 0 }
        </style></head><body>
        <form><fieldset><legend>A legend</legend><ol>
        <li><label for="in_name">Name: </label><input type="text" id="in_name" name="name" value="Ann"/></li>
        <li><label for="sel_size">Size: </label><select id="sel_size" name="size">
            <option>-- choose --</option><option selected value="m">medium</option><option value="l">large</option></select></li>
        <li><label for="ta_note">Note: </label><textarea id="ta_note" name="note">a few words</textarea></li>
        <li><fieldset><legend>Extras</legend><ul>
            <li><input id="cb_a" name="extra" type="checkbox"><label for="cb_a">Gift wrap</label></li>
            <li><input id="cb_b" name="extra" type="checkbox" checked><label for="cb_b">Express</label></li>
        </ul></fieldset></li>
        </ol></fieldset></form></body></html>
        """;

    private static Document Convert(string html) =>
        new(new MemoryStream(Encoding.UTF8.GetBytes(html)), new HtmlLoadOptions());

    private static Field[] Fields(Document document) => document.Form.Fields.ToArray();

    [Fact]
    public void EveryLabelledControlCarriesItsLabel()
    {
        using var document = Convert(Form);
        var named = Fields(document).ToDictionary(f => f.FullName ?? "", f => f.AlternateName ?? "");
        Assert.Equal("Name", named["name"]);
        Assert.Equal("Note", named["note"]);
        var boxes = Fields(document).OfType<CheckboxField>().Select(f => f.AlternateName ?? "").ToArray();
        Assert.Equal(["Gift wrap", "Express"], boxes);
    }

    [Fact]
    public void ASelectIsAComboBoxOfItsEntriesNamedByItsLabel()
    {
        using var document = Convert(Form);
        var combo = Assert.Single(Fields(document).OfType<ComboBoxField>());
        Assert.Equal("size", combo.FullName);
        Assert.Equal("Size", combo.AlternateName);
        Assert.Equal("medium", combo.Value);
        Assert.Equal(["-- choose --", "medium", "large"], combo.Options.Cast<Option>().Select(o => o.Name).ToArray());
    }

    [Fact]
    public void AControlNoLabelNamesStaysWithoutAnAlternateName()
    {
        using var document = Convert("<html><body><p>Name <input type=\"text\" id=\"x\" name=\"x\"/></p>" +
            "<label for=\"other\">Elsewhere</label></body></html>");
        Assert.Null(Assert.Single(Fields(document)).AlternateName);
    }
}
