using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of text drawn with a drop shadow: the dark copy a slide draws a little off under each text is
/// an artifact, and the text is read once - a table whose shadows are all drawn before its rows included. The same words
/// set again further off are text, and so is a copy level with its text (a face made bold by drawing it twice).</summary>
public class AutoTagShadowTests
{
    /// <summary>A landscape Letter page drawing <paramref name="content"/> with F1 Courier (0.6 of the size per character).</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 792 612] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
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

    private static string Text(double x, double y, string text, double size, string colour)
        => FormattableString.Invariant($"BT {colour} rg /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    private const string Black = "0 0 0";
    private const string Yellow = "1 1 0.4";

    // A slide's table: a name and two figures on each row, 32 pt apart, in 24 pt type.
    private static readonly (string Name, string Size, string Share)[] Rows =
    {
        ("Cereals", "7,500", "33"), ("Yogurt", "2,030", "35"), ("Desserts", "1,080", "41"), ("Popcorn", "690", "24"),
    };

    /// <summary>The table's rows drawn in <paramref name="colour"/>, each <paramref name="dx"/>, <paramref name="dy"/> off its place.</summary>
    private static string Table(string colour, double dx, double dy)
        => string.Concat(Rows.Select((row, i) => Text(90 + dx, 400 - 32 * i + dy, row.Name, 24, colour) + Text(400 + dx, 400 - 32 * i + dy, row.Size, 24, colour)
                                                 + Text(560 + dx, 400 - 32 * i + dy, row.Share, 24, colour)));

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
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

    [Theory]
    // (the shadow under its text to the right, as a slide sets it, or to the left)
    [InlineData(2.25)]
    [InlineData(-2.25)]
    public void ATableDrawnWithItsShadowsFirstReadsEachOfItsTextsOnce(double dx)
    {
        // As a slide draws it: the title's shadow and the title, then every row's shadow, then every row.
        var content = Text(200 + dx, 500 - 2.25, "GARDEN POSITIONS", 36, Black) + Text(200, 500, "GARDEN POSITIONS", 36, Yellow)
                      + Table(Black, dx, -2.25) + Table(Yellow, 0, 0);
        using var doc = Tag(Build(content));
        Assert.Equal(1, Read(doc, "GARDEN POSITIONS"));
        foreach (var row in Rows)
            Assert.All(new[] { row.Name, row.Size, row.Share }, text => Assert.Equal(1, Read(doc, text)));
    }

    /// <summary>A stroke 6 points wide from one point to another, drawn as the slide draws each: in a state of its own.</summary>
    private static string Stroke(string colour, double x0, double y0, double x1, double y1)
        => FormattableString.Invariant($"q 1 0 0 1 0.24 0.24 cm 6 w 1 J {colour} RG {x0} {y0} m {x1} {y1} l S Q\n");

    [Fact]
    public void APanelOfTickMarksDrawnWithShadowsIsOneFigureHoldingItsLabels()
    {
        // A slide's panel, as its producer draws it: a dark box - the panel's shadow - and over it, a little off, the
        // panel filled and framed; the rows' names, every shadow first and then every name; three underlined heads, each
        // with its shadow and the shadow's underline; a tick under each head on every row, each of two strokes over their
        // shadows. Its lines stand in the panel's box and in a head's underline at once: read as the rows of boxes side by
        // side, each shadow was cut into a line of text, and the panel's labels were paragraphs reading every label twice
        // beside the picture of the panel.
        var heads = new[] { (300.0, "Summer Fruit"), (464.25, "Potted"), (568.5, "Strawberries") };
        var names = new[] { (370.5, "Watering Cans"), (316.5, "Wheelbarrows"), (262.5, "Storehouse"), (208.5, "Herb Gardens"), (176.25, "Beanpoles") };
        var content = "0 g 69.75 145.5 660.75 306.75 re f\nq 1 0 0 1 0.24 0.24 cm 0 0 0.4 rg 0.75 w 1 1 1 RG 66 150 660 306 re b* Q\n"
                      + string.Concat(names.Select(n => Text(81.75, n.Item1 - 3, n.Item2, 24, Black)))
                      + string.Concat(names.Select(n => Text(79.5, n.Item1, n.Item2, 24, "1 1 1")))
                      + string.Concat(heads.Select(h => Text(h.Item1 + 2.25, 421.5, h.Item2, 18, Black)
                                                        + FormattableString.Invariant($"0 0 0 rg {h.Item1 + 2.25} 416.25 {h.Item2.Length * 10.8} 2.25 re f\n")
                                                        + Text(h.Item1, 423.75, h.Item2, 18, "1 1 1")
                                                        + FormattableString.Invariant($"1 1 1 rg {h.Item1} 418.5 {h.Item2.Length * 10.8} 2.25 re f\n")))
                      + string.Concat(new[] { 354.0, 484.5, 615.0 }.SelectMany(x => new[] { 375.0, 316.5, 256.5, 196.5 }.Select(y =>
                          Stroke(Black, x + 2.25, y - 2.25, x + 17.25, y - 17.25) + Stroke("1 0.8 0", x, y, x + 15, y - 15)
                          + Stroke(Black, x + 18.75, y - 18.75, x + 35.25, y + 24.75) + Stroke("1 0.8 0", x + 16.5, y - 16.5, x + 33, y + 27))));
        using var doc = Tag(Build(content));
        var elements = doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true);
        var labels = heads.Select(h => h.Item2).Concat(names.Select(n => n.Item2)).ToList();
        // (no paragraph reads a label: each is in the figure, with the panel)
        Assert.DoesNotContain(elements.Where(e => e is not FigureElement).SelectMany(e => e.GetMarkedContent(false)), i => labels.Contains(i.Text.Trim()));
        var figure = Assert.Single(elements.OfType<FigureElement>());
        Assert.All(labels, label => Assert.Contains(figure.GetMarkedContent(false), i => i.Text.Trim() == label));
    }

