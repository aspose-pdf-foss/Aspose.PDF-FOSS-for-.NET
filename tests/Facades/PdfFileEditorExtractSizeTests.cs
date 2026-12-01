using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Aspose.Pdf.Facades;
using Xunit;
using Xunit.Abstractions;

namespace Aspose.Pdf.Tests.Facades;

/// <summary>
/// A part split off a document carries only what its own pages use: splitting a 13-page file
/// every N pages, or into single pages, must not leave every object of the source in each part.
/// </summary>
public class PdfFileEditorExtractSizeTests
{
    private const int PageCount = 13;
    private const int ImageBytes = 3000;
    private const int ElementsPerPage = 20;

    private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

    private readonly ITestOutputHelper _output;

    public PdfFileEditorExtractSizeTests(ITestOutputHelper output) => _output = output;

    public enum Shape { Flat, Nested, Tagged, TaggedNested }

    [Theory]
    [InlineData(Shape.Flat)]
    [InlineData(Shape.Nested)]
    [InlineData(Shape.Tagged)]
    [InlineData(Shape.TaggedNested)]
    public void ExtractSinglePages_EachPartHoldsOnlyItsOwnPage(Shape shape)
    {
        var source = BuildThirteenPages(shape);
        var editor = new PdfFileEditor();

        for (var page = 1; page <= PageCount; page++)
        {
            var part = editor.Extract(source, new[] { page });
            AssertHoldsOnly(part, new[] { page }, source.Length, shape);
        }
    }

    [Theory]
    [InlineData(Shape.Flat)]
    [InlineData(Shape.Nested)]
    [InlineData(Shape.Tagged)]
    [InlineData(Shape.TaggedNested)]
    public void ExtractEveryNPages_EachPartHoldsOnlyItsOwnPages(Shape shape)
    {
        const int n = 3;
        var source = BuildThirteenPages(shape);
        var editor = new PdfFileEditor();

        for (var start = 1; start <= PageCount; start += n)
        {
            var end = Math.Min(PageCount, start + n - 1);
            var part = editor.Extract(source, start, end);
            AssertHoldsOnly(part, Enumerable.Range(start, end - start + 1).ToArray(), source.Length, shape);
        }
    }

    [Theory]
    [InlineData(Shape.Flat)]
    [InlineData(Shape.Tagged)]
    public void SplitToBulks_EachPartHoldsOnlyItsOwnPages(Shape shape)
    {
        var source = BuildThirteenPages(shape);
        var editor = new PdfFileEditor();

        var parts = editor.SplitToBulks(source, new[] { new[] { 1, 4 }, new[] { 5, 5 }, new[] { 6, 13 } });

        AssertHoldsOnly(parts[0], new[] { 1, 2, 3, 4 }, source.Length, shape);
        AssertHoldsOnly(parts[1], new[] { 5 }, source.Length, shape);
        AssertHoldsOnly(parts[2], Enumerable.Range(6, 8).ToArray(), source.Length, shape);
    }

    [Fact]
    public void ExtractSinglePage_TaggedPart_KeepsItsOwnStructureElements()
    {
        var source = BuildThirteenPages(Shape.Tagged);
        var part = new PdfFileEditor().Extract(source, new[] { 7 });

        var text = Latin1.GetString(part);
        Assert.Contains("/StructTreeRoot", text);
        for (var k = 0; k < ElementsPerPage; k++)
            Assert.Contains($"(p7e{k})", text);

        using var doc = Document.Open(part);
        Assert.Equal(1, doc.PageCount);
    }

    [Fact]
    public void ExtractSinglePage_TaggedPart_KeepsAnElementRunningOntoItWithItsOwnContentOnly()
    {
        var source = BuildThirteenPages(Shape.Tagged);
        var editor = new PdfFileEditor();

        var seventh = Latin1.GetString(editor.Extract(source, new[] { 7 }));
        var spanning = Regex.Match(seventh, @"/T\s*\(span-6-7\).*?endobj", RegexOptions.Singleline);
        Assert.True(spanning.Success, "the element running onto page 7 is kept");
        Assert.Single(Regex.Matches(spanning.Value, @"/MCR\b"));

        var first = Latin1.GetString(editor.Extract(source, new[] { 1 }));
        Assert.DoesNotContain("(span-6-7)", first);
    }

