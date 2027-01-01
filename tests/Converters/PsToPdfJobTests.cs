using System;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>
/// A PostScript job as programs in the field write it: one that speaks to a distiller without asking whether it is
/// there, that asks for a resource inside <c>stopped</c>, that wraps a form in <c>save</c> and <c>restore</c> and
/// goes on in the font it set before, that names its sheet in its header comments, that shows text in a face no
/// folder holds, and that sets a composite font's characters by displacements.
/// </summary>
public class PsToPdfJobTests
{
    private const double DefaultWidth = 595;
    private const double DefaultHeight = 842;

    private static Document Load(string job) =>
        new(new MemoryStream(Encoding.ASCII.GetBytes(job)), new PsLoadOptions());

    private static string Job(string body, string header = "") => "%!PS-Adobe-3.0\n" + header + body + "showpage\n";

    private static string PageText(Document doc)
    {
        var absorber = new TextAbsorber();
        doc.Pages[1].Accept(absorber);
        return absorber.Text.Replace("\r", "").Trim();
    }

    private static TextFragment Fragment(Document doc, string text)
    {
        var absorber = new TextFragmentAbsorber(text);
        doc.Pages[1].Accept(absorber);
        return absorber.TextFragments.First();
    }

    private const string Helvetica = "/Helvetica findfont 20 scalefont setfont\n";

    [Fact]
    public void AJobThatCallsPdfmarkUnaskedGoesOn()
    {
        // The job hands the distiller a document property before its own guard for interpreters that are none.
        var job = Job("[ {Catalog} << /MarkInfo << /Marked true >> >> /PUT pdfmark\n" + Helvetica + "72 700 moveto (after) show\n");

        using var doc = Load(job);

        Assert.Equal("after", PageText(doc));
    }

    [Fact]
    public void AResourceAskedForInsideStoppedLeavesItsOperandsToThePrologThatPopsThem()
    {
        // The prolog asks for a procedure set a distiller has; without it the two operands are its to pop. With
        // them gone the pops reached under the stack and the job ended before its first mark.
        var job = Job("{ /NoSuchProcSet /ProcSet findresource } stopped not { pop } { pop pop } ifelse\n"
            + "count 0 eq { " + Helvetica + "72 700 moveto (clean stack) show } if\n");

        using var doc = Load(job);

        Assert.Equal("clean stack", PageText(doc));
    }

    [Fact]
    public void RestoreBringsBackTheFontAndThePlaceTheSaveFound()
    {
        // A form is drawn between save and restore in a small face of its own, under a matrix of its own; the data
        // after it is shown in the face and the space the job set up before.
        var form = "save 0.5 0.5 scale /Courier findfont 4 scalefont setfont 10 10 moveto (form) show restore\n";
        var job = Job(Helvetica + form + "72 700 moveto (data) show\n");

        using var doc = Load(job);

        var data = Fragment(doc, "data");
        Assert.Equal(20, data.TextState.FontSize, 1);
        Assert.Contains("Helvetica", data.TextState.Font!.FontName);
        Assert.Equal(72, data.Position!.XIndent, 1);
        Assert.Equal(700, data.Position.YIndent, 1);
    }

    [Fact]
    public void AGrestoreInsideASaveTakesTheSavedStateUpAndLeavesItForTheRestore()
    {
        // The unpaired grestore goes back to the state the save found and no further; the restore then still has
        // that state to bring back.
        var job = Job(Helvetica + "save /Courier findfont 4 scalefont setfont grestore 72 700 moveto (inside) show\n"
            + "/Courier findfont 4 scalefont setfont restore 72 650 moveto (outside) show\n");

        using var doc = Load(job);

        Assert.Equal(20, Fragment(doc, "inside").TextState.FontSize, 1);
        Assert.Equal(20, Fragment(doc, "outside").TextState.FontSize, 1);
    }

    [Fact]
    public void GrestoreallInsideASaveStopsAtTheSavedState()
    {
        var job = Job("/Courier findfont 4 scalefont setfont gsave " + Helvetica
            + "save gsave /Courier findfont 6 scalefont setfont gsave grestoreall 72 700 moveto (kept) show restore\n");

        using var doc = Load(job);

        Assert.Equal(20, Fragment(doc, "kept").TextState.FontSize, 1);
    }

