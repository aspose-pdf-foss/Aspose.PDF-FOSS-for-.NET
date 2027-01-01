using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Core;
using Aspose.Pdf.Facades;
using Xunit;

namespace Aspose.Pdf.Tests.Facades;

/// <summary>
/// The pages of a tagged document added to a tagged one (or to one without pages) bring their tags: every
/// page keeps a parent-tree key of its own that answers with the elements of that page, under the
/// document's structure root. A document of untagged pages stays untagged, and a source added twice
/// brings its structure once. Pages that inherit one /Resources dictionary from their page tree node share
/// one copy of it in the result.
/// </summary>
public class PagesAddStructureTests
{
    private const int Paragraphs = 3;

    [Fact]
    public void TaggedPagesAddedToATaggedDocument_KeepTheirElements()
    {
        using var target = Open(Tagged("a"));
        using var source = Open(Tagged("b"));
        target.Pages.Add(source.Pages);
        using var result = Reopened(target);

        var keys = new HashSet<long>();
        AssertPageAnswers(result, 1, keys);
        AssertPageAnswers(result, 2, keys);
    }

    [Fact]
    public void TaggedPagesAddedToANewDocument_KeepTheirElementsAndTheResultIsTagged()
    {
        using var target = new Document();
        using var source = Open(Tagged("b"));
        target.Pages.Add(source.Pages);
        using var result = Reopened(target);

        AssertPageAnswers(result, 1, new HashSet<long>());
        Assert.True(result.IsTagged);
    }

    [Fact]
    public void TaggedPagesAddedToUntaggedPages_LeaveTheDocumentUntagged()
    {
        using var target = new Document();
        target.Pages.Add();
        using var source = Open(Tagged("b"));
        target.Pages.Add(source.Pages);
        using var result = Reopened(target);

        Assert.Null(StructRoot(result));
    }

    [Fact]
    public void ASourceAddedTwice_BringsItsStructureOnce()
    {
        using var target = Open(Tagged("a"));
        using var source = Open(Tagged("b"));
        target.Pages.Add(source.Pages);
        target.Pages.Add(source.Pages);
        using var result = Reopened(target);

        Assert.Equal(3, result.Pages.Count);
        var keys = new HashSet<long>();
        AssertPageAnswers(result, 1, keys);
        AssertPageAnswers(result, 2, keys);
        Assert.Null(result.Pages[3].Dict.Get("StructParents"));
    }

    [Fact]
    public void PagesInheritingOneResourcesDictionary_ShareOneCopyWhenAdded()
    {
        using var target = new Document();
        using var source = Open(InheritedResources());
        target.Pages.Add(source.Pages);
        using var result = Reopened(target);

        AssertOneSharedResources(Saved(result), result.Pages.Count);
    }

    [Fact]
    public void PagesInheritingOneResourcesDictionary_ShareOneCopyWhenConcatenated()
    {
        var merged = new PdfFileEditor().Concatenate(InheritedResources(), InheritedResources());
        using var result = Open(merged);

        Assert.Equal(6, result.Pages.Count);
        AssertOneSharedResources(merged, 3);
    }

    /// <summary>Each page has its /Resources as a reference, and the pages of one source share it.</summary>
    private static void AssertOneSharedResources(byte[] pdf, int pagesPerSource)
    {
        using var doc = Open(pdf);
        var references = new List<int>();
        for (var number = 1; number <= doc.Pages.Count; number++)
            references.Add(Assert.IsType<PdfIndirectRef>(doc.Pages[number].Dict.Get("Resources")).ObjectNumber);
        Assert.Equal(doc.Pages.Count / pagesPerSource, references.Distinct().Count());
        Assert.All(Enumerable.Range(1, doc.Pages.Count), n => Assert.Contains("Page", Text(doc, n)));
    }

    private static string Text(Document doc, int page)
    {
        var absorber = new Aspose.Pdf.Text.TextAbsorber();
        doc.Pages[page].Accept(absorber);
        return absorber.Text;
    }

    /// <summary>The page has a key no other page has, and the key's entry lists one paragraph for each
    /// marked content of the page, each naming this page and reached from the structure root.</summary>
    private static void AssertPageAnswers(Document doc, int number, HashSet<long> keys)
    {
        var page = doc.Pages[number].Dict;
        var key = Assert.IsType<PdfInteger>(doc.Reader.Resolve(page.Get("StructParents"))).Value;
        Assert.True(keys.Add(key), $"page {number} shares its key with another page");
        var tree = NumberTree.Entries(doc.Reader.ResolveDict(StructRoot(doc)?.Get("ParentTree")), doc.Reader)
            .ToDictionary(e => (long)e.Key, e => e.Value);
        var entry = Assert.IsType<PdfArray>(doc.Reader.Resolve(tree[key]));
        Assert.Equal(Paragraphs, entry.Count);
        foreach (var item in entry)
        {
            var element = doc.Reader.ResolveDict(item)!;
            Assert.Equal("P", element.GetName("S"));
            Assert.Same(page, doc.Reader.ResolveDict(element.Get("Pg")));
            Assert.True(ReachedFromRoot(doc, element), $"an element of page {number} is not in the tree");
        }
    }

    private static bool ReachedFromRoot(Document doc, PdfDictionary element)
    {
        const int MaxDepth = 64;
        var root = StructRoot(doc);
        var current = element;
        for (var steps = 0; steps < MaxDepth; steps++)
        {
            if (ReferenceEquals(current, root)) return true;
            var parent = doc.Reader.ResolveDict(current.Get("P"));
            if (parent is null) return false;
            var held = doc.Reader.Resolve(parent.Get("K"));
            var kids = held is PdfArray array ? array.Select(doc.Reader.ResolveDict) : new[] { doc.Reader.ResolveDict(held) };
            if (!kids.Any(k => ReferenceEquals(k, current))) return false;
            current = parent;
        }
        return false;
    }

    private static PdfDictionary? StructRoot(Document doc) => doc.Reader.ResolveDict(doc.Reader.Catalog.Get("StructTreeRoot"));

    private static Document Open(byte[] pdf) => new(new MemoryStream(pdf));

    private static Document Reopened(Document doc) => Open(Saved(doc));

    private static byte[] Saved(Document doc)
    {
        using var stream = new MemoryStream();
        doc.Save(stream);
        return stream.ToArray();
    }

    /// <summary>A one-page tagged document: a Document element over three paragraphs.</summary>
    private static byte[] Tagged(string name)
    {
        using var doc = new Document();
        var content = doc.TaggedContent;
        content.SetTitle("Doc " + name);
        content.SetLanguage("en-US");
        for (var i = 0; i < Paragraphs; i++)
        {
            var paragraph = content.CreateParagraphElement();
            paragraph.SetText($"Paragraph {i} of {name}");
            content.RootElement.AppendChild(paragraph);
        }
        return Saved(doc);
    }

    /// <summary>Three pages whose page tree node holds their /Resources directly - a font - and none of their own.</summary>
    private static byte[] InheritedResources()
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3 /MediaBox [0 0 200 200] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> >>",
        };
        for (var i = 0; i < 3; i++) objects.Add($"<< /Type /Page /Parent 2 0 R /Contents {6 + i} 0 R >>");
        for (var i = 0; i < 3; i++)
        {
            var content = $"BT /F1 12 Tf 20 100 Td (Page {i + 1}) Tj ET";
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
