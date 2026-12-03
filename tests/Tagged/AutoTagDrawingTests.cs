using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of drawings: a cluster of painted paths with its labels is a Figure
/// stating its box, its content read back as a drawing; a frame round a paragraph is none.</summary>
public class AutoTagDrawingTests
{
    private static byte[] Build(params string[] pages)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [" + string.Join(" ", pages.Select((_, i) => $"{4 + 2 * i} 0 R")) + $"] /Count {pages.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        foreach (var content in pages)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {objects.Count + 2} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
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

    private static readonly string[] BodyLines =
    {
        "Amber meadows lie beyond the northern fjord where willow and juniper grow along",
        "the quiet valley floor and the slopes above it, and the river turns east under",
        "the ridge before it reaches the lake, whose shore the road follows for a mile.",
    };

    private static string Body(double top)
        => FormattableString.Invariant($"BT /F1 12 Tf 72 {top} Td ") + string.Join(" 0 -14 Td ", BodyLines.Select(l => $"({l}) Tj")) + " ET\n";

    /// <summary>A bar chart 200 x 150 pt at (100, 400): an axis, six bars, two labels.</summary>
    private const string Chart =
        "0.5 w 100 400 m 300 400 l S 100 400 m 100 550 l S\n"
        + "0.2 0.4 0.8 rg 110 400 20 60 re f 140 400 20 90 re f 170 400 20 120 re f 200 400 20 70 re f 230 400 20 100 re f 260 400 20 40 re f\n"
        + "BT /F1 8 Tf 110 390 Td (2019) Tj 150 0 Td (2024) Tj ET\n"
        + "BT /F1 8 Tf 60 470 Td (rate) Tj ET\n";

    private const string Caption = "BT /F1 10 Tf 100 372 Td (Figure 1. Rates by year.) Tj ET\n";

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    private static string Text(StructureElement el) => string.Concat(el.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Text).Select(i => i.Text));

    [Fact]
    public void AClusterOfPathsWithItsLabelsIsAFigureStatingItsBox()
    {
        using var doc = Tag(Build(Body(700) + Chart + Caption));
        var root = doc.TaggedContent.StructTreeRootElement;
        var figure = Assert.Single(root.FindElements<FigureElement>(true));
        var items = figure.GetMarkedContent(true);
        var drawing = Assert.Single(items, i => i.Kind == MarkedContentKind.Drawing);
        Assert.InRange(drawing.Rectangle.LLX, 99, 101);
        Assert.InRange(drawing.Rectangle.URX, 299, 301);
        Assert.InRange(drawing.Rectangle.LLY, 399, 401);
        Assert.InRange(drawing.Rectangle.URY, 549, 551);
        // The labels are the figure's, not the page's text.
        Assert.Contains("2019", Text(figure));
        // The figure row's own paragraph holds the figure; no OTHER paragraph holds its labels.
        var text = root.FindElements<ParagraphElement>(true).Where(p => p.FindElements<FigureElement>(true).Count == 0).ToList();
        Assert.DoesNotContain(text, p => Text(p).Contains("2019") || Text(p).Contains("rate"));
        Assert.Contains(text, p => Text(p).StartsWith("Figure 1."));
        var box = figure.Attributes.GetAttributes(AttributeOwnerStandard.Layout).GetAttribute(AttributeKey.BBox)?.GetArrayNumberValue();
        Assert.NotNull(box);
        // The stated box takes the labels beside the paths in: the "rate" label starts at x 60.
        Assert.InRange(box![0]!.Value, 59, 61);
        Assert.InRange(box[3]!.Value, 549, 551);
    }

    /// <summary>A circle of radius <paramref name="r"/> round (<paramref name="x"/>, <paramref name="y"/>):
    /// four curves.</summary>
    private static string Circle(double x, double y, double r)
    {
        var k = 0.5523 * r;
        return FormattableString.Invariant($"{x + r} {y} m {x + r} {y + k} {x + k} {y + r} {x} {y + r} c {x - k} {y + r} {x - r} {y + k} {x - r} {y} c ")
               + FormattableString.Invariant($"{x - r} {y - k} {x - k} {y - r} {x} {y - r} c {x + k} {y - r} {x + r} {y - k} {x + r} {y} c h ");
    }

