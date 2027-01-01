using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

/// <summary>
/// A page played onto a drawing surface: what the surface can draw itself reaches it as drawing
/// calls, in the page's order, and what it cannot is handed over as pictures between them. The
/// surface here is the recording one, read back as text. Pages are 612 x 792 at 72 dpi, so a
/// user-space point (x, y) is the pixel (x, 792 - y).
/// </summary>
public class CanvasTargetTests
{
    private static CanvasRecording Play(string content)
    {
        var pdf = PdfBuilder.BuildWithTextContent(Encoding.ASCII.GetBytes(content));
        using var document = new Document(new MemoryStream(pdf));
        var recording = new CanvasRecording();
        new SoftwarePageRenderer().RenderPage(document.Pages[1], recording, 72);
        return recording;
    }

    private static string[] Lines(CanvasRecording recording) =>
        recording.Calls.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void ThePaperIsPaintedOnTheSurface_AndNoPictureIsDrawnForPathsAlone()
    {
        var recording = Play("1 0 0 rg 100 100 50 50 re f");

        var lines = Lines(recording);
        Assert.Equal("fillStyle 255 255 255 255", lines[0]);
        Assert.Contains("lineTo 612 792", lines);
        Assert.Equal(0, recording.Pictures);
    }

    [Fact]
    public void AFilledRectangleIsAPathInPixels_InItsColour()
    {
        var calls = Play("1 0 0 rg 100 100 50 50 re f").Calls;

        Assert.Contains("beginPath\nmoveTo 100 692\nlineTo 150 692\nlineTo 150 642\nlineTo 100 642\nclosePath\nfillStyle 255 0 0 255\nfill\n", calls);
    }

    [Fact]
    public void TheEvenOddRuleAndTheFillOpacityArePassedOn()
    {
        var pdf = Play("0 0 1 rg 100 100 50 50 re 110 110 30 30 re f*").Calls;

        Assert.Contains("fillStyle 0 0 255 255\nfill evenodd\n", pdf);
    }

    [Fact]
    public void AStrokeTakesThePenOfTheState_UnderThePageTransform()
    {
        var calls = Play("0 1 0 RG 4 w 1 J 2 j [6 2] 1 d 100 100 m 200 100 l S").Calls;

        Assert.Contains("beginPath\nmoveTo 100 692\nlineTo 200 692\nstrokeStyle 0 255 0 255\nsetTransform 1 0 0 -1 0 792\nline 4 1 2 10\nsetLineDash [6 2] 1\nstroke\nsetTransform 1 0 0 1 0 0\n", calls);
    }

    [Fact]
    public void APenThinnerThanAPixelIsDrawnOnePixelWide()
    {
        var calls = Play("0.2 w 100 100 m 200 100 l S").Calls;

        Assert.Contains("line 1 0 0 10\nsetLineDash [] 0\nstroke\n", calls);
    }

    [Fact]
    public void AOnePixelRuleIsLaidOnTheGrid_AsTheRendererLaysIt()
    {
        // A pen of 1.2 pixels rounds to one. The level rule at y 691.7 moves down half the pen
        // (to 692.3) and onto the grid (692.5); the upright one at x 100.6 to 101.2, then 101.
        var calls = Play("1.2 w 100 100.3 m 200 100.3 l S 100.6 300 m 100.6 400 l S").Calls;

        Assert.Contains("moveTo 100 692.5\nlineTo 200 692.5\n", calls);
        Assert.Contains("moveTo 101 492\nlineTo 101 392\n", calls);
        Assert.Contains("line 1 0 0 10\n", calls);
    }

    [Fact]
    public void ARuleMidwayBetweenTheGridsPlacesStaysWhereItIs()
    {
        // 792 - 100.25 = 691.75, moved down half a pixel to 692.25: a quarter from both places.
        var calls = Play("1 w 100 100.25 m 200 100.25 l S").Calls;

        Assert.Contains("moveTo 100 692.25\nlineTo 200 692.25\n", calls);
    }

    [Fact]
    public void AClipIsTheSurfaces_InsideItsSaveAndRestore()
    {
        var lines = Lines(Play("q 200 700 50 50 re W n 0 0 1 rg 0 0 612 792 re f Q 1 0 0 rg 0 0 10 10 re f"));

        var save = Array.IndexOf(lines, "save");
        var clip = Array.IndexOf(lines, "clip");
        var restore = Array.IndexOf(lines, "restore");
        var blue = Array.IndexOf(lines, "fillStyle 0 0 255 255");
        var red = Array.IndexOf(lines, "fillStyle 255 0 0 255");
        Assert.True(save >= 0 && save < clip && clip < blue && blue < restore && restore < red,
            string.Join(" | ", lines));
    }

