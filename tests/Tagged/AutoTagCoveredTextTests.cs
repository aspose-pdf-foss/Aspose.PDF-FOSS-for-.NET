using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of text a box filled after it covers: a page made over an older one paints the old heading, then
/// a white box over it, and shows none of it - the heading is an artifact, no text of the page. Text shown on a box, text
/// a box covers in part, and text under a box that is clipped to another shape are read as they were.</summary>
public class AutoTagCoveredTextTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Courier (0.6 of the size per character).</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    // The old page's heading, as its maker paints it: in a state of its own, its type set by the text matrix.
    private const string Heading = "q\nBT\n0 0.141176 0.372549 rg\n/F1 24 Tf\n1 0 0 1 40 750 Tm\n[(OUR OTHER MATERIAL)] TJ\nET\nQ\n";
    // The white box filled and outlined over the page's top, where the heading stands.
    private const string Box = "1.97762 w\n/DeviceRGB cs\n1 1 1 sc\n/DeviceRGB CS\n1 1 1 SC\n1 657 603.84839 124.58985 re\nb\n";
    private const string Body = "BT\n0 0 0 rg\n/F1 12 Tf\n1 0 0 1 40 500 Tm\n[(Call for details of the new edition)] TJ\nET\n";

    private static Document Tag(string content)
    {
        var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    /// <summary>How many times the structure reads <paramref name="text"/>: its marked content of that text.</summary>
    private static int Read(Document doc, string text)
        => doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).SelectMany(e => e.GetMarkedContent(false))
            .Count(i => i.Text.Trim() == text);

    [Fact]
    public void AHeadingABoxFilledAfterItCoversIsNoTextOfThePage()
    {
        using var doc = Tag("q\n" + Heading + Box + "Q\n" + Body);
        Assert.Equal(0, Read(doc, "OUR OTHER MATERIAL"));
        Assert.Equal(1, Read(doc, "Call for details of the new edition"));
        // It is a layout artifact - what the page's making left on it - and no running head, though it stands at the page's top.
        Assert.Contains("/Artifact <</Type /Layout>> BDC", Compat.Latin1.GetString(doc.Pages[1].GetContentStreamBytes()!));
    }

    [Fact]
    public void AHeadingShownOnItsBoxIsRead()
    {
        using var doc = Tag("q\n" + Box + Heading + "Q\n" + Body);
        Assert.Equal(1, Read(doc, "OUR OTHER MATERIAL"));
    }

    [Theory]
    // A box over the heading's first half only: the rest of it shows.
    [InlineData("1 1 1 rg\n1 657 150 124 re\nf\n")]
    // A box as wide as the page filled through a clip that lets a corner of it through, away from the heading.
    [InlineData("q\n400 657 m 600 657 l 600 700 l h W n\n1 1 1 rg\n1 657 603 124 re\nf\nQ\n")]
    // A slanted box, of which only the box round it holds the heading.
    [InlineData("q\n0.7 0.7 -0.7 0.7 300 500 cm\n1 1 1 rg\n0 0 260 20 re\nf\nQ\n")]
    public void AHeadingABoxDoesNotHideIsRead(string box)
    {
        using var doc = Tag("q\n" + Heading + box + "Q\n" + Body);
        Assert.Equal(1, Read(doc, "OUR OTHER MATERIAL"));
    }

    [Fact]
    public void ABoxFilledThroughAStraightClipCoversWhatTheClipLetsItCover()
    {
        // The box is the page's width; the clip keeps it to the body's lines, below the heading.
        var clipped = "q\n1 450 603 100 re W n\n1 1 1 rg\n1 450 603 331 re\nf\nQ\n";
        using var doc = Tag("q\n" + Heading + Body + clipped + "Q\n");
        Assert.Equal(1, Read(doc, "OUR OTHER MATERIAL"));
        Assert.Equal(0, Read(doc, "Call for details of the new edition"));
    }
}
