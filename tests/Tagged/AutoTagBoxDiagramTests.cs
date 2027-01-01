using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a diagram of boxes: components in their groups in the diagram's frame, each box drawn for
/// itself, filled and stroked, with the page's text over and under it. The boxes' edges are no table's rules; the diagram
/// is a figure holding its labels, a label a share of the diagram wide among them.</summary>
public class AutoTagBoxDiagramTests
{
    /// <summary>Letter pages drawing each of <paramref name="contents"/> with F1 Courier (6 pt per character at 10 pt) and F2 its bold.</summary>
    private static byte[] Build(params string[] contents)
    {
        var kids = string.Join(" ", contents.Select((_, i) => $"{4 + 2 * i} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {contents.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
        };
        for (var i = 0; i < contents.Length; i++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {5 + 2 * i} 0 R /Resources << /Font << /F1 3 0 R /F2 {4 + 2 * contents.Length} 0 R >> >> >>");
            objects.Add($"<< /Length {contents[i].Length} >>\nstream\n{contents[i]}\nendstream");
        }
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Bold /Encoding /WinAnsiEncoding >>");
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

    private static string Text(double x, double y, string text, string face = "F1")
        => FormattableString.Invariant($"BT /{face} 10 Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>A box filled and stroked, as a drawing program writes it.</summary>
    private static string Box(double x, double y, double w, double h, string fill)
        => FormattableString.Invariant($"q {fill} rg 0.14 0.23 0.5 RG 0.489 w {x} {y} {w} {h} re B Q\n");

    private static string Page()
    {
        var s = new System.Text.StringBuilder();
        s.Append(Text(134, 700, "The drawing below sets out the rooms of an ordinary workshop that keeps")).Append(Text(134, 688, "the looms on two floors."));
        // The diagram's frame, three groups in it, boxes in each group; a title a share of the frame wide.
        s.Append(Box(60, 380, 475, 290, "1 1 1"));
        foreach (var x in new[] { 74.0, 232, 389 }) s.Append(Box(x, 396, 133, 250, "0.9 0.93 0.94"));
        s.Append(Text(66, 652, "Moving the looms into the weavers' old brick storehouse"));
        s.Append(Text(78, 630, "Spinning rooms")).Append(Text(236, 630, "Dyeing cellar")).Append(Text(393, 630, "Weaving hall"));
        var labels = new[] { "Wool store", "Pattern library", "Finished cloth" };
        for (var r = 0; r < labels.Length; r++)
        {
            var y = 577 - 56 * r;
            s.Append(Box(80, y, 121, 32, "1 1 1")).Append(Text(86, y + 12, labels[r]));
            s.Append(Box(238, y, 121, 32, "1 1 1")).Append(Text(244, y + 12, "Database " + (r + 1)));
            s.Append(Box(395, y, 121, 32, "1 1 1")).Append(Text(401, y + 12, "Application " + (r + 1)));
        }
        s.Append(Text(134, 350, "In the storehouse, there must be all the rooms the drawing shows before you"));
        s.Append(Text(134, 338, "bring in the looms."));
        return s.ToString();
    }

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    [Fact]
    public void BoxesInTheirGroupsInAFrameAreADiagramNoTable()
    {
        var doc = Tag(Build(Page()));
        var root = doc.TaggedContent.StructTreeRootElement;
        string TextOf(StructureElement e) => string.Join(" ", e.GetMarkedContent(true).Select(i => i.Text.Trim()));
        Assert.Empty(root.FindElements<TableElement>(true));
        var figure = Assert.Single(root.FindElements<FigureElement>(true));
        var held = TextOf(figure);
        // The figure holds its boxes' labels and its wide title; the page's text over and under it stands outside.
        Assert.Contains("Pattern library", held);
        Assert.Contains("Application 3", held);
        Assert.Contains("Moving the looms into the weavers' old brick storehouse", held);
        Assert.DoesNotContain("The drawing below", held);
        Assert.DoesNotContain("In the storehouse", held);
    }

    /// <summary>A diagram of one group: the frame on its shadow, the group's ground of colour in it and the component's
    /// box on the ground (when <paramref name="ground"/>), with a numbered square - five paths in all.</summary>
    private static string OneGroup(bool ground)
    {
        var s = new System.Text.StringBuilder();
        s.Append(Text(134, 700, "You have to oil the wheels of the loom before you can start the belt, as the")).Append(Text(134, 688, "drawing shows."));
        s.Append(Box(137, 536, 371, 115, "0.88 0.87 0.87")).Append(Box(134, 539, 371, 115, "1 1 1"));
        if (ground) s.Append(Box(140, 546, 267, 82, "0.82 0.89 0.9"));
        s.Append("q 0.14 0.23 0.5 rg 140 632 15.5 15.5 re f Q\n");
        s.Append(Text(146, 636, "4")).Append(Text(160, 636, "Loom parts"));
        s.Append(Text(146, 614, "On the floor of the workshop"));
        if (ground) s.Append("q 0.95 0.95 0.95 rg 0.14 0.12 0.13 RG 0.438 w [0.875 1.313] 0 d 146 552 140 58 re B Q\n");
        s.Append(Text(152, 595, "Shuttle carrier")).Append(Text(152, 583, "rails")).Append(Text(152, 568, "Oil them if they stick"));
        s.Append(Text(134, 500, "In the storehouse, there must be all the rooms the drawing shows before you"));
        s.Append(Text(134, 488, "bring in the looms."));
        return s.ToString();
    }

    [Fact]
    public void ABoxOnAGroundInAFrameIsADiagramHoweverFewItsPaths()
    {
        var doc = Tag(Build(OneGroup(ground: true)));
        var root = doc.TaggedContent.StructTreeRootElement;
        var figure = Assert.Single(root.FindElements<FigureElement>(true));
        var held = string.Join(" ", figure.GetMarkedContent(true).Select(i => i.Text.Trim()));
        Assert.Contains("Loom parts", held);
        Assert.Contains("On the floor of the workshop", held);
        Assert.Contains("Oil them if they stick", held);
        Assert.DoesNotContain("You have to oil", held);
        Assert.DoesNotContain("In the storehouse", held);
    }

    [Fact]
    public void ATextBoxOnItsShadowStaysText()
    {
        // (no ground of colour set in the frame, no box on it: a box round a few lines of the page's text)
        var doc = Tag(Build(OneGroup(ground: false)));
        Assert.Empty(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
    }
}
