using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of an unruled table whose cells are set at the foot of their rows: a cell of text wrapped over
/// lines stands over the line holding the row's name and figures, and its lines are that row's, one row however many
/// lines its cells take.</summary>
public class AutoTagWrappedCellTests
{
    /// <summary>A landscape page drawing <paramref name="content"/> with F1 Helvetica and F2 Helvetica-Bold, each with its
    /// widths and a descriptor stating its descent, as a word processor writes a font (the text's descenders then reach
    /// under its baseline).</summary>
    private static byte[] Build(string content)
    {
        string Font(string name)
        {
            var font = Aspose.Pdf.Text.FontRepository.FindFont(name);
            var widths = string.Join(" ", Enumerable.Range(32, 95).Select(c => System.Math.Round(font.MeasureString(((char)c).ToString(), 1000))
                .ToString(System.Globalization.CultureInfo.InvariantCulture)));
            return $"<< /Type /Font /Subtype /Type1 /BaseFont /{name} /Encoding /WinAnsiEncoding /FirstChar 32 /LastChar 126 /Widths [{widths}]"
                   + $" /FontDescriptor << /Type /FontDescriptor /FontName /{name} /Flags 32 /FontBBox [-166 -225 1000 931] /ItalicAngle 0"
                   + " /Ascent 718 /Descent -207 /CapHeight 718 /StemV 88 >> >>";
        }
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [5 0 R] /Count 1 >>",
            Font("Helvetica"),
            Font("Helvetica-Bold"),
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 841.89 595.28] /Contents 6 0 R /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> >>",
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

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    private static string Text(StructureElement el) => string.Concat(el.GetMarkedContent(true).Select(i => i.Text)).Trim();

    private static readonly double[] FigureEnds = [465, 516, 564, 615, 663];

    /// <summary>One line of the table as a word processor's tabs set it: a text object placing each cell by a matrix -
    /// the name at 56.7, the franchise at 187.1, the indication at 300.5, the figures ending at their tab stops (a null
    /// figure: an empty cell).</summary>
    private static string Line(double y, string? name, string? franchise, string? indication, params string?[] figures)
    {
        var helvetica = Aspose.Pdf.Text.FontRepository.FindFont("Helvetica");
        var sb = new System.Text.StringBuilder("BT /F1 1 Tf 0 g\n");
        // (a string's parentheses escaped, as the PDF writes them)
        void Cell(double x, string text) => sb.Append(System.FormattableString.Invariant(
            $"10 0 0 10 {x} {y} Tm ({text.Replace("(", "\\(").Replace(")", "\\)")}) Tj\n"));
        if (name is not null)
        {
            sb.Append("/F2 1 Tf\n");
            Cell(56.6924, name);
            sb.Append("/F1 1 Tf\n");
        }
        if (franchise is not null) Cell(187.0823, franchise);
        if (indication is not null) Cell(300.4724, indication);
        for (var k = 0; k < figures.Length; k++)
            if (figures[k] is { } figure) Cell(FigureEnds[k] - helvetica.MeasureString(figure, 10), figure);
        return sb.Append("ET\n").ToString();
    }

    [Fact]
    public void ACellsLinesWrappedOverTheLineHoldingItsRowsFiguresAreThatRow()
    {
        var content = "BT /F2 11 Tf 56.69 530.6 Td (Net sales of the top products in the second quarter) Tj ET\n"
                      + Line(488.72, "Brands", "Workshop Division", "Indication", "USD m", "% change", "USD m", "% change", "USD m")
                      + "0.5 w 56.69 484.5 m 765.7 484.5 l S\n"
                      + Line(475.72, "Belmora", "Glassware etc", "Tall jugs for cold drinks", "536", "-2", "796", "6", "633")
                      + Line(462.72, null, null, "Carved bowls, wicker")
                      + Line(451.72, null, "Woodenware, Basketry", "hampers and")
                      + Line(440.72, "Norvelix", "and Needlework", "linen tablecloth", "509", "77", "292", "17", "804")
                      + Line(427.72, null, null, "Porch and")
                      + Line(416.72, "Veltoris", "Lamps & Lights", "window lanterns, lit", "141", "4", "141", "8", "141")
                      + Line(403.72, "Karvena", "Pottery", "Glazed stoneware teapots", "249", "6", "239", "2", "566")
                      + Line(390.72, null, null, "Glazed stoneware")
                      + Line(379.72, "Fendrel/Fendil", "Pottery", "teapots and cups", "409", "-79", "708", "-40", "543")
                      + Line(366.72, null, null, "Painted saucers")
                      + Line(355.72, "Halvorestin", "Pottery", "and milk jugs", "206", "0", "494", "-5", "799")
                      + Line(342.72, "Orvale/Tadenor", "Pottery", "Round oven dishes", "478", "5", "412", "8", "269");
        using var doc = Tag(Build(content));
        var rows = doc.TaggedContent.StructTreeRootElement.FindElements<TableTRElement>(true)
            .Select(tr => tr.ChildElements.OfType<StructureElement>().Where(c => c is TableTDElement or TableTHElement).Select(Text).ToList())
            .ToList();

        var norvelix = Assert.Single(rows, r => r.Contains("Norvelix"));
        Assert.Contains("Woodenware, Basketry and Needlework", norvelix);
        Assert.Contains("Carved bowls, wicker hampers and linen tablecloth", norvelix);
        Assert.Contains("509", norvelix);
        var veltoris = Assert.Single(rows, r => r.Contains("Veltoris"));
        Assert.Contains("Porch and window lanterns, lit", veltoris);
        Assert.Contains("Glazed stoneware teapots and cups", Assert.Single(rows, r => r.Contains("Fendrel/Fendil")));
        // No row holds a wrapped cell's lines alone.
        Assert.DoesNotContain(rows, r => r.Contains("Carved bowls, wicker") || r.Contains("Porch and"));
    }

