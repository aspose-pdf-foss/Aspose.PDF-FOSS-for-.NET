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
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {objects.Count + 2} 0 R /Resources << /Font << /F1 3 0 R >> /XObject << /Im1 {4 + 2 * pages.Length} 0 R >> /Shading << /Sh1 {5 + 2 * pages.Length} 0 R >> >> >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        objects.Add("<< /Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /Length 4 >>\nstream\n\u0010 0@\nendstream");
        // (a gradient from teal to dark teal across the page, as a logo's rings are painted)
        objects.Add("<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 612 0] /Extend [true true] /Function << /FunctionType 2 /Domain [0 1] /C0 [0.2 0.6 0.7] /C1 [0.1 0.3 0.4] /N 1 >> >>");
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

    /// <summary>A line chart on a grid 300 x 210 pt at (100, 380), as a spreadsheet draws one: the grid's lines stroked
    /// one by one in grey, seven down and eight across; the values' line stroked aslant from point to point over the grid,
    /// each point a dot with its letter beside it; the tick values left of the grid and under it; and in the grid's upper
    /// right a ruled panel of the points' values, a row of each point's density and offset.</summary>
    private static string LineChart()
    {
        var c = new System.Text.StringBuilder("0.85 G 0.6 w\n");
        for (var x = 0; x <= 6; x++) c.Append(FormattableString.Invariant($"{100 + 50 * x} 380 m {100 + 50 * x} 590 l S\n"));
        for (var y = 0; y <= 7; y++) c.Append(FormattableString.Invariant($"100 {380 + 30 * y} m 400 {380 + 30 * y} l S\n"));
        var points = new[] { (110.0, 575.0), (160.0, 500.0), (210.0, 470.0), (260.0, 440.0), (310.0, 410.0), (360.0, 395.0) };
        c.Append("0.3 0.5 0.75 RG 1.4 w ").Append(FormattableString.Invariant($"{points[0].Item1} {points[0].Item2} m "));
        foreach (var (x, y) in points.Skip(1)) c.Append(FormattableString.Invariant($"{x} {y} l "));
        c.Append("S\n0.3 0.5 0.75 rg\n");
        foreach (var (x, y) in points) c.Append(Circle(x, y, 2.5));
        for (var k = 0; k < points.Length; k++)
            c.Append(FormattableString.Invariant($"BT /F1 11 Tf {points[k].Item1 - 3} {points[k].Item2 - 16} Td ({(char)('A' + k)}) Tj ET\n"));
        for (var y = 0; y <= 7; y++) c.Append(FormattableString.Invariant($"BT /F1 9 Tf 80 {377 + 30 * y} Td (-{120 - 10 * y}) Tj ET\n"));
        for (var x = 0; x <= 6; x++) c.Append(FormattableString.Invariant($"BT /F1 9 Tf {96 + 50 * x} 366 Td ({(int)System.Math.Pow(10, x)}) Tj ET\n"));
        c.Append("0 G 0.6 w\n");
        for (var r = 0; r <= points.Length; r++) c.Append(FormattableString.Invariant($"290 {580 - 12 * r} m 390 {580 - 12 * r} l S\n"));
        foreach (var x in new[] { 290, 320, 355, 390 }) c.Append(FormattableString.Invariant($"{x} 580 m {x} {580 - 12 * points.Length} l S\n"));
        for (var r = 0; r < points.Length; r++)
            c.Append(FormattableString.Invariant($"BT /F1 7 Tf 300 {571 - 12 * r} Td ({(char)('A' + r)}) Tj 30 0 Td (-{32 + 10 * r}) Tj 40 0 Td ({(int)System.Math.Pow(10, r + 1)}) Tj ET\n"));
        return c.ToString();
    }

    [Fact]
    public void AGridALineOfValuesIsPlottedOverIsAChartNoTable()
    {
        using var doc = Tag(Build(Body(700) + LineChart() + "BT /F1 12 Tf 200 330 Td (FIGURE 1. Terminal phase noise.) Tj ET\n"));
        var root = doc.TaggedContent.StructTreeRootElement;
        // The grid is the chart's, its points' letters and its tick values the figure's labels: no table of them.
        Assert.Empty(root.FindElements<TableElement>(true));
        var figure = Assert.Single(root.FindElements<FigureElement>(true));
        Assert.Contains("C", Text(figure));
        Assert.Contains("-90", Text(figure));
        var text = root.FindElements<ParagraphElement>(true).Where(p => p.FindElements<FigureElement>(true).Count == 0).ToList();
        Assert.Contains(text, p => Text(p).StartsWith("FIGURE 1."));
    }

    [Fact]
    public void ARuleToWriteOnJustOverADrawingIsItsLinesNotTheDrawings()
    {
        // A label and the rule its answer is written on, drawn in two pieces, 10 pt over the chart's top.
        const string field = "BT /F1 9 Tf 100 562 Td (Signed for the buyer by:) Tj ET\n0 g 198 560.6 52 0.6 re f 250 560.6 50 0.6 re f\n";
        using var doc = Tag(Build(Body(700) + field + Chart + Caption));
        var root = doc.TaggedContent.StructTreeRootElement;
        var figure = Assert.Single(root.FindElements<FigureElement>(true));
        Assert.All(figure.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Drawing), d => Assert.InRange(d.Rectangle.URY, 549, 551));
        Assert.DoesNotContain("Signed", Text(figure));
        Assert.Contains(root.FindElements<ParagraphElement>(true), e => Text(e).StartsWith("Signed for the buyer by:"));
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

    /// <summary>A publisher's logo at the page's head, as a typesetter exports one: an emblem of two rings 50 pt wide at
    /// (470, 700) - each ring's upper and lower half a gradient painted through the ring's outline (`W* n`, `sh`), no
    /// path filled - and under it the publisher's name in seven letters drawn as filled outlines in
    /// <paramref name="ink"/>, 9 pt tall.</summary>
    private static string ShadedLogo(string ink)
    {
        var c = new System.Text.StringBuilder();
        foreach (var x in new[] { 487, 503 })
            foreach (var half in new[] { "470 725 50 25 re", "470 700 50 25 re" })
                c.Append("q ").Append(Circle(x, 725, 17)).Append(Circle(x, 725, 9)).Append("W* n ").Append(half).Append(" W n /Sh1 sh Q\n");
        c.Append(ink).Append(' ');
        for (var k = 0; k < 7; k++) c.Append(Circle(474 + 7 * k, 700, 3.5)).Append("f ");
        return c.Append('\n').ToString();
    }

    [Fact]
    public void ALogoWhoseEmblemIsGradientsPaintedThroughItsOutlineIsAFigureOfThemAll()
    {
        using var doc = Tag(Build(Body(600) + ShadedLogo("0.35 0.35 0.36 rg")));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        var drawing = Assert.Single(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing);
        // The emblem's rings are the drawing's, over the name: from the name's foot (696.5) to the rings' top (742).
        Assert.InRange(drawing.Rectangle.LLY, 696, 697);
        Assert.InRange(drawing.Rectangle.URY, 741, 743);
    }

    [Fact]
    public void AGradientBandAHeadingStandsOnBesideAChartIsNoPartOfIt()
    {
        // A band 240 x 20 pt shaded grey to dark through its rectangle (`re W n`, `sh`; the rectangle drawn from its right
        // corner leftward, as a typesetter writes it) 10 pt right of the chart, its heading set on it: the heading's
        // ground, as a filled band is.
        var band = "q 550 500 -240 20 re W n /Sh1 sh Q\nBT /F1 12 Tf 320 505 Td (Linked basics 10-2: the software that draws it) Tj ET\n";
        using var doc = Tag(Build(Body(700) + Chart + band));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        var box = figure.Attributes.GetAttributes(AttributeOwnerStandard.Layout).GetAttribute(AttributeKey.BBox)?.GetArrayNumberValue();
        Assert.NotNull(box);
        Assert.InRange(box![2]!.Value, 299, 301);
        Assert.DoesNotContain("Linked", Text(figure));
        // Nor does the heading's paragraph read the band as a drawing of its own.
        Assert.DoesNotContain(doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing && i.Rectangle.URX > 301);
    }

    [Fact]
    public void ADrawingAGradientPaintsIsInNoOneColour()
    {
        // The name in black, the colour a gradient's paint would be read in had it one.
        using var doc = Tag(Build(Body(600) + ShadedLogo("0 0 0 rg")));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        var drawing = Assert.Single(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing);
        Assert.Null(drawing.ForegroundColor);
    }

    /// <summary>A sheet of covers, as a publisher's advertisement page draws one: five rows of five tiles 92 x 122.4 pt,
    /// 10 pt apart, each a picture clipped to its tile with a thin border stroked round it; a grey band across the
    /// page's head behind the top row; in place of the six middle tiles of the third and fourth rows a pale panel with
    /// an emblem of two rings and a line of text on it; and the top row's first cover drawn in dots, a row of them
    /// running out past both sides of its tile, clipped to it.</summary>
    private static string CoverSheet()
    {
        var c = new System.Text.StringBuilder("0.5 g 0 622 612 128 re f\n0.9 g 152 314.8 296 254.8 re f\n");
        c.Append("0.2 0.5 0.4 rg ").Append(Circle(280, 460, 30)).Append(Circle(280, 460, 18)).Append("f* ")
            .Append(Circle(320, 460, 30)).Append(Circle(320, 460, 18)).Append("f*\n");
        c.Append("BT /F1 13 Tf 0 g 229 390 Td (Submit your papers at) Tj ET\n");
        for (var row = 0; row < 5; row++)
            for (var col = 0; col < 5; col++)
            {
                if (row is 2 or 3 && col is 1 or 2 or 3) continue;
                var tile = FormattableString.Invariant($"{50 + 102 * col} {50 + 132.4 * row} 92 122.4 re");
                c.Append("q ").Append(tile).Append(" W n ");
                if (row == 4 && col == 0)
                    c.Append("0.3 g ").Append(string.Concat(Enumerable.Range(0, 12).Select(k => Circle(20 + 15 * k, 660, 5) + "f ")));
                else c.Append(FormattableString.Invariant($"100 0 0 130 {46 + 102 * col} {46 + 132.4 * row} cm /Im1 Do"));
                c.Append(" Q\n0.4 G 0.08 w ").Append(tile).Append(" S\n");
            }
        return c.ToString();
    }

    [Fact]
    public void APanelAmongASheetOfFramedCoversIsAFigureAndSoIsACoverDrawnWithinItsFrame()
    {
        using var doc = Tag(Build(CoverSheet()));
        var root = doc.TaggedContent.StructTreeRootElement;
        var drawn = root.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Drawing).Select(i => i.Rectangle).ToList();
        // The panel with its emblem: one figure over the panel's box, the line set on it its text.
        var panel = drawn.Where(r => r.LLY < 575).ToList();
        Assert.NotEmpty(panel);
        Assert.InRange(panel.Min(r => r.LLX), 151, 153);
        Assert.InRange(panel.Max(r => r.URX), 447, 449);
        Assert.InRange(panel.Min(r => r.LLY), 314, 316);
        Assert.InRange(panel.Max(r => r.URY), 569, 571);
        Assert.Contains(root.FindElements<FigureElement>(true), f => Text(f).Contains("Submit your papers"));
        // The cover drawn in dots: a figure of what its tile's clip leaves of them, stating the tile's box - no wider.
        var boxes = root.FindElements<FigureElement>(true).Where(f => f.GetMarkedContent(true).Any(i => i.Kind == MarkedContentKind.Drawing))
            .Select(f => f.Attributes.GetAttributes(AttributeOwnerStandard.Layout).GetAttribute(AttributeKey.BBox)?.GetArrayNumberValue()).ToList();
        var cover = Assert.Single(boxes, b => b is not null && b[1]!.Value >= 575 && b[2]!.Value < 300);
        Assert.InRange(cover![0]!.Value, 49, 51);
        Assert.InRange(cover[2]!.Value, 141, 143);
        Assert.InRange(cover[3]!.Value, 701, 703);
        // The band behind the top row, drawn from side to side of the page.
        Assert.Single(boxes, b => b is not null && b[1]!.Value >= 575 && b[2]!.Value - b[0]!.Value > 600);
    }

    [Fact]
    public void TheCellsOfAFormStandingEdgeToEdgeAreNoSheetOfTiles()
    {
        // A form down the page, as a browser prints one: a panel ruled round in four thin bars, and twenty rows 30 pt
        // tall within it, each value's cell its top and left edges filled as one path, the value in it drawn as the
        // outlines of its letters, one path filled. The cells are of one size as tiles are, with no gap between them:
        // the form stays what it was, one ruling down the page, and no cell of it a figure.
        var c = new System.Text.StringBuilder("0.83 g 20 60 572 1 re f 20 739 572 1 re f 20 60 1 680 re f 591 60 1 680 re f\n0.13 g\n");
        for (var row = 0; row < 20; row++)
        {
            var y = 100 + 30 * row;
            c.Append(FormattableString.Invariant($"306 {y + 30} m 584 {y + 30} l 584 {y + 29} l 306 {y + 29} l h 306 {y + 30} m 307 {y + 30} l 307 {y} l 306 {y} l h f\n"));
            c.Append(string.Concat(Enumerable.Range(0, 5).Select(k => Circle(320 + 10 * k, y + 15, 4)))).Append("f\n");
        }
        using var doc = Tag(Build(c.ToString()));
        Assert.DoesNotContain(doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing);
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
        ("Grower", "Lake Alder"), ("Farm Name", "Alder Lake & Orchards"), ("Farm Size", "2307.5 acres"),
        ("Field Name", "Willow"), ("Field Size", "263.4 acres"), ("Crop", "Oats"), ("Hybrid", "LMB47-35TAV"),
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
        page.Append("BT /F1 10 Tf 197 86 Td (Prepared on 03/27/2031 by the farm) Tj ET\n");

        using var doc = Tag(Build(page.ToString()));
        var root = doc.TaggedContent.StructTreeRootElement;
        Assert.DoesNotContain(root.FindElements<FigureElement>(true), f => f.GetMarkedContent(true).Any(i => i.Kind == MarkedContentKind.Drawing));
        var text = string.Concat(root.FindElements<StructureElement>(true).Where(e => e is ParagraphElement or TableTDElement).Select(Text));
        Assert.Contains("Soil Map", text);
        Assert.Contains("Alder Lake & Orchards", text);
        Assert.All(SoilCodes, code => Assert.Contains(code, text));
    }

    /// <summary>A triangle of a geometry figure 60 pt wide at (<paramref name="x"/>, <paramref name="y"/>): one filled
    /// outline, its corners named.</summary>
    private static string Triangle(double x, double y)
        => FormattableString.Invariant($"0 g {x} {y} m {x + 60} {y} l {x + 30} {y + 50} l h {x + 3} {y + 2} m {x + 30} {y + 46} l {x + 57} {y + 2} l h f*\n")
           + FormattableString.Invariant($"BT /F1 8 Tf {x - 8} {y - 2} Td (B) Tj {72} 0 Td (C) Tj ET\nBT /F1 8 Tf {x + 27} {y + 53} Td (A) Tj ET\n");

    /// <summary>A watermark's letter drawn behind the text: a grey outline with curves, some 90 pt square.</summary>
    private static string Watermark(double x, double y)
        => FormattableString.Invariant($"0.7 g {x} {y} m {x + 90} {y + 20} l {x + 80} {y + 90} l {x + 40} {y + 70} {x + 20} {y + 60} {x} {y + 40} c h f\n");

    [Fact]
    public void AFigureOfOneOutlineRunningAslantIsAFigure()
    {
        // A triangle is one path: no chart's six, but its sides run aslant, as no rule's, frame's or box's do.
        using var doc = Tag(Build(Body(700) + Triangle(100, 500) + Body(440)));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        var drawing = Assert.Single(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing);
        Assert.InRange(drawing.Rectangle.Width, 59, 61);
        Assert.Contains("A", Text(figure));
    }

    [Fact]
    public void ShapesThePagesRepeatBehindTheirTextJoinNoFigureOfAPage()
    {
        // Three pages with the same watermark letter behind their lines; the first draws a triangle the letter reaches.
        var ground = Watermark(120, 430);
        using var doc = Tag(Build(ground + Body(700) + Triangle(100, 500) + Body(470), ground + Body(700) + Body(470), ground + Body(700) + Body(470)));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        var drawing = Assert.Single(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing);
        // The figure is the triangle alone, and the page's lines are its text still.
        Assert.InRange(drawing.Rectangle.Width, 59, 61);
        Assert.DoesNotContain("Amber", Text(figure));
    }

    [Fact]
    public void SlashesStrokedAmongAFormulasLettersAreNoFigure()
    {
        // Two fractions set with a slash each, the slashes drawn as strokes 30 pt long: one edge aslant apiece.
        var slashes = "0.5 w 110 500 m 140 524 l S 110 470 m 140 494 l S\n"
                      + "BT /F1 12 Tf 100 515 Td (l) Tj 44 -12 Td (A) Tj ET\nBT /F1 12 Tf 100 485 Td (l) Tj 44 -12 Td (A) Tj ET\n";
        using var doc = Tag(Build(Body(700) + slashes + Body(430)));
        Assert.Empty(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
    }

    // A circle of a geometry figure: 50 pt across, its outline a ring 0.7 pt wide filled as one path of short edges, as
    // a drawing program flattens it.
    private const double CircleRadius = 25, RingWidth = 0.7, ChordWidth = 1.1;
    private const int RingEdges = 132;

    private static string Ring(double cx, double cy, double radius, bool back)
    {
        var points = Enumerable.Range(0, RingEdges).Select(i => 2 * Math.PI * (back ? RingEdges - i : i) / RingEdges)
            .Select(a => FormattableString.Invariant($"{cx + radius * Math.Cos(a):0.###} {cy + radius * Math.Sin(a):0.###}")).ToList();
        return points[0] + " m " + string.Join(" ", points.Skip(1).Select(p => p + " l")) + " h ";
    }

    /// <summary>A circle centred at (<paramref name="cx"/>, <paramref name="cy"/>) with two chords across it - a rule
    /// along the page under its middle, crossed by a rule up the page, each a thin box filled - its centre's dot, and the
    /// letters set round them: one over the level chord and one under it, within its span.</summary>
    private static string CircleWithChords(double cx, double cy)
        => "0 g " + Ring(cx, cy, CircleRadius, false) + Ring(cx, cy, CircleRadius - RingWidth, true) + "f\n"
           + FormattableString.Invariant($"{cx - 20} {cy - 12} m {cx + 20} {cy - 12} l {cx + 20} {cy - 12 + ChordWidth} l {cx - 20} {cy - 12 + ChordWidth} l h f\n")
           + FormattableString.Invariant($"{cx - 12} {cy - 20} m {cx - 12 + ChordWidth} {cy - 20} l {cx - 12 + ChordWidth} {cy + 20} l {cx - 12} {cy + 20} l h f\n")
           + FormattableString.Invariant($"{cx} {cy} 1.5 1.5 re f\n")
           + FormattableString.Invariant($"BT /F1 8 Tf {cx + 4} {cy - 9} Td (O) Tj ET\nBT /F1 8 Tf {cx - 2} {cy - 21} Td (G) Tj ET\n");

    [Fact]
    public void ACircleWithAChordAcrossItIsAFigure()
    {
        // The circle's outline is one path, its chords two rules: too few paths for a drawing, none of them curved or
        // aslant - a round outline with a rule across it is a geometry figure all the same.
        using var doc = Tag(Build(Body(700) + CircleWithChords(125, 520) + Body(440)));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        Assert.Contains(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing && i.Rectangle.Width is > 49 and < 51);
    }

    [Fact]
    public void ACircleStrokedInFourCurvesWithAChordAcrossItIsAFigure()
    {
        // The circle as a drawing program writes it: four curves stroked, 50 pt across; a chord across it, stroked.
        const double k = 13.807;
        var circle = FormattableString.Invariant($"0.7 w 150 520 m 150 {520 + k} {125 + k} 545 125 545 c {125 - k} 545 100 {520 + k} 100 520 c 100 {520 - k} {125 - k} 495 125 495 c {125 + k} 495 150 {520 - k} 150 520 c h S\n")
                     + "105 508 m 145 508 l S\n";
        using var doc = Tag(Build(Body(700) + circle + Body(440)));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        Assert.Contains(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing && i.Rectangle.Width is > 49 and < 52);
    }

    [Fact]
    public void ARuleUnderTheHeadingOfARoundedFrameMakesNoFigureOfIt()
    {
        // A frame with rounded corners - each flattened to four short edges - and four straight sides, round a heading with a rule under it and
        // two lines of text: its sides run straight along the page, so it is no round outline, and the rule no chord.
        const string frame = "0.5 w 80 470 m 300 470 l 303.83 470.76 l 307.07 472.93 l 309.24 476.17 l 310.00 480.00 l 310 540 l 309.24 543.83 l 307.07 547.07 l 303.83 549.24 l 300.00 550.00 l 80 550 l 76.17 549.24 l 72.93 547.07 l 70.76 543.83 l 70.00 540.00 l 70 480 l 70.76 476.17 l 72.93 472.93 l 76.17 470.76 l 80.00 470.00 l h S\n"
                             + "90 528 m 290 528 l 290 529 l 90 529 l h f\n"
                             + "BT /F1 12 Tf 90 534 Td (Notice to readers) Tj ET\nBT /F1 10 Tf 90 510 Td (The office is closed on Monday.) Tj 0 -14 Td (It opens again on Tuesday.) Tj ET\n";
        using var doc = Tag(Build(Body(700) + frame + Body(440)));
        Assert.Empty(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
    }

    /// <summary>The builder's picture, set at (x, y).</summary>
    private static string Picture(double x, double y, double width, double height)
        => FormattableString.Invariant($"q {width} 0 0 {height} {x} {y} cm /Im1 Do Q\n");

    /// <summary>The outline of a part drawn on under a picture at (x, y): seven strokes reaching 40 pt below it and 50 pt
    /// to its right, a third of them and more within the picture.</summary>
    private static string Outline(double x, double y)
        => FormattableString.Invariant($"0.5 w {x + 10} {y + 60} m {x + 40} {y - 40} l S {x + 40} {y - 40} m {x + 150} {y - 30} l S {x + 150} {y - 30} m {x + 120} {y + 60} l S ")
           + FormattableString.Invariant($"{x + 30} {y + 40} m {x + 130} {y - 20} l S {x + 30} {y - 20} m {x + 130} {y + 40} l S {x + 20} {y + 10} m {x + 140} {y + 20} l S {x + 60} {y + 50} m {x + 90} {y - 35} l S\n");

    [Fact]
    public void APictureADrawingIsDrawnOnFromIsOneFigureWithIt()
    {
        // A photograph 100 x 120 pt at (100, 480) and the outline of the part under it, drawn on from within it.
        using var doc = Tag(Build(Body(700) + Picture(100, 480, 100, 120) + Outline(100, 480) + Body(400)));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        Assert.Contains(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Image);
        Assert.Contains(figure.GetMarkedContent(true), i => i.Kind == MarkedContentKind.Drawing);
    }

    [Fact]
    public void LetteringStartingInADrawingAndRunningOutOfItIsItsLabel()
    {
        // A note of six words in small letters, starting over the chart and ending 20 pt past it: more words than a label
        // beside a drawing has, and still the chart's.
        var note = "BT /F1 7 Tf 250 520 Td (t = 10 mm foam + cloth) Tj ET\n";
        using var doc = Tag(Build(Body(700) + Chart + note + Body(360)));
        var figure = Assert.Single(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true));
        Assert.Contains("foam", Text(figure));
    }

    [Fact]
    public void AScreenShotAndTheLeadersOfTheNotesRoundItStayApart()
    {
        // The same picture and outline, with lines of the page's prose standing where the two together would reach.
        var prose = "BT /F1 12 Tf 105 455 Td (the river turns east under) Tj ET\n";
        using var doc = Tag(Build(Body(700) + Picture(100, 480, 100, 120) + Outline(100, 480) + prose + Body(400)));
        Assert.DoesNotContain(doc.TaggedContent.StructTreeRootElement.FindElements<FigureElement>(true),
            f => f.GetMarkedContent(true).Any(i => i.Kind == MarkedContentKind.Image) && f.GetMarkedContent(true).Any(i => i.Kind == MarkedContentKind.Drawing));
    }

    [Fact]
    public void AMoveThatStartsNoSegmentIsNoPartOfThePathsBox()
    {
        // A box closed and left with a stray move to where the next text starts: the path is as large as the box.
        var identity = new double[] { 1, 0, 0, 1, 0, 0 };
        var box = new List<Aspose.Pdf.Content.PathCommand>
        {
            new(Aspose.Pdf.Content.PathOp.MoveTo, 40, 38), new(Aspose.Pdf.Content.PathOp.LineTo, 572, 38), new(Aspose.Pdf.Content.PathOp.LineTo, 572, 80),
            new(Aspose.Pdf.Content.PathOp.LineTo, 40, 80), new(Aspose.Pdf.Content.PathOp.Close),
        };
        var stray = box.Append(new Aspose.Pdf.Content.PathCommand(Aspose.Pdf.Content.PathOp.MoveTo, 282, 733)).ToList();

        var plain = Aspose.Pdf.Tagged.PageContentScan.PathBox(identity, box)!;
        var withStray = Aspose.Pdf.Tagged.PageContentScan.PathBox(identity, stray)!;
        Assert.Equal(80, plain.URY, 3);
        Assert.Equal(plain.URY, withStray.URY, 3);
        Assert.Equal(plain.LLX, withStray.LLX, 3);
        // (a path of nothing but such a move has no box)
        Assert.Null(Aspose.Pdf.Tagged.PageContentScan.PathBox(identity, [new Aspose.Pdf.Content.PathCommand(Aspose.Pdf.Content.PathOp.MoveTo, 282, 733)]));
    }

    /// <summary>A note of five lines set inside the outline a drawing's leaders span, beside a column of text: two of its
    /// lines stand level with the column's and are read across both, three stand alone.</summary>
    private const string NoteInALeadersReach =
        "BT /F1 12 Tf 72 600 Td (Amber meadows lie beyond the northern fjord) Tj 0 -14 Td (where willow and juniper grow along the) Tj ET\n"
        + "1 w 360 545 m 555 540 l 560 640 l 365 636 l h S 362 590 m 340 560 l 330 575 l S\n"
        + "BT /F1 12 Tf 380 614 Td (The brass fittings are parts) Tj 0 -14 Td (that do not need a coat of varnish) Tj 0 -14 Td (such as hooks, hinges,) Tj"
        + " 0 -14 Td (cleats, buckles, etc.) Tj 0 -14 Td (of these fittings.) Tj ET\n";

    [Fact]
    public void AParagraphADrawingReachesAPartOfStaysThePagesText()
    {
        using var doc = Tag(Build(Body(720) + NoteInALeadersReach));
        var root = doc.TaggedContent.StructTreeRootElement;
        // The note's lines standing alone are no labels of the drawing: two lines of the note are read with the column
        // beside it and stay text, and the drawing took the three between them - every other line of the note.
        var drawn = string.Concat(root.FindElements<FigureElement>(true).Select(Text));
        foreach (var line in new[] { "The brass fittings are parts", "cleats, buckles, etc.", "of these fittings." })
        {
            Assert.DoesNotContain(line, drawn);
            Assert.Contains(root.FindElements<ParagraphElement>(true).Where(p => p.FindElements<FigureElement>(true).Count == 0), p => Text(p).Contains(line));
        }
    }
}