    [Theory]
    // (the second label a little lower than the first, or a little higher)
    [InlineData(-3)]
    [InlineData(3)]
    public void ALabelSetALittleOffItsNeighboursBaselineIsReadThoughItsOwnShadowStandsNearer(double dy)
    {
        // Two labels of a chart side by side, the second three points off the first's baseline: one line of the page, on
        // the baseline of one of them. The other is shown nearer to its own shadow's baseline, 2.25 points under it, than
        // to that line's: the shadow takes the show that draws it and no other, and both labels are read.
        var content = Text(202.25, 297.75, "Orchard Mills", 24, Black) + Text(200, 300, "Orchard Mills", 24, Yellow)
                      + Text(452.25, 297.75 + dy, "Millstone", 24, Black) + Text(450, 300 + dy, "Millstone", 24, Yellow);
        using var doc = Tag(Build(content));
        var read = string.Concat(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).SelectMany(e => e.GetMarkedContent(false)).Select(i => i.Text));
        Assert.Equal(1, read.Split(new[] { "Orchard Mills" }, StringSplitOptions.None).Length - 1);
        Assert.Equal(1, read.Split(new[] { "Millstone" }, StringSplitOptions.None).Length - 1);
    }

    /// <summary>A slide's bold text, drawn three times: its shadow, a dark copy nearer under it, and the text.</summary>
    private static string Thrice(double x, double y, string text)
        => Text(x + 2.25, y - 2.25, text, 20, Black) + Text(x + 0.75, y - 0.75, text, 20, Black) + Text(x, y, text, 20, Yellow);

    [Fact]
    public void TextsOverTwoShadowsEachAreReadOnceWhereOnesFarShadowIsLevelWithTheOthersNearOne()
    {
        // Two heads of a chart, each of two lines, each line drawn three times; the right head stands a point and a half
        // lower than the left one, so the left head's far shadow and the right head's near one share a baseline, off their
        // texts by different amounts. Each is a shadow all the same, and each text is read once.
        var content = Thrice(175.5, 406.5, "Orchard Mills") + Thrice(156, 382.5, "Garden Vegetables")
                      + Thrice(492, 405, "Millstone") + Thrice(450, 381, "Garden Vegetables");
        using var doc = Tag(Build(content));
        var read = string.Concat(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).SelectMany(e => e.GetMarkedContent(false)).Select(i => i.Text));
        int Times(string text) => read.Split(new[] { text }, StringSplitOptions.None).Length - 1;
        Assert.Equal(1, Times("Orchard Mills"));
        Assert.Equal(1, Times("Millstone"));
        Assert.Equal(2, Times("Garden Vegetables"));
    }

    [Fact]
    public void TheSameWordsSetAgainALineUnderAreText()
    {
        // (no shadow: the copy stands a line's pitch under, far further off than a shadow falls)
        var content = Text(90, 400, "Cereals", 24, Black) + Text(90, 368, "Cereals", 24, Black) + Text(90, 336, "Yogurt", 24, Black);
        using var doc = Tag(Build(content));
        Assert.Equal(2, Read(doc, "Cereals"));
    }

    [Fact]
    public void ACopyLevelWithItsTextIsNoShadow()
    {
        // (a face made bold by drawing its text twice, a hair apart along the line: both are the line's text, as they were)
        var content = Text(90.6, 400, "Cereals", 24, Black) + Text(90, 400, "Cereals", 24, Black) + Text(90, 336, "Yogurt", 24, Black);
        using var doc = Tag(Build(content));
        var read = string.Concat(doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).SelectMany(e => e.GetMarkedContent(false)).Select(i => i.Text));
        Assert.Equal(2, read.Split(new[] { "Cereals" }, StringSplitOptions.None).Length - 1);
    }
}