    [Fact]
    public void ARestoreWithNoSaveBeforeItIsNotPassedOn()
    {
        var lines = Lines(Play("Q 1 0 0 rg 0 0 10 10 re f"));

        Assert.DoesNotContain("restore", lines);
    }

    [Fact]
    public void ASaveLeftOpenIsClosedAtTheEndOfTheContent()
    {
        var lines = Lines(Play("q q 1 0 0 rg 0 0 10 10 re f"));

        Assert.Equal(2, lines.Count(line => line == "save"));
        Assert.Equal(2, lines.Count(line => line == "restore"));
    }

    [Fact]
    public void TextIsFilledAsGlyphOutlines_InItsColour_InThePagesOrder_AndNoPictureIsDrawn()
    {
        var recording = Play(
            "1 0 0 rg 0 0 10 10 re f\n" +
            "BT /F1 24 Tf 0 1 0 rg 100 700 Td (Hello) Tj ET\n" +
            "0 0 1 rg 20 20 10 10 re f");

        var lines = Lines(recording);
        var red = Array.IndexOf(lines, "fillStyle 255 0 0 255");
        var firstGlyph = Array.IndexOf(lines, "fillStyle 0 255 0 255");
        var lastGlyph = Array.LastIndexOf(lines, "fillStyle 0 255 0 255");
        var blue = Array.IndexOf(lines, "fillStyle 0 0 255 255");
        Assert.True(red >= 0 && red < firstGlyph && lastGlyph < blue, string.Join(" | ", lines));
        // One fill a glyph: H, e, l, l, o.
        Assert.Equal(5, lines.Count(line => line == "fillStyle 0 255 0 255"));
        Assert.Contains(lines, line => line.StartsWith("bezierCurveTo ", StringComparison.Ordinal));
        Assert.Equal(0, recording.Pictures);
    }

    [Fact]
    public void InvisibleTextDrawsNothing()
    {
        var recording = Play("BT /F1 24 Tf 3 Tr 100 700 Td (Hello) Tj ET");

        Assert.Equal(1, Lines(recording).Count(line => line == "fill"));
        Assert.Equal(0, recording.Pictures);
    }

    [Fact]
    public void StrokedTextIsStrokedOnTheSurface()
    {
        var recording = Play("BT /F1 24 Tf 1 Tr 1 0 0 RG 100 700 Td (Hi) Tj ET");

        var lines = Lines(recording);
        Assert.Equal(2, lines.Count(line => line == "stroke"));
        Assert.Contains("strokeStyle 255 0 0 255", lines);
        Assert.Equal(0, recording.Pictures);
    }

    private const string Multiply = "/ExtGState << /GM << /Type /ExtGState /BM /Multiply >> /GC << /Type /ExtGState /BM /Compatible >> >>";

    private const string RedToBlue =
        "/Shading << /Sh1 << /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 612 0] " +
        "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >> >>";

