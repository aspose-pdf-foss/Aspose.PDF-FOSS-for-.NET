using Aspose.Pdf;
using Aspose.Pdf.Core;
using Aspose.Pdf.Facades;
using Xunit;

namespace Aspose.Pdf.Tests.Facades;

/// <summary>
/// A concatenation of documents into a document with CopyLogicalStructure brings each source's structure
/// with its pages: every page keeps a parent-tree key of its own that answers with the elements of that
/// page, and the elements name the page they lie on.
/// </summary>
public class ConcatenateDocumentsStructureTests
{
    private const int Paragraphs = 3;

    [Fact]
    public void TaggedDestination_TakesTheSourceParagraphsUnderItsDocument()
    {
        using var result = Concatenated(true, Tagged("a"), Tagged("b"), Tagged("c"));

        var root = StructRoot(result)!;
        var document = Assert.Single(Kids(result, root));
        Assert.Equal("Document", document.GetName("S"));
        Assert.Equal(3 * Paragraphs, Kids(result, document).Count);
        Assert.All(Kids(result, document), p => Assert.Same(document, result.Reader.ResolveDict(p.Get("P"))));
        AssertEveryPageAnswersWithItsOwnElements(result, 3);
        Assert.Equal(3, (result.Reader.Resolve(root.Get("ParentTreeNextKey")) as PdfInteger)?.Value);
    }

    [Fact]
    public void UntaggedDestination_GetsOneDocumentHoldingEachSourceTree()
    {
        using var plain = new Document();
        plain.Pages.Add();
        using var result = Concatenated(true, Saved(plain), Tagged("a"), Tagged("b"));

        var container = Assert.Single(Kids(result, StructRoot(result)!));
        Assert.Equal("Document", container.GetName("S"));
        Assert.Equal(2, Kids(result, container).Count);
        Assert.All(Kids(result, container), d => Assert.Equal(Paragraphs, Kids(result, d).Count));
        Assert.True(result.Reader.ResolveDict(result.Reader.Catalog.Get("MarkInfo"))?.Get("Marked") is PdfBoolean { Value: true });
        Assert.Null(result.Pages[1].Dict.Get("StructParents"));
        var keys = new HashSet<long>();
        AssertPageAnswers(result, 2, keys);
        AssertPageAnswers(result, 3, keys);
    }

    [Fact]
    public void WithoutTheStructure_ImportedPagesNameNoParentTreeKey()
    {
        using var result = Concatenated(false, Tagged("a"), Tagged("b"));

        Assert.Equal(Paragraphs, Kids(result, Assert.Single(Kids(result, StructRoot(result)!))).Count);
        Assert.NotNull(result.Pages[1].Dict.Get("StructParents"));
        Assert.Null(result.Pages[2].Dict.Get("StructParents"));
        Assert.Single(ParentTree(result));
    }

    [Fact]
    public void SourceGivenTwice_BringsItsStructureOnce()
    {
        using var destination = new Document(new MemoryStream(Tagged("a")));
        using var source = new Document(new MemoryStream(Tagged("b")));
        new PdfFileEditor { CopyLogicalStructure = true }.Concatenate(new[] { source, source }, destination);
        using var result = Reopened(destination);

        Assert.Equal(3, result.Pages.Count);
        Assert.Equal(2 * Paragraphs, Kids(result, Assert.Single(Kids(result, StructRoot(result)!))).Count);
        AssertEveryPageAnswersWithItsOwnElements(result, 2);
        Assert.Null(result.Pages[3].Dict.Get("StructParents"));
    }

