using System.IO;
using System.Text;
using Aspose.Pdf.Forms;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A field's calculate script runs as the viewer runs it: the reported value is what the script's
/// event.value ends as, whatever JavaScript the script uses to get there.</summary>
public class FieldCalculateEngineTests
{
    /// <summary>A one-page form of text fields; a field with a script carries it as its /AA/C calculate action,
    /// and <paramref name="documentScript"/> (when given) sits in the catalog's JavaScript name tree.</summary>
    internal static byte[] Form((string Name, string Value, string? Calculate)[] fields, string? documentScript = null, string action = "C")
    {
        using var ms = new MemoryStream();
        var offsets = new List<long>();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        void Obj(int n, string body)
        {
            offsets.Add(ms.Position);
            Write($"{n} 0 obj\n{body}\nendobj\n");
        }
        static string Literal(string s) => "(" + s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)") + ")";
        int first = 6;
        var refs = string.Join(" ", fields.Select((_, i) => $"{first + i} 0 R"));
        Write("%PDF-1.4\n");
        var names = documentScript is null ? "" : " /Names << /JavaScript << /Names [(init) 5 0 R] >> >>";
        Obj(1, $"<< /Type /Catalog /Pages 2 0 R /AcroForm 4 0 R{names} >>");
        Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Obj(3, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [{refs}] >>");
        Obj(4, $"<< /Fields [{refs}] >>");
        Obj(5, $"<< /S /JavaScript /JS {Literal(documentScript ?? "")} >>");
        for (int i = 0; i < fields.Length; i++)
        {
            var (name, value, calculate) = fields[i];
            var aa = calculate is null ? "" : $" /AA << /{action} << /S /JavaScript /JS {Literal(calculate)} >> >>";
            Obj(first + i, $"<< /Type /Annot /Subtype /Widget /FT /Tx /T {Literal(name)} /V {Literal(value)} /Rect [100 {700 - 30 * i} 300 {720 - 30 * i}]{aa} >>");
        }
        var xref = ms.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string? ValueOf(byte[] pdf, string field)
    {
        using var doc = Document.Open(pdf);
        return doc.Form!.FindByName(field)!.Value;
    }

    [Fact]
    public void AScriptThatStripsCurrencyMarksAndConvertsWithNumberComputesTheTotal()
    {
        const string script = "var SUB = Number(this.getField(\"[PC VL FEE]\").valueAsString.replace(\"$\", \"\").replace(\",\", \"\"));\r"
            + "var ADJ = Number(this.getField(\"ADJ\").valueAsString.replace(\"$\", \"\").replace(\",\", \"\"));\r"
            + "var INT = Number(this.getField(\"INT\").valueAsString.replace(\"%\", \"\").replace(\",\", \"\"));\r"
            + "event.value = (SUB + ADJ) + ((SUB + ADJ) * (INT * .01))";
        var pdf = Form(new[] { ("[PC VL FEE]", "$1,000", (string?)null), ("ADJ", "200", null), ("INT", "5%", null), ("TOTAL", "", script) });
        Assert.Equal("1260", ValueOf(pdf, "TOTAL"));
    }

    [Fact]
    public void ABranchingScriptTakesTheBranchTheValuesChoose()
    {
        const string script = "var q = this.getField('Qty').value; var p = this.getField('Price').value;\n"
            + "if (q > 10) { event.value = q * p * 0.9; } else { event.value = q * p; }";
        Assert.Equal("108", ValueOf(Form(new[] { ("Qty", "12", (string?)null), ("Price", "10", null), ("Total", "", script) }), "Total"));
        Assert.Equal("50", ValueOf(Form(new[] { ("Qty", "5", (string?)null), ("Price", "10", null), ("Total", "", script) }), "Total"));
    }

    [Fact]
    public void AScriptCallsAFunctionTheDocumentLevelScriptDefines()
    {
        const string helper = "function sumOf(names) { var s = 0; for (var i = 0; i < names.length; i++) s += AFMakeNumber(getField(names[i]).value) || 0; return s; }";
        var pdf = Form(new[] { ("A", "1.5", (string?)null), ("B", "2.25", null), ("Sum", "", "event.value = sumOf(['A', 'B']);") }, helper);
        Assert.Equal("3.75", ValueOf(pdf, "Sum"));
    }

    [Fact]
    public void TheBuiltInSimpleCalculateStillSumsTheNamedFields()
    {
        var pdf = Form(new[] { ("A", "3", (string?)null), ("B", "4", null), ("Sum", "", "AFSimple_Calculate(\"SUM\", new Array(\"A\", \"B\"));") });
        Assert.Equal("7", ValueOf(pdf, "Sum"));
    }

    [Fact]
    public void ACalculatedSourceIsComputedBeforeTheFieldThatReadsIt()
    {
        var pdf = Form(new[]
        {
            ("A", "2", (string?)null),
            ("Double", "", "event.value = this.getField('A').value * 2;"),
            ("Plus1", "", "event.value = this.getField('Double').value + 1;"),
        });
        Assert.Equal("5", ValueOf(pdf, "Plus1"));
    }

    [Fact]
    public void AScriptThatNeverEndsLeavesTheFieldItsValue()
        => Assert.Equal("kept", ValueOf(Form(new[] { ("F", "kept", (string?)"while (true) {}") }), "F"));

    [Fact]
    public void TwoFieldsThatReadEachOtherDoNotRecurseForever()
    {
        var pdf = Form(new[]
        {
            ("X", "1", (string?)"event.value = this.getField('Y').value + 1;"),
            ("Y", "1", "event.value = this.getField('X').value + 1;"),
        });
        Assert.NotNull(ValueOf(pdf, "X"));
    }

    /// <summary>The text a field's format action makes of a value.</summary>
    private static string Shown(string formatScript, string value)
    {
        using var doc = Document.Open(Form(new[] { ("F", value, (string?)formatScript) }, action: "F"));
        var field = doc.Form!.FindByName("F")!;
        return FieldFormatScript.Apply(field.Dict, field.Reader, value);
    }

    [Theory]
    [InlineData("AFNumber_Format(2, 0, 0, 0, \"$\", true);", "1234.5", "$1,234.50")]
    [InlineData("AFNumber_Format(2, 0, 0, 0, \"\\u20AC \", true);", "-3", "-\u20AC 3.00")]
    [InlineData("AFPercent_Format(1, 0);", "0.256", "25.6%")]
    [InlineData("AFDate_FormatEx(\"yyyy-mm-dd\");", "11/27/2026", "2026-11-27")]
    [InlineData("AFNumber_Format(2, 0, 0, 0, \"\", true);", "not a number", "not a number")]
    [InlineData("if (event.value == '') event.value = 'n/a'; else event.value = event.value.toUpperCase();", "abc", "ABC")]
    [InlineData("event.value = util.printf('%,0.2f kg', event.value);", "1234.567", "1,234.57 kg")]
    [InlineData("throw 'broken';", "kept", "kept")]
    public void AFormatScriptShowsWhatItsEventValueEndsAs(string script, string value, string expected)
        => Assert.Equal(expected, Shown(script, value));

    [Fact]
    public void AScriptThatShowsOrHidesItsFieldAfterTheSumStillComputesTheSum()
    {
        const string script = "AFSimple_Calculate(\"SUM\", new Array (\"A\", \"B\"));var c = this.getField(\"T\");var theValue = c.value;"
            + "if (isNaN(theValue) || (theValue < 0.005)){  c.display = display.hidden;}else{  c.display = display.visible;}";
        var pdf = Form(new[] { ("A", "2", (string?)null), ("B", "3.5", null), ("T", "", script) });
        Assert.Equal("5.5", ValueOf(pdf, "T"));
    }

    [Fact]
    public void AFieldReadsHowItShowsFromItsWidgetFlags()
    {
        var pdf = Form(new[] { ("F", "", (string?)"event.value = this.getField('F').display === display.noPrint ? 'noPrint' : 'other';") });
        Assert.Equal("noPrint", ValueOf(pdf, "F"));
    }

    /// <summary>Whether a field's format action accepts a value.</summary>
    private static bool Accepts(string formatScript, string value)
    {
        using var doc = Document.Open(Form(new[] { ("F", "", (string?)formatScript) }, action: "F"));
        var field = doc.Form!.FindByName("F")!;
        return FieldFormatScript.IsValueValid(field.Dict, field.Reader, value);
    }

    [Theory]
    [InlineData("AFDate_FormatEx(\"mm/dd/yyyy\");", "Week 1", false)]
    [InlineData("AFDate_FormatEx(\"mm/dd/yyyy\");", "11/27/2026", true)]
    [InlineData("AFNumber_Format(2, 0, 0, 0, \"\", true);", "abc", false)]
    [InlineData("AFNumber_Format(2, 0, 0, 0, \"\", true);", "12.5", true)]
    [InlineData("AFDate_FormatEx(\"mm/dd/yyyy\");", "", true)]
    [InlineData("event.value = event.value.toUpperCase();", "anything", true)]
    [InlineData("throw 'broken'; AFDate_FormatEx(\"mm/dd/yyyy\");", "Week 1", true)]
    public void AFormatScriptRejectsOnlyAValueItsBuiltInFormatCannotRead(string script, string value, bool accepted)
        => Assert.Equal(accepted, Accepts(script, value));
}
