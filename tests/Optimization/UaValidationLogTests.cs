using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Optimization;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>What a PDF/UA-1 validation log says about the role map, the natural language of the
/// text, the fonts that travel without their program, and where untagged content is.</summary>
public class UaValidationLogTests
{
    /// <summary>What varies in the two-page tagged document the cases validate.</summary>
    private sealed record Shape(
        string Catalog = "", string RoleMap = "", string Type = "P", string DocumentElement = "",
        string Properties = "", string Font = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        string Before = "", string After = "", string Text = "Hello");

    /// <summary>Two pages, each one tagged paragraph shown in a standard font, under one Document
    /// element.</summary>
    private static Document Build(Shape shape)
    {
        var content = shape.Before
            + $"/P << /MCID 0 {shape.Properties}>> BDC BT /F1 12 Tf 72 700 Td ({shape.Text}) Tj ET EMC\n"
            + shape.After;
        var roleMap = shape.RoleMap.Length == 0 ? "" : $" /RoleMap << {shape.RoleMap} >>";
        var objects = new[]
        {
            $"<< /Type /Catalog /Pages 2 0 R /MarkInfo << /Marked true >> /StructTreeRoot 6 0 R {shape.Catalog} >>",
            "<< /Type /Pages /Kids [3 0 R 9 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /StructParents 0 /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            shape.Font,
            $"<< /Type /StructTreeRoot /K 7 0 R /ParentTree << /Nums [0 [8 0 R] 1 [10 0 R]] >>{roleMap} >>",
            $"<< /Type /StructElem /S /Document /P 6 0 R /K [8 0 R 10 0 R] {shape.DocumentElement} >>",
            $"<< /Type /StructElem /S /{shape.Type} /P 7 0 R /Pg 3 0 R /K 0 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 11 0 R /StructParents 1 /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Type /StructElem /S /{shape.Type} /P 7 0 R /Pg 9 0 R /K 0 >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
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
        return new Document(new MemoryStream(ms.ToArray()));
    }

    private static PdfAViolation[] Problems(Shape shape, string rule)
    {
        using var doc = Build(shape);
        return PdfAValidator.Validate(doc, PdfFormat.PDF_UA_1).Violations.Where(v => v.Rule == rule).ToArray();
    }

    private const string English = "/Lang (en-US)";

    [Fact]
    public void RoleMap_TypeMappedToItself_IsReportedOnceForTheType()
    {
        var problems = Problems(new Shape(English, "/Para /Para", "Para"), "UaRoleMap");

        var problem = Assert.Single(problems);
        Assert.Contains("'Para'", problem.Description);
        Assert.Equal(PdfAProblemSeverity.Error, problem.Severity);
    }

    [Fact]
    public void RoleMap_TypeLedIntoACircleOfOtherTypes_IsReported()
    {
        var problems = Problems(new Shape(English, "/Para /Block /Block /Body /Body /Block", "Para"), "UaRoleMap");

        Assert.Contains("'Para'", Assert.Single(problems).Description);
    }

    [Fact]
    public void RoleMap_ChainEndingAtAStandardType_IsNotReported()
    {
        Assert.Empty(Problems(new Shape(English, "/Para /Block /Block /P", "Para"), "UaRoleMap"));
    }

    [Fact]
    public void RoleMap_CircleNoElementUses_IsNotReported()
    {
        Assert.Empty(Problems(new Shape(English, "/Para /Para"), "UaRoleMap"));
    }

    [Fact]
    public void Language_NoneStatedAnywhere_IsReportedOnEachPageThatShowsText()
    {
        var problems = Problems(new Shape(), "UaNaturalLanguage");

        Assert.Equal(new int?[] { 1, 2 }, problems.Select(p => p.PageNumber));
        Assert.All(problems, p => Assert.Equal(PdfAProblemSeverity.Error, p.Severity));
    }

    [Theory]
    [InlineData("/Lang (en-US)", "", "")]
    [InlineData("", "/Lang (de)", "")]
    [InlineData("", "", "/Lang (fr) ")]
    public void Language_StatedByCatalogElementOrSequence_IsNotReported(
        string catalog, string documentElement, string properties)
    {
        Assert.Empty(Problems(new Shape(catalog, DocumentElement: documentElement, Properties: properties),
            "UaNaturalLanguage"));
    }

    [Fact]
    public void Language_EmptyString_IsNoLanguage()
    {
        Assert.Equal(2, Problems(new Shape("/Lang ()"), "UaNaturalLanguage").Length);
    }

    [Fact]
    public void Language_SequenceAroundTheTaggedText_SettlesIt()
    {
        var shape = new Shape(Before: "/Span << /Lang (it) >> BDC\n", After: "EMC\n");

        Assert.Empty(Problems(shape, "UaNaturalLanguage"));
    }

    [Fact]
    public void Fonts_StandardFontWithoutDescriptor_IsReportedByValidation()
    {
        var problem = Assert.Single(Problems(new Shape(English), "FontEmbedding"));

        Assert.Contains("'Helvetica'", problem.Description);
        Assert.Equal(1, problem.PageNumber);
    }

    [Fact]
    public void Fonts_FontThatShowsNoGlyph_NeedsNoProgram()
    {
        Assert.Empty(Problems(new Shape(English, Text: ""), "FontEmbedding"));
    }

    [Theory]
    [InlineData("", "en-US")]
    [InlineData("/Lang (de-DE)", "de-DE")]
    public void AutoTaggingConversion_StatesALanguageWhereTheDocumentStatesNone(string catalog, string expected)
    {
        using var doc = Build(new Shape(catalog));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.Delete)
        {
            AutoTaggingSettings = AutoTaggingSettings.Default,
        });
        using var saved = new MemoryStream();
        doc.Save(saved);

        using var again = new Document(new MemoryStream(saved.ToArray()));
        Assert.Equal(expected, (again.Reader.Resolve(again.Catalog.Get("Lang")) as Aspose.Pdf.Core.PdfString)?.ToText());
        Assert.DoesNotContain(PdfAValidator.Validate(again, PdfFormat.PDF_UA_1).Violations,
            v => v.Rule == "UaNaturalLanguage");
    }

    [Fact]
    public void Fonts_Type3Font_HasNoProgramToEmbed()
    {
        const string type3 = "<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0]"
            + " /CharProcs << >> /Encoding << /Type /Encoding /Differences [] >> /FirstChar 0 /LastChar 0 /Widths [0] >>";

        Assert.Empty(Problems(new Shape(English, Font: type3), "FontEmbedding"));
    }

    [Fact]
    public void Fonts_ConversionReport_StillLeavesTheDescriptorlessFontOut()
    {
        using var doc = Build(new Shape(English));

        Assert.DoesNotContain(PdfAValidator.ReportPdfUaConversion(doc).Violations, v => v.Rule == "FontEmbedding");
    }

    [Fact]
    public void UntaggedContent_IsReportedOnEachPageThatHoldsIt()
    {
        var problems = Problems(new Shape(English, After: "0 0 10 10 re f\n"), "UaUntaggedContent");

        Assert.Equal(new int?[] { 1, 2 }, problems.Select(p => p.PageNumber));
        Assert.All(problems, p => Assert.Equal("Path object not tagged", p.Description));
    }
}