    [Fact]
    public void AnEmblemOfAFewShapesFilledWholeIsAFigure()
    {
        // Three shapes, each two rings filled at once (sixteen curves among them all): a logo beside the title.
        var emblem = "0 0 0 rg " + Circle(450, 750, 12) + Circle(450, 750, 6) + "f* "
                     + Circle(480, 750, 12) + Circle(480, 750, 6) + "f* "
                     + Circle(510, 750, 12) + Circle(510, 750, 6) + "f*\n";
        using var doc = Tag(Build(Body(700) + emblem));
        var root = doc.TaggedContent.StructTreeRootElement;
        var figure = Assert.Single(root.FindElements<FigureElement>(true));
        var drawing = Assert.Single(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing);
        Assert.InRange(drawing.Rectangle.LLX, 437, 439);
        Assert.InRange(drawing.Rectangle.URX, 521, 523);
    }

    /// <summary>A plate: a frame 400 x 660 pt at (100, 100), reaching into the band at the page's head, and
    /// <paramref name="blocks"/> blocks filled within it in rows from its foot up.</summary>
    private static string Plate(int blocks)
        => "0.5 w 100 100 400 660 re S\n0.2 0.4 0.8 rg "
           + string.Concat(Enumerable.Range(0, blocks).Select(i => $"{110 + i % 10 * 38} {110 + i / 10 * 50} 30 40 re f ")) + "\n";

