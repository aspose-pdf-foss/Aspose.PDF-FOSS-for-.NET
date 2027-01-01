using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Core;
using Aspose.Pdf.Forms;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A dynamic XFA form laid out to pages: scripts that test a member of an exclusive group, a long word
/// in a rich text, a row repeated for every record its cells name, a master page field bound to the record, and a
/// caption above a field that grows to hold it.</summary>
public class XfaRenderedLayoutTests
{
    private const string Page = "<pageSet><pageArea name=\"Page\"><medium short=\"612pt\" long=\"792pt\"/>"
        + "<contentArea x=\"36pt\" y=\"36pt\" w=\"540pt\" h=\"700pt\"/></pageArea></pageSet>";

    /// <summary>A dynamic form (NeedsRendering, a notice page) of the template body and the data record given, its
    /// pages laid out by <paramref name="pageSet"/> where given.</summary>
    private static byte[] BuildForm(string body, string record, string pageSet = Page)
    {
        var template = "<template xmlns=\"http://www.xfa.org/schema/xfa-template/2.8/\"><subform name=\"form1\" layout=\"tb\">"
            + pageSet + body + "</subform></template>";
        var datasets = "<xfa:datasets xmlns:xfa=\"http://www.xfa.org/schema/xfa-data/1.0/\"><xfa:data><form1>" + record
            + "</form1></xfa:data></xfa:datasets>";
        const string content = "BT /F1 12 Tf 72 700 Td (Please wait...) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R /NeedsRendering true /AcroForm 6 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Fields [] /XFA [(template) 7 0 R (datasets) 8 0 R] >>",
            $"<< /Length {Encoding.UTF8.GetByteCount(template)} >>\nstream\n{template}\nendstream",
            $"<< /Length {Encoding.UTF8.GetByteCount(datasets)} >>\nstream\n{datasets}\nendstream",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.UTF8.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static Document Standard(byte[] form)
    {
        var saved = new MemoryStream();
        using (var doc = new Document(new MemoryStream(form)))
        {
            doc.Form.Type = FormType.Standard;
            doc.Save(saved);
        }
        saved.Position = 0;
        return new Document(saved);
    }

    private static string Text(Document doc)
    {
        var absorber = new TextAbsorber();
        doc.Pages.Accept(absorber);
        return absorber.Text;
    }

    private static string Section(string name, string text, string member, string value) =>
        $"<subform name=\"{name}\" layout=\"tb\"><draw w=\"300pt\" h=\"20pt\"><value><text>{text}</text></value></draw>"
        + "<calculate><script contentType=\"application/x-javascript\">"
        + $"if (choices.pick.{member}.rawValue == {value}) {{ this.presence = \"visible\"; }} else {{ this.presence = \"hidden\"; }}"
        + "</script></calculate></subform>";

    [Fact]
    public void ASectionAScriptHidesByTheChosenMemberOfAGroupIsNotLaidOut()
    {
        const string group = "<subform name=\"choices\" layout=\"tb\"><exclGroup name=\"pick\" layout=\"tb\">"
            + "<field name=\"optA\" w=\"100pt\" h=\"12pt\"><ui><checkButton shape=\"round\"/></ui><items><text>1</text></items></field>"
            + "<field name=\"optB\" w=\"100pt\" h=\"12pt\"><ui><checkButton shape=\"round\"/></ui><items><text>2</text></items></field>"
            + "</exclGroup></subform>";
        using var doc = Standard(BuildForm(group + Section("sectionA", "SECTION ALPHA", "optA", "1") + Section("sectionB", "SECTION BETA", "optB", "2"),
            "<choices><pick>2</pick></choices>"));

        var text = Text(doc);
        Assert.Contains("SECTION BETA", text);
        Assert.DoesNotContain("SECTION ALPHA", text);
    }

    [Fact]
    public void ALongWordOfARichTextBreaksInsideItsBox()
    {
        const string draw = "<subform name=\"cells\" layout=\"tb\"><draw name=\"head\" w=\"50pt\" h=\"40pt\"><value><exData contentType=\"text/html\">"
            + "<body xmlns=\"http://www.w3.org/1999/xhtml\"><p>12. Auto Reimbursements</p></body></exData></value></draw></subform>";
        using var doc = Standard(BuildForm(draw, ""));

        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        var fragments = absorber.TextFragments.Cast<TextFragment>().Where(f => f.Text.Trim().Length > 0).ToList();
        Assert.NotEmpty(fragments);
        foreach (var f in fragments)
            Assert.True(f.Rectangle!.URX <= 36 + 50 + 1, $"'{f.Text}' runs to {f.Rectangle.URX:0.#}, past the box");
    }

    /// <summary>A table whose row binds no data of its own and repeats, its read-only cells each bound to every
    /// record of a list ("$.Holders.Contact[*].Name"), followed by a closing line.</summary>
    private static byte[] HoldersForm(int records)
    {
        const string body = "<subform name=\"holders\" layout=\"tb\" w=\"540pt\"><bind match=\"none\"/>"
            + "<subform name=\"table\" layout=\"table\" columnWidths=\"300pt 100pt\"><bind match=\"none\"/>"
            + "<subform name=\"Row1\" layout=\"row\"><bind match=\"none\"/><occur max=\"-1\"/>"
            + "<field name=\"HolderName\" minH=\"16pt\" access=\"readOnly\"><ui><textEdit/></ui>"
            + "<bind match=\"dataRef\" ref=\"$.Holders.Contact[*].Name\"/></field>"
            + "<field name=\"HolderId\" minH=\"16pt\" access=\"readOnly\"><ui><textEdit/></ui>"
            + "<bind match=\"dataRef\" ref=\"$.Holders.Contact[*].Id\"/></field>"
            + "</subform></subform></subform>"
            + "<draw name=\"closing\" w=\"300pt\" h=\"20pt\"><value><text>END OF HOLDERS</text></value></draw>";
        var record = "<Holders>" + string.Concat(Enumerable.Range(1, records)
            .Select(i => $"<Contact><Id>{9000 + i}</Id><Name>Holder {i}</Name></Contact>")) + "</Holders>";
        return BuildForm(body, record);
    }

    /// <summary>The converted field of the given value: its page and its top.</summary>
    private static (int Page, double Top) FieldSeat(Document doc, string value)
    {
        var field = doc.Form.Fields.FirstOrDefault(f => f.Value == value);
        return field?.Rect is null ? (0, 0) : (field.PageIndex, field.Rect.URY);
    }

    /// <summary>The page and top of a text of the page.</summary>
    private static (int Page, double Top) TextSeat(Document doc, string text)
    {
        for (var p = 1; p <= doc.Pages.Count; p++)
        {
            var absorber = new TextFragmentAbsorber(text);
            doc.Pages[p].Accept(absorber);
            if (absorber.TextFragments.Count > 0) return (p, absorber.TextFragments[1].Rectangle!.URY);
        }
        return (0, 0);
    }

    [Fact]
    public void ARepeatingRowWhoseCellsReferenceEveryRecordIsDrawnOncePerRecordOneUnderAnother()
    {
        using var doc = Standard(HoldersForm(5));

        var ids = Enumerable.Range(1, 5).Select(i => FieldSeat(doc, $"{9000 + i}")).ToList();
        var names = Enumerable.Range(1, 5).Select(i => FieldSeat(doc, $"Holder {i}")).ToList();
        Assert.All(ids.Concat(names), s => Assert.Equal(1, s.Page));
        for (var i = 1; i < ids.Count; i++)
        {
            Assert.True(ids[i].Top <= ids[i - 1].Top - 16 + 0.01, $"row {i + 1} is not under row {i}");
            Assert.Equal(ids[i].Top, names[i].Top, 2);
        }
        var closing = TextSeat(doc, "END OF HOLDERS");
        Assert.Equal(1, closing.Page);
        Assert.True(closing.Top < ids[^1].Top - 16 + 1, "the closing line is not pushed down under the last row");
    }

    [Fact]
    public void RowsOfEveryRecordThatFillThePageGoOnOntoTheNext()
    {
        using var doc = Standard(HoldersForm(60));

        Assert.Equal(2, doc.Pages.Count);
        var ids = Enumerable.Range(1, 60).Select(i => FieldSeat(doc, $"{9000 + i}")).ToList();
        Assert.All(ids, s => Assert.NotEqual(0, s.Page));
        Assert.Equal(1, ids[0].Page);
        Assert.Equal(2, ids[^1].Page);
        Assert.Equal(2, TextSeat(doc, "END OF HOLDERS").Page);
    }

    [Fact]
    public void AFieldOfThePageFooterBoundToARecordValueItsPicturesDoNotParseShowsTheValue()
    {
        const string pageSet = "<pageSet><pageArea name=\"Page\"><medium short=\"612pt\" long=\"792pt\"/>"
            + "<subform name=\"footer\" layout=\"tb\" x=\"36pt\" y=\"740pt\"><bind match=\"none\"/>"
            + "<field name=\"printed\" w=\"200pt\" h=\"18pt\" access=\"readOnly\"><ui><textEdit/></ui>"
            + "<caption reserve=\"60pt\" placement=\"right\"><value><text>Printed on</text></value></caption>"
            + "<calculate override=\"error\"/>"
            + "<bind match=\"dataRef\" ref=\"$.Stamp\"><picture>time{HH:MM} date{DD/MM/YY}</picture></bind>"
            + "<format><picture> date{DD/MM/YY} time{HH:MM}</picture></format></field></subform>"
            + "<contentArea x=\"36pt\" y=\"36pt\" w=\"540pt\" h=\"680pt\"/></pageArea></pageSet>";
        const string body = "<subform name=\"main\" layout=\"tb\" w=\"540pt\"><bind match=\"none\"/>"
            + "<draw w=\"300pt\" h=\"20pt\"><value><text>BODY</text></value></draw></subform>";
        using var doc = Standard(BuildForm(body, "<Stamp>24/07/2023  14:50</Stamp>", pageSet));

        Assert.Contains("Printed on", Text(doc));
        Assert.Equal(1, FieldSeat(doc, "24/07/2023  14:50").Page);
    }

    [Fact]
    public void ATopCaptionWiderThanItsGrowableFieldIsNotOverprintedByTheValue()
    {
        const string body = "<subform name=\"owner\" w=\"540pt\" h=\"60pt\"><bind match=\"none\"/>"
            + "<field name=\"ownerType\" x=\"100pt\" y=\"10pt\" minW=\"40pt\" minH=\"28pt\" access=\"readOnly\"><ui><textEdit multiLine=\"1\"/></ui>"
            + "<font typeface=\"Arial\"/><margin topInset=\"1mm\" bottomInset=\"1mm\" leftInset=\"1mm\" rightInset=\"1mm\"/>"
            + "<para vAlign=\"middle\" hAlign=\"right\"/>"
            + "<caption reserve=\"10.5pt\" placement=\"top\"><para vAlign=\"middle\" hAlign=\"right\"/>"
            + "<value><text>Type of the owner</text></value><font typeface=\"Arial\" weight=\"bold\"/></caption>"
            + "<bind match=\"dataRef\" ref=\"$.Owner.Type\"/></field></subform>";
        using var doc = Standard(BuildForm(body, "<Owner><Type>Firm</Type></Owner>"));

        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        var caption = absorber.TextFragments.Cast<TextFragment>().Where(f => f.Text.Trim().Length > 0).ToList();
        Assert.Equal("Type of the owner", string.Join(" ", caption.Select(f => f.Text.Trim())));
        Assert.Single(caption.Select(f => Math.Round(f.Rectangle!.LLY)).Distinct());
        var value = doc.Form.Fields.Single(f => f.Value == "Firm").Rect!;
        Assert.All(caption, c => Assert.True(value.URY <= c.Rectangle!.LLY + 0.5,
            $"the value (top {value.URY:0.#}) overprints the caption line '{c.Text}' (bottom {c.Rectangle.LLY:0.#})"));
        Assert.True(value.Width >= caption.Max(c => c.Rectangle!.Width) - 1, "the value is narrower than its caption's line");
    }
}
