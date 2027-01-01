using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Xunit;

namespace Aspose.Pdf.Tests.Generator;

/// <summary>
/// An unsized picture in a table cell. One taller than the page takes the height the page has
/// left, less the cell's own rules - capped to the whole band, a ruled row was taller than any
/// page and was never placed, the picture lost with it. An unsized SVG sizes an auto-fit column by
/// the width its root declares - read as a bitmap it had none, and was drawn in a column of no
/// width.
/// </summary>
public class CellPictureRoomTests
{
    private const int TallPixels = 1200;
    private const int WidePixels = 100;

    private static byte[] TallPng()
    {
        var rgb = new byte[WidePixels * TallPixels * 3];
        for (var i = 0; i < rgb.Length; i++) rgb[i] = 90;
        return Aspose.Pdf.IO.PngEncoder.Encode(rgb, WidePixels, TallPixels);
    }

    private static List<Aspose.Pdf.Rectangle> Placements(Action<Table> configure, Aspose.Pdf.Image picture)
    {
        using var saved = new MemoryStream();
        using (var doc = new Document())
        {
            var page = doc.Pages.Add();
            page.PageInfo.Width = PageSize.PageLetter.Width;
            page.PageInfo.Height = PageSize.PageLetter.Height;
            page.PageInfo.Margin = new MarginInfo(27, 47, 27, 27);
            var table = new Table();
            configure(table);
            page.Paragraphs.Add(table);
            table.Rows.Add().Cells.Add().Paragraphs.Add(picture);
            doc.Save(saved);
        }
        using var reopened = new Document(new MemoryStream(saved.ToArray()));
        var boxes = new List<Aspose.Pdf.Rectangle>();
        foreach (Page page in reopened.Pages)
        {
            var absorber = new ImagePlacementAbsorber();
            page.Accept(absorber);
            foreach (ImagePlacement placement in absorber.ImagePlacements) boxes.Add(placement.Rectangle!);
        }
        return boxes;
    }

    [Fact]
    public void APictureTallerThanThePageIsDrawnInARuledCell()
    {
        var boxes = Placements(
            table => table.DefaultCellBorder = new BorderInfo(BorderSide.All, 1f),
            new Aspose.Pdf.Image { ImageStream = new MemoryStream(TallPng()) });

        var box = Assert.Single(boxes);
        // The page leaves 792 - 27 - 47 = 718 pt; the ruled cell keeps two points of it above the
        // picture and two below (each rule's stroke and its seat).
        Assert.Equal(714, box.Height, 0);
        Assert.True(box.LLY >= 47 && box.URY <= 792 - 27, $"the picture lies at {box}");
    }

    [Fact]
    public void WithoutRulesThePictureKeepsTheWholeBand()
    {
        var boxes = Placements(_ => { }, new Aspose.Pdf.Image { ImageStream = new MemoryStream(TallPng()) });

        Assert.Equal(718, Assert.Single(boxes).Height, 0);
    }

    [Fact]
    public void AnUnsizedSvgSizesAnAutoFitColumnByItsDeclaredWidth()
    {
        var svg = Encoding.UTF8.GetBytes(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"100\" viewBox=\"0 0 200 100\">" +
            "<rect x=\"0\" y=\"0\" width=\"200\" height=\"100\" fill=\"#336699\"/></svg>");
        var boxes = Placements(
            table =>
            {
                table.ColumnAdjustment = ColumnAdjustment.AutoFitToContent;
                table.DefaultCellBorder = new BorderInfo(BorderSide.All, 1f);
            },
            new Aspose.Pdf.Image { FileType = ImageFileType.Svg, ImageStream = new MemoryStream(svg) });

        var box = Assert.Single(boxes);
        Assert.Equal(200, box.Width, 0);
        Assert.Equal(100, box.Height, 0);
    }
}