    private void AssertHoldsOnly(byte[] part, int[] keptPages, int sourceLength, Shape shape)
    {
        var text = Latin1.GetString(part);
        var objects = Regex.Matches(text, @"(?m)^\d+ \d+ obj\b").Count;
        _output.WriteLine($"{shape} pages [{string.Join(",", keptPages)}]: {part.Length} bytes, {objects} objects (source {sourceLength} bytes)");

        using (var doc = Document.Open(part))
            Assert.Equal(keptPages.Length, doc.PageCount);

        // Every page dictionary, image and structure element of a page left out names that page;
        // none of them may be written into the part.
        for (var page = 1; page <= PageCount; page++)
        {
            if (keptPages.Contains(page)) continue;
            Assert.DoesNotContain($"(page-{page})", text);
            Assert.DoesNotContain($"(img-{page})", text);
            Assert.DoesNotContain($"(p{page}e0)", text);
        }

        // Per kept page: page, content, font, image, and in a tagged file its elements; plus the
        // catalog, the page tree and the structure root.
        var perPage = 4 + (shape is Shape.Tagged or Shape.TaggedNested ? ElementsPerPage : 0);
        Assert.True(objects <= 8 + perPage * keptPages.Length,
            $"{objects} objects written for {keptPages.Length} page(s)");
        // The pages weigh about the same, so a part of k pages stays under k+1 thirteenths of the source.
        Assert.True(part.Length < (long)sourceLength * (keptPages.Length + 1) / PageCount,
            $"{part.Length} bytes written for {keptPages.Length} page(s) of a {sourceLength}-byte source");
    }

