using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>
/// The rendering mode of text read from a page is written back when it is set: a line of an
/// invisible text layer (mode 3, the searchable twin of a scan or a drawing) made visible is
/// drawn, and only that line - its neighbours keep the mode they had. Setting the mode changed
/// the fragment's state alone, and after a save the text was as invisible as before.
/// </summary>
public class RenderingModeWriteBackTests
{
    private static byte[] Pdf()
    {
        var content = Encoding.ASCII.GetBytes(
            "BT /F1 12 Tf 3 Tr 72 700 Td (OPERATION) Tj 0 -30 Td (SHEET) Tj 0 -30 Td (TITLE) Tj ET\n");
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>"),
            Join("<< /Length " + content.Length + " >>\nstream\n", content, "\nendstream"),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
        };
        using var ms = new MemoryStream();
        void Write(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        Write("%PDF-1.6\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            Write($"{i + 1} 0 obj\n");
            ms.Write(objects[i], 0, objects[i].Length);
            Write("\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static byte[] Join(string head, byte[] data, string tail)
    {
        using var ms = new MemoryStream();
        var h = Encoding.ASCII.GetBytes(head);
        var t = Encoding.ASCII.GetBytes(tail);
        ms.Write(h, 0, h.Length);
        ms.Write(data, 0, data.Length);
        ms.Write(t, 0, t.Length);
        return ms.ToArray();
    }

    private static Dictionary<string, TextRenderingMode> ModesAfter(Action<TextFragment> change, string word)
    {
        using var saved = new MemoryStream();
        using (var doc = new Document(new MemoryStream(Pdf())))
        {
            var absorber = new TextFragmentAbsorber(word);
            doc.Pages.Accept(absorber);
            Assert.Single(absorber.TextFragments);
            foreach (TextFragment fragment in absorber.TextFragments) change(fragment);
            doc.Save(saved);
        }
        using var reopened = new Document(new MemoryStream(saved.ToArray()));
        var all = new TextFragmentAbsorber();
        reopened.Pages.Accept(all);
        var modes = new Dictionary<string, TextRenderingMode>();
        foreach (TextFragment fragment in all.TextFragments) modes[fragment.Text] = fragment.TextState.RenderingMode;
        return modes;
    }

    [Fact]
    public void ALineMadeVisibleIsDrawnAndItsNeighboursStayInvisible()
    {
        var modes = ModesAfter(f => f.TextState.Invisible = false, "SHEET");

        Assert.Equal(TextRenderingMode.FillText, modes["SHEET"]);
        Assert.Equal(TextRenderingMode.Invisible, modes["OPERATION"]);
        Assert.Equal(TextRenderingMode.Invisible, modes["TITLE"]);
    }

    [Fact]
    public void ARenderingModeSetOnReplacedTextIsWritten()
    {
        var modes = ModesAfter(f =>
        {
            f.Text = "Hello World";
            f.TextState.RenderingMode = TextRenderingMode.FillText;
        }, "OPERATION");

        Assert.Equal(TextRenderingMode.FillText, modes["Hello World"]);
        Assert.Equal(TextRenderingMode.Invisible, modes["SHEET"]);
        Assert.Equal(TextRenderingMode.Invisible, modes["TITLE"]);
    }

    [Fact]
    public void ReadingTheTextLeavesEveryModeAsItWas()
    {
        var modes = ModesAfter(_ => { }, "SHEET");

        Assert.All(modes.Values, mode => Assert.Equal(TextRenderingMode.Invisible, mode));
    }

    [Fact]
    public void AColourGivenToInvisibleTextShowsIt()
    {
        // The word is replaced and given a colour, its visibility never named.
        var modes = ModesAfter(f =>
        {
            f.Text = "Hello World";
            f.TextState.ForegroundColor = Color.Blue;
        }, "OPERATION");

        Assert.Equal(TextRenderingMode.FillText, modes["Hello World"]);
        Assert.Equal(TextRenderingMode.Invisible, modes["SHEET"]);
        Assert.Equal(TextRenderingMode.Invisible, modes["TITLE"]);
    }

    [Fact]
    public void AColourGivenToInvisibleTextKeptAsItWasLeavesItInvisible()
    {
        // A highlight laid on a scan's words: the scanned words show through it, the layer stays unseen.
        var modes = ModesAfter(f => f.TextState.ForegroundColor = Color.Black, "SHEET");

        Assert.All(modes.Values, mode => Assert.Equal(TextRenderingMode.Invisible, mode));
    }
}