    [Fact]
    public void TheSheetIsTheMediumTheHeaderDeclares()
    {
        var job = Job(Helvetica + "72 700 moveto (letter) show\n",
            "%%BoundingBox: 0 0 612 792\n%%DocumentMedia: Letter 612 792 0 () ()\n%%EndComments\n");

        using var doc = Load(job);

        Assert.Equal(612, doc.Pages[1].MediaBox.Width, 3);
        Assert.Equal(792, doc.Pages[1].MediaBox.Height, 3);
    }

    [Fact]
    public void ABoundingBoxTheDefaultSheetCannotHoldSizesTheSheet()
    {
        // A map sheet: no medium, no page device, marks out to 2211 by 2603 points. On the default sheet all but
        // its lower left corner was cut off.
        var job = Job(Helvetica + "2000 2500 moveto (far corner) show\n",
            "%%HiResBoundingBox: 0.000 0.000 2211.047 2603.416\n%%EndComments\n");

        using var doc = Load(job);

        Assert.Equal(2211.047, doc.Pages[1].MediaBox.Width, 2);
        Assert.Equal(2603.416, doc.Pages[1].MediaBox.Height, 2);
        Assert.Equal(2000, Fragment(doc, "far corner").Position!.XIndent, 1);
    }

    [Theory]
    [InlineData("%%BoundingBox: 0 0 596 842\n")] // the default sheet, its width rounded outward
    [InlineData("%%BoundingBox: 20 30 592 792\n")] // marks the default sheet holds
    [InlineData("")]
    public void AJobWhoseMarksTheDefaultSheetHoldsKeepsThatSheet(string header)
    {
        using var doc = Load(Job(Helvetica + "72 700 moveto (text) show\n", header + "%%EndComments\n"));

        Assert.Equal(DefaultWidth, doc.Pages[1].MediaBox.Width, 3);
        Assert.Equal(DefaultHeight, doc.Pages[1].MediaBox.Height, 3);
    }

    [Fact]
    public void ThePageDeviceOverridesTheHeader()
    {
        var job = Job("<< /PageSize [300 400] >> setpagedevice\n" + Helvetica + "72 300 moveto (text) show\n",
            "%%DocumentMedia: Letter 612 792 0 () ()\n%%EndComments\n");

        using var doc = Load(job);

        Assert.Equal(300, doc.Pages[1].MediaBox.Width, 3);
        Assert.Equal(400, doc.Pages[1].MediaBox.Height, 3);
    }

    [Fact]
    public void TextInAFaceNoFolderHoldsIsShownInTheStandardFaceNearestItsName()
    {
        // Dropped whole before: a map whose every label is in a face of its maker's came out without one.
        var job = Job("/NoSuchFaceExt-BoldCondensed findfont 20 scalefont setfont 72 700 moveto (label) show\n");

        using var doc = Load(job);

        Assert.Equal("label", PageText(doc));
        Assert.Equal("Helvetica-Bold", Fragment(doc, "label").TextState.Font!.FontName);
    }

    /// <summary>An uncoloured tiling pattern - a stencil of one small square per cell - and a 100 point square
    /// filled with it at 100,100, the pattern set by <paramref name="set"/>.</summary>
    private static string StencilFill(string set) =>
        "/Dots << /PatternType 1 /PaintType 2 /TilingType 1 /BBox [0 0 10 10] /XStep 10 /YStep 10\n"
        + "/PaintProc { pop 2 2 6 6 rectfill } >> matrix makepattern def\n"
        + set + "\n100 100 100 100 rectfill\n";

    /// <summary>The colour at a point of the page, in points from its lower left corner, drawn at 72 dots to
    /// the inch.</summary>
    private static (int R, int G, int B) ColourAt(Document doc, double x, double y)
    {
        var saved = new MemoryStream();
        doc.Save(saved);
        var render = new Aspose.Pdf.Devices.SoftwarePageRenderer().RenderPage(saved.ToArray(), 1, 72);
        var at = ((int)(render.Height - y) * render.Width + (int)x) * 4;
        return (render.Data[at], render.Data[at + 1], render.Data[at + 2]);
    }