    /// <summary>The rows of <paramref name="doc"/>'s tables, each the texts of its cells.</summary>
    private static List<List<string>> Rows(Document doc)
        => doc.TaggedContent.StructTreeRootElement.FindElements<TableTRElement>(true)
            .Select(tr => tr.ChildElements.OfType<StructureElement>().Where(c => c is TableTDElement or TableTHElement).Select(Text).ToList())
            .ToList();

    /// <summary>A rule across the table under a row, through its descenders.</summary>
    private static string RuleUnder(double baseline)
        => System.FormattableString.Invariant($"0.4 w 56.69 {baseline - 1.4} m 771.02 {baseline - 1.4} l S\n");

    private static string Heading()
        => Line(488.72, "Brands", "Workshop Division", "Indication", "USD m", "% change", "USD m", "% change", "USD m") + RuleUnder(488.72);

    [Fact]
    public void ARowLeavingItsFirstFiguresEmptyUnderARuleThroughTheDescendersOfTheRowAboveIsARowOfItsOwn()
    {
        // The rows over it wrap their indications over two lines; the rule under Galvus runs through its descenders.
        var content = Heading()
                      + Line(475.72, "Karvena", "Pottery", "Glazed stoneware teapots", "249", "6", "239", "2", "566") + RuleUnder(475.72)
                      + Line(462.72, null, null, "Glazed stoneware")
                      + Line(451.72, "Fendrel/Fendil", "Pottery", "teapots and cups", "409", "-79", "708", "-40", "543") + RuleUnder(451.72)
                      + Line(438.72, null, null, "Painted saucers")
                      + Line(427.72, "Halvorestin", "Pottery", "and milk jugs", "206", "0", "494", "-5", "799") + RuleUnder(427.72)
                      + Line(414.72, "Meridor/Solubia", "Pottery", "Butter dish / tray", "252", "41", "433", "-8", "506") + RuleUnder(414.72)
                      + Line(401.72, "Corvus Group", "Long-standing Wares", "Buckets", null, null, "772", "7", "772") + RuleUnder(401.72)
                      + Line(388.72, "Rafenor + Bekalist", "Pottery", "Flowerpot", "441", "75", "439", "21", "265") + RuleUnder(388.72)
                      + Line(375.72, "Orvale/Tadenor", "Pottery", "Round oven dishes", "478", "5", "412", "8", "269") + RuleUnder(375.72);
        using var doc = Tag(Build(content));
        var rows = Rows(doc);

        var corvus = Assert.Single(rows, r => r.Any(c => c.Contains("Corvus Group")));
        Assert.DoesNotContain(corvus, c => c.Contains("Meridor"));
        Assert.Contains("772", corvus);
        Assert.Contains("Butter dish / tray", Assert.Single(rows, r => r.Any(c => c.Contains("Meridor/Solubia"))));
    }

