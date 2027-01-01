using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of an advertisement page laid out as a sheet of covers: framed tiles of one size in rows, a gap
/// between each, a grey band behind the top row, each cover's title set on it in two lines level with its neighbours'.
/// What a tile draws - one cover's art of dots, another's dark ground under a title set in white - is a drawing the
/// titles are set on; the titles stay the page's text.</summary>
public class AutoTagTileSheetTests
{
    private const double TileWidth = 92, TileHeight = 122, Pitch = 102, Left = 50;
    private static readonly double[] Rows = [580, 447, 315, 182, 50];
    private const int Columns = 5;
    // (a photograph is drawn this far past its tile's edges and cut to them)
    private const double Bleed = 3;
    private const double DarkFoot = 50, FootTitle = 30, HeadTitle = 100, TitlePitch = 11;

    /// <summary>A page of 600 x 800 drawing <paramref name="content"/> with F1 Helvetica and Im1, a picture of 2 x 2
    /// grey pixels.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> /XObject << /Im1 6 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /ASCIIHexDecode /Length 9 >>\nstream\n20E0E020>\nendstream",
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

    private static string Text(double x, double y, string text, double size = 9)
        => System.FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>A dot of radius <paramref name="r"/>, four curves, filled.</summary>
    private static string Dot(double x, double y, double r)
    {
        var k = 0.5523 * r;
        return System.FormattableString.Invariant(
            $"{x + r} {y} m {x + r} {y + k} {x + k} {y + r} {x} {y + r} c {x - k} {y + r} {x - r} {y + k} {x - r} {y} c {x - r} {y - k} {x - k} {y - r} {x} {y - r} c {x + k} {y - r} {x + r} {y - k} {x + r} {y} c f\n");
    }

    /// <summary>The sheet: the band, the tiles' frames, each tile's title of two lines; the first tile's ground of white
    /// with its art of dots, and the middle tile of the last row on a dark ground under its title, set in white. With
    /// <paramref name="photographs"/> every other tile is a photograph cut to the tile, as a sheet of covers has them.</summary>
    private static string Sheet(bool photographs = true)
    {
        var sb = new StringBuilder("0.6 g 0 622 600 128 re f\n");
        for (var row = 0; row < Rows.Length; row++)
            for (var column = 0; column < Columns; column++)
            {
                var (x, y) = (Left + column * Pitch, Rows[row]);
                var dark = row == Rows.Length - 1 && column == 2;
                if (row == 0 && column == 0)
                {
                    sb.Append(System.FormattableString.Invariant($"1 g {x} {y} {TileWidth} {TileHeight} re f 0.2 g\n"));
                    for (var d = 0; d < 12; d++) sb.Append(Dot(x + 10 + d % 4 * 22, y + 60 + d / 4 * 20, 3 + d % 3));
                }
                else if (photographs) sb.Append(System.FormattableString.Invariant($"q {x} {y} {TileWidth} {TileHeight} re W n q {TileWidth + 2 * Bleed} 0 0 {TileHeight + 2 * Bleed} {x - Bleed} {y - Bleed} cm /Im1 Do Q Q\n"));
                if (dark) sb.Append(System.FormattableString.Invariant($"0.1 g {x} {y} {TileWidth} {DarkFoot} re f\n"));
                sb.Append(System.FormattableString.Invariant($"0.5 g 0.5 w {x} {y} {TileWidth} {TileHeight} re S\n"));
                sb.Append(dark ? "1 g\n" : "0 g\n");
                // (the top row's middle cover has its title at its head, on the band)
                var up = row == 0 && column == 2 ? HeadTitle : FootTitle;
                sb.Append(Text(x + 8, y + up, $"Journal {row}{column}")).Append(Text(x + 8, y + up - TitlePitch, $"of Things {row}{column}"));
            }
        return sb.ToString();
    }

    private static List<Rectangle> Drawings(Document doc)
        => doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).Where(e => e.S.Name == "Figure")
            .Select(f => f.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Drawing).Select(i => i.Rectangle).ToList())
            .Where(r => r.Count > 0)
            .Select(r => new Rectangle(r.Min(b => b.LLX), r.Min(b => b.LLY), r.Max(b => b.URX), r.Max(b => b.URY))).ToList();

    private static bool Within(Rectangle box, double llx, double lly, double urx, double ury, double slack = 3)
        => box.LLX >= llx - slack && box.LLY >= lly - slack && box.URX <= urx + slack && box.URY <= ury + slack;

    private static bool InFigure(MarkedContentItem item)
    {
        for (var e = item.Element; e is not null; e = e.ParentElement as StructureElement)
            if (e.S.Name == "Figure") return true;
        return false;
    }

    [Fact]
    public void ATilesArtAmongTitlesLevelWithOneAnotherIsADrawing()
    {
        using var doc = Tag(Build(Sheet()));
        // The first cover's dots, within its frame: drawn, though the top row's titles read level with one another.
        Assert.Contains(Drawings(doc), d => Within(d, Left, Rows[0], Left + TileWidth, Rows[0] + TileHeight) && d.Height >= 40);
    }

    [Fact]
    public void ATilesDarkGroundUnderItsTitleIsADrawing()
    {
        using var doc = Tag(Build(Sheet()));
        var x = Left + 2 * Pitch;
        Assert.Contains(Drawings(doc), d => Within(d, x, Rows[^1], x + TileWidth, Rows[^1] + TileHeight) && d.Height >= DarkFoot - 6);
    }

    [Fact]
    public void ASheetOfBoxesWithNoPhotographsAmongThemDrawsNoGrounds()
    {
        // (boxes of one size set a gap apart, words alone in each - a chart's, a form's - are no covers: a box's ground is
        // the shade of its words)
        using var doc = Tag(Build(Sheet(photographs: false)));
        var x = Left + 2 * Pitch;
        Assert.DoesNotContain(Drawings(doc), d => Within(d, x, Rows[^1], x + TileWidth, Rows[^1] + TileHeight));
    }

    [Fact]
    public void TheTitlesSetOnATilesDrawingStayThePagesText()
    {
        using var doc = Tag(Build(Sheet()));
        var titles = doc.TaggedContent.StructTreeRootElement.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Text && i.Text.Trim().Length > 0).ToList();
        Assert.Contains(titles, i => i.Text.Contains("Journal 00"));
        Assert.Contains(titles, i => i.Text.Contains("Journal 02"));
        Assert.Contains(titles, i => i.Text.Contains("of Things 42"));
        Assert.All(titles, i => Assert.False(InFigure(i), i.Text));
    }
}