    [Fact]
    public void AnUncolouredPatternPaintsInTheColourItIsSetWithOverBarePaper()
    {
        // The stencil's marks come out in the colour, and between them the paper shows. The cell used to be a
        // picture of itself in fixed colours: red marks on a black ground, whatever colour was asked.
        var job = Job(StencilFill("[/Pattern /DeviceRGB] setcolorspace 0 0.6 0.2 Dots setcolor"));

        using var doc = Load(job);

        // A mark covers 2..8 of each 10 point cell; the cell's edge is a gap.
        Assert.Equal((0, 153, 51), ColourAt(doc, 105, 105.5));
        Assert.Equal((255, 255, 255), ColourAt(doc, 109.5, 109.5));
    }

    [Fact]
    public void OneUncolouredPatternSetInTwoColoursPaintsInEach()
    {
        var job = Job(StencilFill("[/Pattern /DeviceRGB] setcolorspace 0 0 1 Dots setpattern")
            + "1 0 0 Dots setpattern 300 100 100 100 rectfill\n");

        using var doc = Load(job);

        Assert.Equal((0, 0, 255), ColourAt(doc, 105, 105.5));
        Assert.Equal((255, 0, 0), ColourAt(doc, 305, 105.5));
    }

    [Fact]
    public void SettingAnUncolouredPatternTakesItsColourOffTheStack()
    {
        // The colour's numbers belong to the pattern: left lying, the rectangle after them read one as its height.
        var job = Job(StencilFill("[/Pattern /DeviceRGB] setcolorspace 0 0.6 0.2 Dots setcolor")
            + "count 0 eq { " + Helvetica + "72 700 moveto (clean stack) show } if\n");

        using var doc = Load(job);

        Assert.Equal("clean stack", PageText(doc));
    }

    private const string Reencode =
        "/Re { 3 2 roll findfont dup length dict begin { 1 index /FID ne { def } { pop pop } ifelse } forall\n"
        + "/Encoding exch def /FontName exch def FontName currentdict end definefont pop } bind def\n"
        + "/Vector 256 array def Vector 0 StandardEncoding 0 256 getinterval putinterval\n"
        + "/NoSuchFaceExt-Regular /Part-0 Vector Re /NoSuchFaceExt-Regular /Part-1 Vector Re\n";

    private static string Composite(int mapType) =>
        Reencode + "12 dict begin /FontName /Whole def /FontType 0 def /WMode 0 def /FontMatrix matrix def\n"
        + "/Encoding [ 0 1 ] def /FMapType " + mapType + " def /EscChar 255 def\n"
        + "/FDepVector [ /Part-0 findfont /Part-1 findfont ] def FontName currentdict end definefont pop\n"
        + "/Whole findfont 20 scalefont setfont\n";

    [Fact]
    public void DisplacementsSetTheCharactersOfACompositeFontNotItsEscapeBytes()
    {
        // ff 00 chooses the first descendant; the three characters after it take the three displacements. Read
        // byte by byte, the escape and its selector were shown as two glyphs and took two of the displacements.
        var job = Job(Composite(mapType: 3) + "72 700 moveto <ff00 41 42 43> [ 30 0 30 0 0 0 ] xyshow\n");

        using var doc = Load(job);

        Assert.Equal("ABC", PageText(doc).Replace(" ", ""));
        Assert.Equal(72 + 30, Fragment(doc, "B").Position!.XIndent, 1);
        Assert.Equal(72 + 60, Fragment(doc, "C").Position!.XIndent, 1);
    }

    [Fact]
    public void DisplacementsSetThePairsOfATwoByteCompositeFont()
    {
        var job = Job(Composite(mapType: 2) + "72 700 moveto <0041 0142> [ 30 0 0 0 ] xyshow\n");

        using var doc = Load(job);

        Assert.Equal("AB", PageText(doc).Replace(" ", ""));
        Assert.Equal(72 + 30, Fragment(doc, "B").Position!.XIndent, 1);
    }
}