    /// <summary>Thirteen pages, each with its own font, its own 3000-byte image and its own
    /// content; <see cref="Shape.Nested"/> puts the pages under intermediate page-tree nodes and
    /// the tagged shapes add a structure tree whose elements name their pages (as an office
    /// export writes them).</summary>
    private static byte[] BuildThirteenPages(Shape shape)
    {
        var tagged = shape is Shape.Tagged or Shape.TaggedNested;
        var nested = shape is Shape.Nested or Shape.TaggedNested;
        var objects = new SortedDictionary<int, byte[]>();
        var next = 1;
        int Reserve() => next++;
        void Put(int num, string body) => objects[num] = Latin1.GetBytes(body);

        var catalog = Reserve();
        var root = Reserve();
        var structRoot = tagged ? Reserve() : 0;
        var docElem = tagged ? Reserve() : 0;
        var parentTree = tagged ? Reserve() : 0;

        var pageNums = new int[PageCount];
        var elemNums = new List<int>();
        var parentTreeNums = new StringBuilder();
        var random = new Random(14);

        for (var i = 0; i < PageCount; i++)
        {
            var page = pageNums[i] = Reserve();
            var content = Reserve();
            var font = Reserve();
            var image = Reserve();

            var contentText = new StringBuilder();
            contentText.Append("q 100 0 0 10 50 700 cm /Im0 Do Q\n");
            for (var k = 0; k < ElementsPerPage; k++)
                contentText.Append(tagged ? $"/P <</MCID {k}>> BDC " : "")
                    .Append($"BT /F1 10 Tf 50 {650 - k * 20} Td (Line {k} of page {i + 1}) Tj ET")
                    .Append(tagged ? " EMC\n" : "\n");
            var contentBody = contentText.ToString();
            Put(content, $"<< /Length {contentBody.Length} >>\nstream\n{contentBody}\nendstream");
            Put(font, $"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Name /F{i + 1} >>");

            var pixels = new byte[ImageBytes];
            random.NextBytes(pixels);
            using (var ms = new MemoryStream())
            {
                ms.Write(Latin1.GetBytes(
                    $"<< /Type /XObject /Subtype /Image /Width {ImageBytes / 3} /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Name (img-{i + 1}) /Length {ImageBytes} >>\nstream\n"));
                ms.Write(pixels, 0, pixels.Length);
                ms.Write(Latin1.GetBytes("\nendstream"));
                objects[image] = ms.ToArray();
            }

            var pageElems = new List<int>();
            if (tagged)
            {
                for (var k = 0; k < ElementsPerPage; k++)
                {
                    var elem = Reserve();
                    pageElems.Add(elem);
                    elemNums.Add(elem);
                    Put(elem, $"<< /Type /StructElem /S /P /P {docElem} 0 R /Pg {page} 0 R /T (p{i + 1}e{k}) /K {k} >>");
                }
                parentTreeNums.Append($"{i} [{string.Join(" ", pageElems.Select(e => $"{e} 0 R"))}] ");
            }

            // Page dictionaries are written once the parent is known.
            objects[page] = Latin1.GetBytes(
                $"<< /Type /Page /Parent PARENT /MediaBox [0 0 612 792] /Contents {content} 0 R "
                + $"/Resources << /Font << /F1 {font} 0 R >> /XObject << /Im0 {image} 0 R >> >> "
                + $"/PieceInfo << /Marker << /Private (page-{i + 1}) >> >>"
                + (tagged ? $" /StructParents {i}" : "") + " >>");
        }

        void SetParent(int page, int parent)
        {
            var body = Latin1.GetString(objects[page]).Replace("PARENT", $"{parent} 0 R");
            objects[page] = Latin1.GetBytes(body);
        }

        if (nested)
        {
            var nodes = new List<int>();
            for (var start = 0; start < PageCount; start += 5)
            {
                var node = Reserve();
                nodes.Add(node);
                var kids = pageNums.Skip(start).Take(5).ToArray();
                foreach (var kid in kids) SetParent(kid, node);
                Put(node, $"<< /Type /Pages /Parent {root} 0 R /Kids [{string.Join(" ", kids.Select(k => $"{k} 0 R"))}] /Count {kids.Length} >>");
            }
            Put(root, $"<< /Type /Pages /Kids [{string.Join(" ", nodes.Select(k => $"{k} 0 R"))}] /Count {PageCount} >>");
        }
        else
        {
            foreach (var page in pageNums) SetParent(page, root);
            Put(root, $"<< /Type /Pages /Kids [{string.Join(" ", pageNums.Select(k => $"{k} 0 R"))}] /Count {PageCount} >>");
        }

        if (tagged)
        {
            Put(catalog, $"<< /Type /Catalog /Pages {root} 0 R /MarkInfo << /Marked true >> /StructTreeRoot {structRoot} 0 R >>");
            Put(structRoot, $"<< /Type /StructTreeRoot /K {docElem} 0 R /ParentTree {parentTree} 0 R /ParentTreeNextKey {PageCount} >>");
            // One element runs from page 6 onto page 7 (a paragraph broken across the pages).
            var spanning = Reserve();
            elemNums.Add(spanning);
            Put(spanning, $"<< /Type /StructElem /S /P /P {docElem} 0 R /T (span-6-7) /K ["
                + $"<< /Type /MCR /Pg {pageNums[5]} 0 R /MCID 99 >> << /Type /MCR /Pg {pageNums[6]} 0 R /MCID 99 >>] >>");
            Put(docElem, $"<< /Type /StructElem /S /Document /P {structRoot} 0 R /K [{string.Join(" ", elemNums.Select(e => $"{e} 0 R"))}] >>");
            Put(parentTree, $"<< /Nums [{parentTreeNums}] >>");
        }
        else
        {
            Put(catalog, $"<< /Type /Catalog /Pages {root} 0 R >>");
        }

        using var output = new MemoryStream();
        void Write(string s) => output.Write(Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[next];
        foreach (var entry in objects)
        {
            offsets[entry.Key] = output.Position;
            Write($"{entry.Key} 0 obj\n");
            output.Write(entry.Value, 0, entry.Value.Length);
            Write("\nendobj\n");
        }
        var xref = output.Position;
        Write($"xref\n0 {next}\n0000000000 65535 f \n");
        for (var num = 1; num < next; num++)
            Write($"{offsets[num]:D10} 00000 n \n");
        Write($"trailer\n<< /Size {next} /Root {catalog} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }
}