    /// <summary>Plays a letter-size page of the given content and inline resources.</summary>
    private static CanvasRecording Play(string content, string resources)
    {
        var bytes = Encoding.ASCII.GetBytes(content);
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        Write("%PDF-1.4\n");
        var offsets = new long[4];
        offsets[0] = ms.Position;
        Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        offsets[1] = ms.Position;
        Write("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        offsets[2] = ms.Position;
        Write($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << {resources} >> >>\nendobj\n");
        offsets[3] = ms.Position;
        Write($"4 0 obj\n<< /Length {bytes.Length} >>\nstream\n");
        ms.Write(bytes);
        Write("\nendstream\nendobj\n");
        var xref = ms.Position;
        Write("xref\n0 5\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:D10} 00000 n \n");
        Write($"trailer\n<< /Size 5 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        using var document = new Document(new MemoryStream(ms.ToArray()));
        var recording = new CanvasRecording();
        new SoftwarePageRenderer().RenderPage(document.Pages[1], recording, 72);
        return recording;
    }

    [Fact]
    public void APathInABlendModeIsFilledByTheSurfaceInIt_AndACompatibleOneIsLaidOver()
    {
        var recording = Play("/GM gs 1 0 0 rg 100 100 50 50 re f /GC gs 0 0 1 rg 0 0 10 10 re f", Multiply);

        Assert.Contains("fillStyle 255 0 0 255\nblend multiply\nfill\nblend source-over\n", recording.Calls);
        Assert.Contains("fillStyle 0 0 255 255\nfill\n", recording.Calls);
        Assert.Single(Lines(recording), line => line == "blend multiply");
        Assert.Equal(0, recording.Pictures);
    }

    [Fact]
    public void ABlendedThingTheRendererDrawsIsHandedOverAtOnce_InItsBlendMode()
    {
        var lines = Lines(Play("/Sh1 sh /GM gs /Sh1 sh", Multiply + " " + RedToBlue));

        var pictures = Enumerable.Range(0, lines.Length).Where(i => lines[i].StartsWith("drawPixels ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, pictures.Length);
        // The plain shading is laid over; the multiplied one is drawn on its own, in its mode.
        Assert.NotEqual("blend multiply", lines[pictures[0] - 1]);
        Assert.Equal("blend multiply", lines[pictures[1] - 1]);
        Assert.Equal("blend source-over", lines[pictures[1] + 1]);
    }

    [Fact]
    public void BlendedTextIsFilledByTheSurfaceInItsBlendMode()
    {
        var recording = Play("/GM gs BT /F1 24 Tf 100 700 Td (H) Tj ET",
            Multiply + " /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >>");

        Assert.Contains("blend multiply\nfill\nblend source-over\n", recording.Calls);
        Assert.Equal(0, recording.Pictures);
    }

    /// <summary>Plays a letter-size page at a resolution whose content draws /Im1, a 4 x 2 RGB
    /// image of red pixels.</summary>
    private static CanvasRecording PlayImage(string content, int dpi)
    {
        var pixels = new byte[4 * 2 * 3];
        for (var i = 0; i < pixels.Length; i += 3) pixels[i] = 255;
        var bytes = Encoding.ASCII.GetBytes(content);
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        Write("%PDF-1.4\n");
        var offsets = new long[5];
        offsets[0] = ms.Position;
        Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        offsets[1] = ms.Position;
        Write("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        offsets[2] = ms.Position;
        Write("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /XObject << /Im1 5 0 R >> >> >>\nendobj\n");
        offsets[3] = ms.Position;
        Write($"4 0 obj\n<< /Length {bytes.Length} >>\nstream\n");
        ms.Write(bytes);
        Write("\nendstream\nendobj\n");
        offsets[4] = ms.Position;
        Write($"5 0 obj\n<< /Type /XObject /Subtype /Image /Width 4 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Length {pixels.Length} >>\nstream\n");
        ms.Write(pixels);
        Write("\nendstream\nendobj\n");
        var xref = ms.Position;
        Write("xref\n0 6\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:D10} 00000 n \n");
        Write($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        using var document = new Document(new MemoryStream(ms.ToArray()));
        var recording = new CanvasRecording();
        new SoftwarePageRenderer().RenderPage(document.Pages[1], recording, dpi);
        return recording;
    }

    [Fact]
    public void AnImageIsHandedOverAtItsOwnSize_PlacedOnTheRendersRectangle_AndEnlargedWithoutSmoothing()
    {
        // At 144 dpi the 4 x 2 point image at (100, 500) covers pixels 200..208 across, 580..584 down.
        var recording = PlayImage("q 4 0 0 2 100 500 cm /Im1 Do Q", 144);

        Assert.Contains("setTransform 2 0 0 2 200 580\nimageSmoothing off\ndrawPixels 4 2\nimageSmoothing on\nsetTransform 1 0 0 1 0 0\n", recording.Calls);
        Assert.Equal(1, recording.Pictures);
        Assert.Equal(8, recording.PicturePixels);
    }

    [Fact]
    public void AMirroredImageIsHandedOverMirrored_AndAReducedOneSmoothed()
    {
        // 2 x 1 points at 72 dpi: half the image's size, upside down.
        var calls = PlayImage("q 2 0 0 -1 100 500 cm /Im1 Do Q", 72).Calls;

        Assert.Contains("setTransform 0.5 0 0 -0.5 100 293\ndrawPixels 4 2\n", calls);
        Assert.DoesNotContain("imageSmoothing", calls);
    }

    [Fact]
    public void ARotatedImageIsHandedOverAtItsOwnSize_UnderItsTransform()
    {
        // Turned a quarter: the image's width runs up the page.
        var recording = PlayImage("q 0 4 -2 0 300 500 cm /Im1 Do Q", 72);

        Assert.Contains("setTransform 0 -1 1 0 298 292\nimageSmoothing off\ndrawPixels 4 2\n", recording.Calls);
        Assert.Equal(8, recording.PicturePixels);
    }

    [Fact]
    public void ThePixelSizeOfAPageIsItsSizeAtTheResolution()
    {
        var pdf = PdfBuilder.BuildWithTextContent(Encoding.ASCII.GetBytes("0 0 10 10 re f"));
        using var document = new Document(new MemoryStream(pdf));

        Assert.Equal((612, 792), new SoftwarePageRenderer().PagePixelSize(document.Pages[1], 72));
        Assert.Equal((1275, 1650), new SoftwarePageRenderer().PagePixelSize(document.Pages[1], 150));
    }
}
