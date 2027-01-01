using System.Collections.Generic;
using System.IO;
using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.Optimization;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>A PDF/UA-1 conversion tags a document that has no structure of its own, as a level-A
/// PDF/A conversion does, where it declared an untagged page tagged and left its content untagged.
/// A caller who turns auto-tagging off keeps it off - in a level-A PDF/A conversion too, which tagged
/// regardless - and a structure an author made is kept.</summary>
public class UaConversionTaggingTests
{
    private const string Content =
        "BT /F1 24 Tf 72 700 Td (Annual report) Tj ET\n" +
        "BT /F1 12 Tf 72 660 Td (The first paragraph of the report says what the year was.) Tj ET\n" +
        "BT /F1 12 Tf 72 645 Td (Its second line carries the paragraph on.) Tj ET\n";

    /// <summary>A page of a heading and a paragraph in Helvetica; <paramref name="tree"/> is the
    /// catalog's structure tree, written as objects 6 on (none when empty), and
    /// <paramref name="content"/> the page's content.</summary>
    private static Document Build(string[] tree, string content = Content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /Lang (en-US)" + (tree.Length > 0 ? " /StructTreeRoot 6 0 R /MarkInfo << /Marked true >>" : "") + " >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /StructParents 0 /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        objects.AddRange(tree);
        var body = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(body.Length);
            body.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = body.Length;
        body.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) body.Append(offset.ToString("D10")).Append(" 00000 n \n");
        body.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xref).Append("\n%%EOF\n");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(body.ToString())));
    }

    private static readonly string[] Untagged = [];

    // A tree of one Document element that owns nothing - what an editor that saves every file
    // "tagged" writes for a page nobody tagged.
    private static readonly string[] BareDocumentElement =
    [
        "<< /Type /StructTreeRoot /K 7 0 R /ParentTree << /Nums [] >> /ParentTreeNextKey 0 >>",
        "<< /Type /StructElem /S /Document /P 6 0 R >>",
    ];

    /// <summary>Converts, saves and reads the result again; the conversion log and its verdict come back too.</summary>
    private static (Document Converted, string Log, bool Converted_) Convert(
        Document document, AutoTaggingSettings? tagging = null, PdfFormat format = PdfFormat.PDF_UA_1)
    {
        using var log = new MemoryStream();
        var options = new PdfFormatConversionOptions(log, format, ConvertErrorAction.Delete);
        if (tagging is not null) options.AutoTaggingSettings = tagging;
        var verdict = document.Convert(options);
        var saved = new MemoryStream();
        document.Save(saved);
        return (new Document(new MemoryStream(saved.ToArray())), Encoding.UTF8.GetString(log.ToArray()), verdict);
    }

    private static string UaLog(Document document)
    {
        using var log = new MemoryStream();
        document.Validate(log, PdfFormat.PDF_UA_1);
        return Encoding.UTF8.GetString(log.ToArray());
    }

    /// <summary>The structure types under the tree's root, depth first.</summary>
    private static List<string> Types(Document document)
    {
        var reader = document.Reader;
        var types = new List<string>();
        var pending = new Stack<PdfObject?>();
        pending.Push(reader.ResolveDict(reader.Catalog.Get("StructTreeRoot"))?.Get("K"));
        while (pending.Count > 0)
        {
            switch (reader.Resolve(pending.Pop()))
            {
                case PdfArray kids:
                    for (var i = kids.Count - 1; i >= 0; i--) pending.Push(kids[i]);
                    break;
                case PdfDictionary element when element.GetName("S") is { } type:
                    types.Add(element.Get("T") is PdfString title ? type + ":" + title.ToText() : type);
                    pending.Push(element.Get("K"));
                    break;
            }
        }
        return types;
    }

    [Fact]
    public void AnUntaggedPageIsTagged()
    {
        using var source = Build(Untagged);
        var (converted, log, _) = Convert(source);
        using (converted)
        {
            Assert.Contains("H1", Types(converted));
            Assert.Contains("P", Types(converted));
            Assert.DoesNotContain("object not tagged", UaLog(converted));
        }
        // The log still names what the source lacked, as a problem the conversion repaired.
        Assert.Contains("Text object not tagged", log);
        Assert.DoesNotContain("Convertable=\"False\" Page=\"1\">Text object not tagged", log);
    }

    [Fact]
    public void ATreeOfElementsThatOwnNothingIsTaggedAfresh()
    {
        using var source = Build(BareDocumentElement);
        var (converted, _, _) = Convert(source);
        using (converted)
        {
            Assert.Contains("H1", Types(converted));
            Assert.DoesNotContain("object not tagged", UaLog(converted));
        }
    }

    [Fact]
    public void AutoTaggingTurnedOffLeavesThePageUntagged()
    {
        using var source = Build(Untagged);
        var (converted, log, _) = Convert(source, new AutoTaggingSettings { EnableAutoTagging = false });
        using (converted)
        {
            Assert.DoesNotContain("H1", Types(converted));
            Assert.Contains("Text object not tagged", UaLog(converted));
        }
        Assert.Contains("Convertable=\"False\" Page=\"1\">Text object not tagged", log);
    }

    [Fact]
    public void AnAuthorsStructureIsKept()
    {
        const string tagged =
            "/P << /MCID 0 >> BDC BT /F1 12 Tf 72 700 Td (Written by hand) Tj ET EMC\n";
        string[] tree =
        [
            "<< /Type /StructTreeRoot /K 7 0 R /ParentTree << /Nums [0 [8 0 R]] >> /ParentTreeNextKey 1 >>",
            "<< /Type /StructElem /S /Document /P 6 0 R /K [8 0 R] >>",
            "<< /Type /StructElem /S /P /T (Authored) /P 7 0 R /Pg 3 0 R /K 0 >>",
        ];
        using var source = Build(tree, tagged);
        var (converted, _, _) = Convert(source);
        using (converted)
            Assert.Equal(["Document", "P:Authored"], Types(converted));
    }

    [Fact]
    public void ALevelAPdfAConversionTagsAnUntaggedPage()
    {
        using var source = Build(Untagged);
        var (converted, log, verdict) = Convert(source, format: PdfFormat.PDF_A_1A);
        using (converted)
            Assert.Contains("H1", Types(converted));
        Assert.True(verdict, log);
    }

    [Fact]
    public void ALevelAPdfAConversionWithAutoTaggingTurnedOffTagsNothingAndFails()
    {
        using var source = Build(Untagged);
        var (converted, log, verdict) = Convert(source, new AutoTaggingSettings { EnableAutoTagging = false }, PdfFormat.PDF_A_1A);
        using (converted)
            Assert.Empty(Types(converted));
        Assert.False(verdict);
        Assert.Contains("Catalog shall have struct tree root entry", log);
    }

    [Fact]
    public void ALevelAPdfAConversionWithAutoTaggingTurnedOffKeepsTheAuthorsStructure()
    {
        // Another producer's tree tagging the heading alone: a level-A conversion tags such a document
        // afresh, unless the caller said not to.
        string[] tree =
        [
            "<< /Type /StructTreeRoot /K 7 0 R /ParentTree << /Nums [0 [8 0 R]] >> /ParentTreeNextKey 1 >>",
            "<< /Type /StructElem /S /Document /P 6 0 R /K [8 0 R] >>",
            "<< /Type /StructElem /S /H1 /T (Authored) /P 7 0 R /Pg 3 0 R /K 0 >>",
        ];
        const string partlyTagged = "/H1 << /MCID 0 >> BDC BT /F1 24 Tf 72 700 Td (Annual report) Tj ET EMC\n" +
            "BT /F1 12 Tf 72 660 Td (A paragraph nobody tagged.) Tj ET\n";
        using (var source = Build(tree, partlyTagged))
        {
            var (converted, _, _) = Convert(source, new AutoTaggingSettings { EnableAutoTagging = false }, PdfFormat.PDF_A_1A);
            using (converted)
                Assert.Equal(["Document", "H1:Authored"], Types(converted));
        }
        using (var source = Build(tree, partlyTagged))
        {
            var (converted, _, _) = Convert(source, format: PdfFormat.PDF_A_1A);
            using (converted)
                Assert.DoesNotContain("H1:Authored", Types(converted));
        }
    }
}