    [Fact]
    public void ARowWhoseCellWrapsOverItEndingARunOfRowsKeepsTheWrappedLine()
    {
        // "Narrow" stands over the row's line; the row under it leaves its first figures empty, so the rows set alike end
        // with the wrapped row.
        var content = Heading()
                      + Line(475.72, "Rafenor + Bekalist", "Pottery", "Flowerpot", "441", "75", "439", "21", "265") + RuleUnder(475.72)
                      + Line(462.72, "Orvale/Tadenor", "Pottery", "Round oven dishes", "478", "5", "412", "8", "269") + RuleUnder(462.72)
                      + Line(449.72, null, null, "Narrow")
                      + Line(438.72, "Cromalta/Nevolane", "Pottery", "earthenware candlestick", "458", "71", "451", "52", "292") + RuleUnder(438.72)
                      + Line(425.72, "Zorain", "Stationery", "Folders", null, null, "234", "42", "234") + RuleUnder(425.72)
                      + Line(412.72, "Kaovan Group", "Long-standing Wares", "Kitchenware", "20", "-1", "225", "0", "255") + RuleUnder(412.72)
                      + Line(399.72, "Axterge Group", "Long-standing Wares", "Kitchenware", "5", "0", "251", "2", "210") + RuleUnder(399.72);
        using var doc = Tag(Build(content));
        var rows = Rows(doc);

        var cromalta = Assert.Single(rows, r => r.Any(c => c.Contains("Cromalta/Nevolane")));
        Assert.Contains("Narrow earthenware candlestick", cromalta);
        Assert.DoesNotContain(rows, r => r.Any(c => c == "Narrow"));
    }

    [Fact]
    public void RowsWhoseCellsWrapOverThemOneAfterAnotherAreRowsOfOneTable()
    {
        // Each row's cells wrap over lines above its own, a wrapped line of the franchise running on into the
        // indication's text ("Woodenware, Basketry " ends where "MAPLE" starts).
        var content = Heading()
                      + Line(475.72, "Infresco", "Garden Benches", "Folding Oak Chairs", "429", "91", "440", "451", "279") + RuleUnder(475.72)
                      + Line(462.72, "Moltrien", "Pottery", "Large salad bowls", "406", "1", "444", "44", "249") + RuleUnder(462.72)
                      + Line(449.72, null, null, "Shades of plaited")
                      + Line(438.72, "Lanoprism Group", "Lamps & Lights", "straw and paper", "10", "2", "65", "-47", "475") + RuleUnder(438.72)
                      + Line(425.72, null, null, "Hand-finished set (OAK,")
                      + Line(414.72, null, "Woodenware, Basketry ", "MAPLE, CANE/REED, FIR,")
                      + Line(403.72, "Elorin", "and Needlework", "PINE, BEECH and Wool)", "34", "70", "84", "76", "472") + RuleUnder(403.72)
                      + Line(390.72, null, "Woodenware, Basketry ", null)
                      + Line(379.72, "Reonal/Candismun(e)", "and Needlework", "Picture frames", "7", "-70", "447", "-1", "420") + RuleUnder(379.72);
        using var doc = Tag(Build(content));
        var rows = Rows(doc);

        var elorin = Assert.Single(rows, r => r.Any(c => c.Contains("Elorin")));
        Assert.Contains("Woodenware, Basketry and Needlework", elorin);
        Assert.Contains("Hand-finished set (OAK, MAPLE, CANE/REED, FIR, PINE, BEECH and Wool)", elorin);
        Assert.Contains("Woodenware, Basketry and Needlework", Assert.Single(rows, r => r.Any(c => c.Contains("Reonal"))));
    }

    [Fact]
    public void ANumberWhoseThousandsASpacePartsIsOneCell()
    {
        // The totals set their thousands apart by a space, each group a string of its own ("2" and "575", the second a
        // digit and a space on, at 10 pt).
        var content = Heading()
                      + Line(475.72, "First 20 brands total", null, null, "2 575", "40", "5 795", "9", "3 626") + RuleUnder(475.72)
                      + Line(462.72, "Rest of portfolio", null, null, "169", "4", "4 519", "2", "2 056") + RuleUnder(462.72)
                      + Line(449.72, "Total sales of all", null, null, "7 027", "9", "1 617", "7", "6 683") + RuleUnder(449.72);
        foreach (var number in new[] { "2 575", "5 795", "3 626", "4 519", "2 056", "7 027", "1 617", "6 683" })
            content = content.Replace($"({number})", $"({number[0]}) Tj 0.834 0 Td ({number[2..]})");
        using var doc = Tag(Build(content));
        var rows = Rows(doc);

        var top = Assert.Single(rows, r => r.Any(c => c.Contains("First 20 brands total")));
        Assert.Contains(top, c => c.Replace(" ", "") == "2575");
        Assert.Contains("40", top);
    }
}