    [Fact]
    public void TaggedAnnotation_KeepsItsElementUnderAMovedKey()
    {
        using var result = Concatenated(true, Tagged("a"), TaggedWithLink());

        var tree = ParentTree(result);
        var page = result.Pages[2].Dict;
        var annotation = result.Reader.ResolveDict(Assert.Single((PdfArray)result.Reader.Resolve(page.Get("Annots"))!))!;
        var key = ((PdfInteger)result.Reader.Resolve(annotation.Get("StructParent"))!).Value;
        Assert.NotEqual(((PdfInteger)result.Reader.Resolve(page.Get("StructParents"))!).Value, key);
        var element = result.Reader.ResolveDict(tree[key])!;
        Assert.Equal("Link", element.GetName("S"));
        var reference = result.Reader.ResolveDict(element.Get("K"))!;
        Assert.Equal("OBJR", reference.GetName("Type"));
        Assert.Same(annotation, result.Reader.ResolveDict(reference.Get("Obj")));
        Assert.Same(page, result.Reader.ResolveDict(reference.Get("Pg")));
        Assert.Equal("P", result.Reader.ResolveDict(StructRoot(result)!.Get("RoleMap"))?.GetName("Para"));
    }

    [Fact]
    public void DestinationWithOneTopElementThatIsNoDocument_KeepsItBesideTheSource()
    {
        using var result = Concatenated(true, TaggedWithLink(), Tagged("b"));

        var top = Kids(result, StructRoot(result)!);
        Assert.Equal(new[] { "Sect", "Document" }, top.Select(e => e.GetName("S")));
        Assert.All(top, e => Assert.Same(StructRoot(result), result.Reader.ResolveDict(e.Get("P"))));
        AssertPageAnswers(result, 2, new HashSet<long>());
    }

    private static void AssertEveryPageAnswersWithItsOwnElements(Document doc, int pages)
    {
        var keys = new HashSet<long>();
        for (var number = 1; number <= pages; number++) AssertPageAnswers(doc, number, keys);
    }

    /// <summary>The page has a key no other page has, and the key's entry lists one paragraph for each
    /// marked content of the page, each naming this page and holding the marked content's id.</summary>
    private static void AssertPageAnswers(Document doc, int number, HashSet<long> keys)
    {
        var page = doc.Pages[number].Dict;
        var key = Assert.IsType<PdfInteger>(doc.Reader.Resolve(page.Get("StructParents"))).Value;
        Assert.True(keys.Add(key), $"page {number} shares its key with another page");
        var entry = Assert.IsType<PdfArray>(doc.Reader.Resolve(ParentTree(doc)[key]));
        Assert.Equal(Paragraphs, entry.Count);
        for (var id = 0; id < entry.Count; id++)
        {
            var element = doc.Reader.ResolveDict(entry[id])!;
            Assert.Equal("P", element.GetName("S"));
            Assert.Same(page, doc.Reader.ResolveDict(element.Get("Pg")));
            Assert.Equal(id, MarkedContentId(doc, element));
            Assert.True(ReachedFromRoot(doc, element), $"an element of page {number} is not in the tree");
        }
    }

    private static long? MarkedContentId(Document doc, PdfDictionary element) => doc.Reader.Resolve(element.Get("K")) switch
    {
        PdfInteger id => id.Value,
        PdfArray { Count: 1 } one when doc.Reader.Resolve(one[0]) is PdfInteger id => id.Value,
        PdfArray { Count: 1 } one when doc.Reader.ResolveDict(one[0]) is { } mcr => (doc.Reader.Resolve(mcr.Get("MCID")) as PdfInteger)?.Value,
        PdfDictionary mcr => (doc.Reader.Resolve(mcr.Get("MCID")) as PdfInteger)?.Value,
        _ => null,
    };

    private static bool ReachedFromRoot(Document doc, PdfDictionary element)
    {
        const int MaxDepth = 64;
        var root = StructRoot(doc);
        var current = element;
        for (var steps = 0; steps < MaxDepth; steps++)
        {
            if (ReferenceEquals(current, root)) return true;
            var parent = doc.Reader.ResolveDict(current.Get("P"));
            if (parent is null || !Kids(doc, parent).Contains(current)) return false;
            current = parent;
        }
        return false;
    }

    private static PdfDictionary? StructRoot(Document doc) => doc.Reader.ResolveDict(doc.Reader.Catalog.Get("StructTreeRoot"));