    [Fact]
    public void PagesOfArtworkEachDrawnWithinTheSameFrameAreEachAFigure()
    {
        // Three plates: one frame at one place on every page, a drawing of its own within it on each - no running logo.
        using var doc = Tag(Build(Plate(12), Plate(27), Plate(41)));
        var drawn = doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true)
            .SelectMany(f => f.GetMarkedContent(true)).Where(i => i.Kind == MarkedContentKind.Drawing).Select(i => i.Page!.Number).Distinct().OrderBy(n => n);
        Assert.Equal(new[] { 1, 2, 3 }, drawn);
    }

    [Fact]
    public void AnEmblemDrawnAlikeAtTheHeadOfEveryPageIsNoFigure()
    {
        // The same emblem over every page's text: a running logo, drawn alike page after page.
        var emblem = "0 0 0 rg " + Circle(450, 750, 12) + Circle(450, 750, 6) + "f* "
                     + Circle(480, 750, 12) + Circle(480, 750, 6) + "f* "
                     + Circle(510, 750, 12) + Circle(510, 750, 6) + "f*\n";
        using var doc = Tag(Build(Body(700) + emblem, Body(700) + emblem, Body(700) + emblem));
        Assert.Empty(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
    }

    [Fact]
    public void AFrameRoundAParagraphIsNoFigure()
    {
        var frame = "0.5 w 66 654 m 520 654 l 520 712 l 66 712 l h S\n";
        using var doc = Tag(Build(Body(700) + frame));
        var root = doc.TaggedContent.StructTreeRootElement;
        Assert.Empty(root.FindElements<FigureElement>(true));
        Assert.Contains(root.FindElements<ParagraphElement>(true), p => Text(p).StartsWith("Amber meadows"));
    }

    /// <summary>A box ruled with its four sides each filled as a 1 pt mitred band, as a report writer draws them.</summary>
    private static string RuledBox(double x0, double y0, double x1, double y1)
        => FormattableString.Invariant($"{x0 - 0.5} {y0 - 0.5} m {x0 - 0.5} {y1 + 0.5} l {x0 + 0.5} {y1 - 0.5} l {x0 + 0.5} {y0 + 0.5} l h f* ")
           + FormattableString.Invariant($"{x1 + 0.5} {y0 - 0.5} m {x1 + 0.5} {y1 + 0.5} l {x1 - 0.5} {y1 - 0.5} l {x1 - 0.5} {y0 + 0.5} l h f* ")
           + FormattableString.Invariant($"{x0 - 0.5} {y0 - 0.5} m {x1 + 0.5} {y0 - 0.5} l {x1 - 0.5} {y0 + 0.5} l {x0 + 0.5} {y0 + 0.5} l h f* ")
           + FormattableString.Invariant($"{x0 - 0.5} {y1 + 0.5} m {x1 + 0.5} {y1 + 0.5} l {x1 - 0.5} {y1 - 0.5} l {x0 + 0.5} {y1 - 0.5} l h f*\n");

    private static readonly (string Label, string Value)[] FieldFacts =
    {
        ("Grower", "Farms Ryan"), ("Farm Name", "Ryan Farm Partnership"), ("Farm Size", "1562.2 acres"),
        ("Field Name", "Matter"), ("Field Size", "145.8 acres"), ("Crop", "Corn"), ("Hybrid", "DKC62-97RIB"),
    };

    private static readonly string[] SoilCodes = { "86", "L84A", "L163A", "L201A", "421B", "423", "954B2", "L83A" };

    [Fact]
    public void BoxesRuledRoundAPagesHeadingMapAndLegendAreNoFigure()
    {
        // A map report's page: a heading grid of three ruled boxes - the title, a logo's, the field's facts on white
        // grounds - 4.7 pt over a box for the map and one for its legend, coloured squares with a soil code beside each;
        // a ruled footer. The boxes touch within a drawing's gap, the squares stand inside their union: still text.
        var page = new System.Text.StringBuilder("0 0.498 0.125 rg ");
        page.Append(RuledBox(72, 654.8, 307.3, 720)).Append(RuledBox(72, 620.8, 307.3, 654.8)).Append(RuledBox(312.9, 620.8, 539.7, 720));
        page.Append(RuledBox(72, 280.6, 417.8, 615.1)).Append(RuledBox(417.8, 280.6, 539.7, 615.1)).Append(RuledBox(72, 79.1, 540, 101.8));
        page.Append("BT /F1 22 Tf 143 680 Td (Soil Map) Tj ET\n");
        for (var i = 0; i < FieldFacts.Length; i++)
        {
            var y = 702 - i * 11.6;
            page.Append(FormattableString.Invariant($"1 1 1 rg 398 {y - 2} 136.3 11.5 re f 0 0 0 rg "))
                .Append(FormattableString.Invariant($"BT /F1 10 Tf 319 {y} Td ({FieldFacts[i].Label}) Tj 79 0 Td ({FieldFacts[i].Value}) Tj ET\n"));
        }
        page.Append("BT /F1 9 Tf 460 598 Td (MUSYM) Tj ET\n");
        for (var i = 0; i < SoilCodes.Length; i++)
        {
            var y = 554.5 - i * 26.6;
            page.Append(FormattableString.Invariant($"0.75 0.4 0.29 rg 449 {y} 19.3 26.6 re f 1 1 1 rg 449 {y - 8.5} 19.3 17 re f 0 0 0 rg "))
                .Append(FormattableString.Invariant($"BT /F1 9 Tf 485 {y + 12.5} Td ({SoilCodes[i]}) Tj ET\n"));
        }
        page.Append("BT /F1 10 Tf 197 86 Td (Prepared on 05/16/2016 by Tom Ryan) Tj ET\n");

        using var doc = Tag(Build(page.ToString()));
        var root = doc.TaggedContent.StructTreeRootElement;
        Assert.DoesNotContain(root.FindElements<FigureElement>(true), f => f.GetMarkedContent(true).Any(i => i.Kind == MarkedContentKind.Drawing));
        var text = string.Concat(root.FindElements<StructureElement>(true).Where(e => e is ParagraphElement or TableTDElement).Select(Text));
        Assert.Contains("Soil Map", text);
        Assert.Contains("Ryan Farm Partnership", text);
        Assert.All(SoilCodes, code => Assert.Contains(code, text));
    }
}
