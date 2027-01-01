using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.LogicalStructure;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>A damaged structure tree whose /K entries lead back up the tree reads as the finite
/// tree below the loop, where every walk over it ran until the stack overflowed.</summary>
public class StructureCycleTests
{
    private const string Content = "/P <</MCID 0>> BDC BT /F1 24 Tf 72 700 Td (Hello cycle) Tj ET EMC";

    /// <summary>A Document holding a Sect holding a P; <paramref name="sectKids"/> and
    /// <paramref name="pKids"/> are the /K of the Sect (object 8) and of the P (object 9).</summary>
    private static byte[] Tree(string sectKids, string pKids)
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R /StructTreeRoot 6 0 R /MarkInfo << /Marked true >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /StructParents 0 /Contents 4 0 R " +
                "/Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {Content.Length} >>\nstream\n{Content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /StructTreeRoot /K 7 0 R /ParentTree 10 0 R /ParentTreeNextKey 1 >>",
            "<< /Type /StructElem /S /Document /P 6 0 R /K [8 0 R] >>",
            $"<< /Type /StructElem /S /Sect /P 9 0 R /Pg 3 0 R /K {sectKids} >>",
            $"<< /Type /StructElem /S /P /P 8 0 R /Pg 3 0 R /K {pKids} >>",
            "<< /Nums [0 [8 0 R]] >>",
        };
        var body = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(body.Length);
            body.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = body.Length;
        body.Append("xref\n0 ").Append(objects.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) body.Append(offset.ToString("D10")).Append(" 00000 n \n");
        body.Append("trailer\n<< /Size ").Append(objects.Length + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xref).Append("\n%%EOF\n");
        return Encoding.GetEncoding("ISO-8859-1").GetBytes(body.ToString());
    }

    private static string Shape(Element element) =>
        element is StructureElement s && element is not StructTreeRootElement
            ? s.S.ToString() + "(" + string.Join(",", element.ChildElements.Select(Shape)) + ")"
            : string.Join(",", element.ChildElements.Select(Shape));

    [Theory]
    [InlineData("[9 0 R 0]", "[8 0 R]")]      // the P's /K names its parent, the Sect
    [InlineData("[9 0 R 0]", "[7 0 R]")]      // ... or the Document above it
    [InlineData("[9 0 R 0]", "9 0 R")]        // ... or itself, as a single kid
    [InlineData("[8 0 R 9 0 R 0]", "[]")]     // the Sect's /K names itself
    public void LoopBackUpTheTreeIsNoChild(string sectKids, string pKids)
    {
        using var doc = new Document(new MemoryStream(Tree(sectKids, pKids)));

        var root = doc.TaggedContent.RootElement;

        Assert.Equal("Document(Sect(P()))", Shape(root));
        var p = root.FindElements<ParagraphElement>(true).Single();
        Assert.Equal("Sect", p.ParentElement!.S.ToString());
    }

    [Fact]
    public void DamagedTreeStillSavesAndReopens()
    {
        using var doc = new Document(new MemoryStream(Tree("[9 0 R 0]", "[8 0 R]")));
        Assert.Equal("Document(Sect(P()))", Shape(doc.TaggedContent.RootElement));

        var saved = new MemoryStream();
        doc.Save(saved);

        using var reread = new Document(new MemoryStream(saved.ToArray()));
        Assert.Equal("Document(Sect(P()))", Shape(reread.TaggedContent.RootElement));
    }
}