    private static List<PdfDictionary> Kids(Document doc, PdfDictionary owner)
    {
        var held = doc.Reader.Resolve(owner.Get("K"));
        var items = held is PdfArray array ? array.ToList() : held is null ? new List<PdfObject>() : new List<PdfObject> { held };
        return items.Select(i => doc.Reader.Resolve(i) as PdfDictionary)
            .Where(d => d is not null && d.GetName("Type") is null or "StructElem").Select(d => d!).ToList();
    }

    private static Dictionary<long, PdfObject> ParentTree(Document doc)
        => NumberTree.Entries(doc.Reader.ResolveDict(StructRoot(doc)?.Get("ParentTree")), doc.Reader)
            .ToDictionary(e => (long)e.Key, e => e.Value);

    private static Document Concatenated(bool copyStructure, byte[] destination, params byte[][] sources)
    {
        using var target = new Document(new MemoryStream(destination));
        var documents = sources.Select(s => new Document(new MemoryStream(s))).ToArray();
        Assert.True(new PdfFileEditor { CopyLogicalStructure = copyStructure }.Concatenate(documents, target));
        var result = Reopened(target);
        foreach (var document in documents) document.Dispose();
        return result;
    }

    private static Document Reopened(Document doc) => new(new MemoryStream(Saved(doc)));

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

    /// <summary>The tagged document with its Document element restated as a Sect held by the root as its one
    /// kid (no array), a link annotation on the page that a Link element refers to under a parent-tree key
    /// of its own, and a role map.</summary>
    private static byte[] TaggedWithLink()
    {
        using var doc = new Document(new MemoryStream(Tagged("link")));
        var reader = doc.Reader;
        var root = StructRoot(doc)!;
        var topRef = reader.Resolve(root.Get("K")) is PdfArray array ? array[0] : root.Get("K")!;
        var top = reader.ResolveDict(topRef)!;
        top.Set("S", new PdfName("Sect"));
        root.Set("K", topRef);

        var pageRef = Kids(doc, top)[0].Get("Pg")!;
        var annotation = new PdfDictionary();
        annotation.Set("Type", new PdfName("Annot"));
        annotation.Set("Subtype", new PdfName("Link"));
        var rect = new PdfArray();
        foreach (var edge in new[] { 10, 10, 60, 30 }) rect.Add(new PdfInteger(edge));
        annotation.Set("Rect", rect);
        annotation.Set("StructParent", new PdfInteger(1));
        var annotationNumber = doc.AllocateObjectNumber();
        doc.AddNewObject(annotationNumber, annotation, registerOverlay: true);
        var annotations = new PdfArray();
        annotations.Add(new PdfIndirectRef(annotationNumber, 0));
        doc.Pages[1].Dict.Set("Annots", annotations);

        var reference = new PdfDictionary();
        reference.Set("Type", new PdfName("OBJR"));
        reference.Set("Obj", new PdfIndirectRef(annotationNumber, 0));
        reference.Set("Pg", pageRef);
        var link = new PdfDictionary();
        link.Set("Type", new PdfName("StructElem"));
        link.Set("S", new PdfName("Link"));
        link.Set("P", topRef);
        link.Set("K", reference);
        var linkNumber = doc.AllocateObjectNumber();
        doc.AddNewObject(linkNumber, link, registerOverlay: true);
        ((PdfArray)reader.Resolve(top.Get("K"))!).Add(new PdfIndirectRef(linkNumber, 0));

        var nums = new PdfArray();
        foreach (var (key, value) in NumberTree.Entries(reader.ResolveDict(root.Get("ParentTree")), reader))
        {
            nums.Add(new PdfInteger(key));
            nums.Add(value);
        }
        nums.Add(new PdfInteger(1));
        nums.Add(new PdfIndirectRef(linkNumber, 0));
        var tree = new PdfDictionary();
        tree.Set("Nums", nums);
        root.Set("ParentTree", tree);
        root.Set("ParentTreeNextKey", new PdfInteger(2));
        var roles = new PdfDictionary();
        roles.Set("Para", new PdfName("P"));
        root.Set("RoleMap", roles);
        return Saved(doc);
    }
}
