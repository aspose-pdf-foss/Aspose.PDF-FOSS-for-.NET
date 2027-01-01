using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Devices;

public class SvgDeviceTests
{
    [Fact]
    public void Process_Page_ReturnsSvg()
    {
        var content = Encoding.ASCII.GetBytes("BT /F1 12 Tf (SVG test) Tj ET");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.StartsWith("<?xml", svg);
        Assert.Contains("<svg", svg);
        Assert.Contains("version=\"1.1\"", svg);
        Assert.Contains("</svg>", svg);
    }

    [Fact]
    public void Process_Page_ContainsTextElement()
    {
        var content = Encoding.ASCII.GetBytes("BT /F1 12 Tf (SVG text content) Tj ET");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("<text", svg);
        Assert.Contains("SVG text content", svg);
    }

    [Fact]
    public void Process_Page_CorrectViewBox()
    {
        var data = PdfBuilder.BuildMinimal();
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        // width/height are CSS px (pt / 0.75); the viewBox stays in points.
        Assert.Contains("width=\"816\"", svg);
        Assert.Contains("height=\"1056\"", svg);
        Assert.Contains("viewBox=\"0 0 612 792\"", svg);
    }

    [Fact]
    public void Process_Page_ContainsRectanglePath()
    {
        var content = Encoding.ASCII.GetBytes("100 200 300 400 re S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("<path", svg);
        Assert.Contains("stroke=", svg);
    }

    [Fact]
    public void Process_ToStream_WritesBytes()
    {
        var content = Encoding.ASCII.GetBytes("BT /F1 12 Tf (stream) Tj ET");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        using var ms = new MemoryStream();
        device.Process(doc.Pages[1], ms);

        var result = Encoding.UTF8.GetString(ms.ToArray());
        Assert.Contains("<svg", result);
    }

    [Fact]
    public void Process_EmptyPage_ReturnsValidSvg()
    {
        var data = PdfBuilder.BuildMinimal();
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("<svg", svg);
        Assert.Contains("</svg>", svg);
    }

    [Fact]
    public void Process_TJ_RendersText()
    {
        var content = Encoding.ASCII.GetBytes("BT /F1 12 Tf [(Hello) -200 (World)] TJ ET");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("Hello", svg);
        Assert.Contains("World", svg);
    }

    [Fact]
    public void Process_LinePath_RendersPath()
    {
        var content = Encoding.ASCII.GetBytes("100 200 m 300 400 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("<path", svg);
        Assert.Contains("M100", svg);
        Assert.Contains("L300", svg);
    }

    [Fact]
    public void Process_FilledRect_HasFill()
    {
        var content = Encoding.ASCII.GetBytes("1 0 0 rg 100 200 50 50 re f");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("<path", svg);
        Assert.Contains("fill=\"#FF0000\"", svg);
    }

    [Fact]
    public void Process_CurvePath_RendersBezier()
    {
        var content = Encoding.ASCII.GetBytes("100 200 m 150 300 200 350 250 250 c S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("<path", svg);
        Assert.Contains("C", svg);
    }

    // --- New tests for enhanced features ---

    [Fact]
    public void Process_GraphicsStateStack_RestoresState()
    {
        // q saves state, change fill to red, Q restores to black
        var content = Encoding.ASCII.GetBytes(
            "q 1 0 0 rg 100 200 50 50 re f Q 0 0 0 rg 200 200 50 50 re f");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("fill=\"#FF0000\"", svg);
        Assert.Contains("fill=\"#000000\"", svg);
    }

    [Fact]
    public void Process_StrokeColor_RG_AppliedToStroke()
    {
        var content = Encoding.ASCII.GetBytes("0 0 1 RG 100 200 m 300 400 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke=\"#0000FF\"", svg);
    }

    [Fact]
    public void Process_StrokeAndFillColors_Separate()
    {
        // Red fill, blue stroke
        var content = Encoding.ASCII.GetBytes("1 0 0 rg 0 0 1 RG 100 200 50 50 re B");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("fill=\"#FF0000\"", svg);
        Assert.Contains("stroke=\"#0000FF\"", svg);
    }

    [Fact]
    public void Process_LineWidth_AppliedToStroke()
    {
        var content = Encoding.ASCII.GetBytes("3 w 100 200 m 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke-width=\"3\"", svg);
    }

    [Fact]
    public void Process_LineCap_Round()
    {
        var content = Encoding.ASCII.GetBytes("1 J 100 200 m 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke-linecap=\"round\"", svg);
    }

    [Fact]
    public void Process_LineCap_Square()
    {
        var content = Encoding.ASCII.GetBytes("2 J 100 200 m 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke-linecap=\"square\"", svg);
    }

    [Fact]
    public void Process_LineJoin_Round()
    {
        var content = Encoding.ASCII.GetBytes("1 j 100 200 m 200 300 l 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke-linejoin=\"round\"", svg);
    }

    [Fact]
    public void Process_LineJoin_Bevel()
    {
        var content = Encoding.ASCII.GetBytes("2 j 100 200 m 200 300 l 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke-linejoin=\"bevel\"", svg);
    }

    [Fact]
    public void Process_DashPattern_Applied()
    {
        var content = Encoding.ASCII.GetBytes("[5 3] 0 d 100 200 m 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke-dasharray=\"5,3\"", svg);
    }

    [Fact]
    public void Process_DashPattern_WithPhase()
    {
        var content = Encoding.ASCII.GetBytes("[4 2] 1 d 100 200 m 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke-dasharray=\"4,2\"", svg);
        Assert.Contains("stroke-dashoffset=\"1\"", svg);
    }

    [Fact]
    public void Process_FillRule_EvenOdd_WithFStar()
    {
        var content = Encoding.ASCII.GetBytes("100 200 50 50 re f*");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("fill-rule=\"evenodd\"", svg);
    }

    [Fact]
    public void Process_FillRule_Nonzero_WithF()
    {
        var content = Encoding.ASCII.GetBytes("100 200 50 50 re f");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        // Nonzero is the default, so fill-rule="evenodd" should NOT be present
        Assert.DoesNotContain("fill-rule=\"evenodd\"", svg);
    }

    [Fact]
    public void Process_FillAndStroke_BStar_HasEvenOdd()
    {
        var content = Encoding.ASCII.GetBytes("1 0 0 rg 0 1 0 RG 100 200 50 50 re B*");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("fill-rule=\"evenodd\"", svg);
        Assert.Contains("fill=\"#FF0000\"", svg);
        Assert.Contains("stroke=\"#00FF00\"", svg);
    }

    [Fact]
    public void Process_CmykFill_k_Operator()
    {
        // Cyan (1,0,0,0) as the renderers paint it: through their CMYK profile table
        var content = Encoding.ASCII.GetBytes("1 0 0 0 k 100 200 50 50 re f");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains($"fill=\"{CmykHex(1, 0, 0, 0)}\"", svg);
    }

    [Fact]
    public void Process_CmykStroke_K_Operator()
    {
        // Magenta (0,1,0,0) as the renderers paint it
        var content = Encoding.ASCII.GetBytes("0 1 0 0 K 100 200 m 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains($"stroke=\"{CmykHex(0, 1, 0, 0)}\"", svg);
    }

    [Fact]
    public void Process_CmykFill_WithKey()
    {
        // Black ink (0,0,0,1) as the renderers paint it
        var content = Encoding.ASCII.GetBytes("0 0 0 1 k 100 200 50 50 re f");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains($"fill=\"{CmykHex(0, 0, 0, 1)}\"", svg);
    }

    /// <summary>The hex colour the renderers' CMYK profile table gives a process colour.</summary>
    private static string CmykHex(double c, double m, double y, double k)
    {
        var (r, g, b) = CmykToRgbLut.Convert(c, m, y, k);
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    [Fact]
    public void Process_GrayscaleStroke_G_Operator()
    {
        var content = Encoding.ASCII.GetBytes("0.5 G 100 200 m 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke=\"#808080\"", svg);
    }

    [Fact]
    public void Process_GrayscaleFill_g_Operator()
    {
        var content = Encoding.ASCII.GetBytes("0.5 g 100 200 50 50 re f");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("fill=\"#808080\"", svg);
    }

    [Fact]
    public void Process_TStar_MovesToNextLine()
    {
        // Set TL=14, then T* moves down. Two text lines.
        var content = Encoding.ASCII.GetBytes("BT /F1 12 Tf 100 700 Td 14 TL (Line1) Tj T* (Line2) Tj ET");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("Line1", svg);
        Assert.Contains("Line2", svg);
        // T* moves the line down by the leading (700 - 14 = 686). Runs are emitted
        // in top-down page coordinates with per-glyph x positions, so Line2 lands
        // at y = 792 - 686 = 106 with its x list starting at 100.
        Assert.Contains("y=\"106.0\"", svg);
        Assert.Contains("x=\"100.0", svg);
    }

    [Fact]
    public void Process_SingleQuote_ShowsTextOnNextLine()
    {
        // ' is equivalent to T* followed by Tj
        var content = Encoding.ASCII.GetBytes("BT /F1 12 Tf 100 700 Td 14 TL (Line1) Tj (Line2) ' ET");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("Line1", svg);
        Assert.Contains("Line2", svg);
    }

    [Fact]
    public void Process_CmTransform_BakedIntoCoordinates()
    {
        var content = Encoding.ASCII.GetBytes("q 2 0 0 2 100 200 cm 50 50 20 20 re f Q");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        // Coordinates are flattened: (50,50) under [2 0 0 2 100 200] is (200,300)
        // in PDF space, i.e. y = 792 - 300 = 492 top-down. No <g> groups emitted.
        Assert.Contains("M200 492", svg);
        Assert.DoesNotContain("<g ", svg);
    }

    [Fact]
    public void Process_CmTransform_RestoredByQ()
    {
        var content = Encoding.ASCII.GetBytes("q 1 0 0 1 50 50 cm 10 10 20 20 re f Q 30 30 10 10 re f");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        // First rect translated by (50,50): (60,60) → y' = 792-60 = 732.
        // After Q the translation is gone: (30,30) → y' = 762.
        Assert.Contains("M60 732", svg);
        Assert.Contains("M30 762", svg);
    }

    [Fact]
    public void Process_QSaveRestore_PreservesLineWidth()
    {
        // Set line width to 5, save, change to 2, stroke, restore, stroke with 5
        var content = Encoding.ASCII.GetBytes(
            "5 w q 2 w 100 100 m 200 100 l S Q 100 200 m 200 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke-width=\"2\"", svg);
        Assert.Contains("stroke-width=\"5\"", svg);
    }

    [Fact]
    public void Process_QSaveRestore_PreservesFillColor()
    {
        var content = Encoding.ASCII.GetBytes(
            "q 1 0 0 rg 10 10 50 50 re f Q 10 10 50 50 re f");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        // First fill red, after Q restore fill is back to black (default)
        Assert.Contains("fill=\"#FF0000\"", svg);
        Assert.Contains("fill=\"#000000\"", svg);
    }

    [Fact]
    public void Process_QSaveRestore_PreservesDashPattern()
    {
        var content = Encoding.ASCII.GetBytes(
            "q [5 3] 0 d 100 100 m 200 100 l S Q 100 200 m 200 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("stroke-dasharray=\"5,3\"", svg);
        // After Q, the second stroke should NOT have dasharray
        // Count occurrences of stroke-dasharray — should be exactly 1
        var count = svg.Split(new[] { "stroke-dasharray" }, StringSplitOptions.None).Length - 1;
        Assert.Equal(1, count);
    }

    [Fact]
    public void Process_B_FillAndStroke_UsesSeparateColors()
    {
        // fill=green, stroke=red
        var content = Encoding.ASCII.GetBytes("0 1 0 rg 1 0 0 RG 100 200 50 50 re B");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("fill=\"#00FF00\"", svg);
        Assert.Contains("stroke=\"#FF0000\"", svg);
    }

    [Fact]
    public void Process_b_ClosesFillAndStroke()
    {
        // b = close path, fill, and stroke
        var content = Encoding.ASCII.GetBytes("0 1 0 rg 1 0 0 RG 100 200 m 200 300 l 300 200 l b");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("<path", svg);
        Assert.Contains("Z", svg); // path should be closed
        Assert.Contains("fill=\"#00FF00\"", svg);
        Assert.Contains("stroke=\"#FF0000\"", svg);
    }

    [Fact]
    public void Process_bStar_ClosesFillEvenOddAndStroke()
    {
        var content = Encoding.ASCII.GetBytes("1 0 0 rg 0 0 1 RG 100 200 m 200 300 l 300 200 l b*");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("fill-rule=\"evenodd\"", svg);
        Assert.Contains("Z", svg);
    }

    [Fact]
    public void Process_TD_SetsLeading()
    {
        // TD sets leading to -ty, then T* uses that
        var content = Encoding.ASCII.GetBytes("BT /F1 12 Tf 100 700 Td 0 -14 TD (Line1) Tj T* (Line2) Tj ET");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.Contains("Line1", svg);
        Assert.Contains("Line2", svg);
    }

    [Fact]
    public void Process_DefaultLineWidth_NoAttribute()
    {
        // Default line width is 1.0 — should NOT emit stroke-width attribute
        var content = Encoding.ASCII.GetBytes("100 200 m 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.DoesNotContain("stroke-width", svg);
    }

    [Fact]
    public void Process_DefaultLineCap_NoAttribute()
    {
        var content = Encoding.ASCII.GetBytes("100 200 m 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.DoesNotContain("stroke-linecap", svg);
    }

    [Fact]
    public void Process_DefaultLineJoin_NoAttribute()
    {
        var content = Encoding.ASCII.GetBytes("100 200 m 200 300 l 300 200 l S");
        var data = PdfBuilder.BuildWithTextContent(content);
        using var doc = Document.Open(data);

        var device = new SvgDevice();
        var svg = device.Process(doc.Pages[1]);
        Assert.DoesNotContain("stroke-linejoin", svg);
    }

    private const string RedToBlueAxial =
        "<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 1 0] /Extend [true true] " +
        "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >>";

    private const string RedToBlueAxialUnextended =
        "<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 1 0] /Extend [false false] " +
        "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >>";

    // The band of the unit-square axial shading placed by "200 0 0 100 100 500 cm": its axis runs from
    // (100,292) to (300,292) on the flipped page, and the band reaches 1404 (the page's width plus
    // height) either side of it, to be cut by the clip.
    private const string AxisBand = "d=\"M100 1696 L100 -1112 L300 -1112 L300 1696 Z\" fill=\"url(#sh1)\" stroke=\"none\"";

    [Fact]
    public void Process_ShOperator_PaintsTheAxisBandWithAGradientInShadingSpace()
    {
        // The unit-square shading is placed by the CTM and clipped to a rectangle.
        var data = BuildWithResources("q 100 500 200 100 re W n 200 0 0 100 100 500 cm /Sh1 sh Q",
            $"/Shading << /Sh1 {RedToBlueAxialUnextended} >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains("<linearGradient id=\"sh1\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"0\" " +
            "gradientTransform=\"matrix(200 0 0 -100 100 292)\">", svg);
        Assert.Contains("<stop offset=\"0%\" stop-color=\"#ff0000\" />", svg);
        Assert.Contains("<stop offset=\"100%\" stop-color=\"#0000ff\" />", svg);
        Assert.Contains("clip-path=\"url(#clip1)\"  clip-rule=\"evenodd\" transform=\"matrix(1 0 0 1 0 0)\" " + AxisBand, svg);
        // Nothing beyond the band: no solid end colours.
        Assert.DoesNotContain("fill=\"#ff0000\"", svg);
        Assert.DoesNotContain("fill=\"#0000ff\"", svg);
    }

    [Fact]
    public void Process_ShOperator_ExtendedEndsAddTheirSolidColoursBeyondTheBand()
    {
        var data = BuildWithResources("q 100 500 200 100 re W n 200 0 0 100 100 500 cm /Sh1 sh Q",
            $"/Shading << /Sh1 {RedToBlueAxial} >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains(AxisBand, svg);
        // The start colour fills from the band's first edge away from the axis, the end colour from its last.
        Assert.Contains("clip-path=\"url(#clip1)\"  clip-rule=\"evenodd\" transform=\"matrix(1 0 0 1 0 0)\" " +
            "d=\"M100 1696 L100 -1112 L-1304 -1112 L-1304 1696 Z\" fill=\"#ff0000\" stroke=\"none\"", svg);
        Assert.Contains("clip-path=\"url(#clip1)\"  clip-rule=\"evenodd\" transform=\"matrix(1 0 0 1 0 0)\" " +
            "d=\"M300 1696 L300 -1112 L1704 -1112 L1704 1696 Z\" fill=\"#0000ff\" stroke=\"none\"", svg);
    }

    [Fact]
    public void Process_ShadingPatternFill_PaintsTheGradientPlacedByThePatternMatrix()
    {
        // The pattern matrix maps the shading into page space; a later rg returns to a flat fill.
        var data = BuildWithResources("/Pattern cs /P1 scn 100 500 200 100 re f 0 0 1 rg 100 100 50 50 re f",
            $"/Pattern << /P1 << /PatternType 2 /Matrix [200 0 0 200 100 500] /Shading {RedToBlueAxial} >> >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains("gradientTransform=\"matrix(200 0 0 -200 100 292)\"", svg);
        Assert.Contains("fill=\"url(#sh1)\"", svg);
        Assert.Contains("fill=\"#0000FF\"", svg);
    }

    [Fact]
    public void Process_TilingPatternFill_KeepsTheFlatColour()
    {
        var data = BuildWithResources("1 0 0 rg /Pattern cs /P1 scn 100 500 200 100 re f",
            "/Pattern << /P1 << /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 10 10] /XStep 10 /YStep 10 /Resources << >> /Length 0 >> >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.DoesNotContain("url(#", svg);
        Assert.Contains("fill=\"#FF0000\"", svg);
    }

    [Fact]
    public void Process_TilingPatternFill_RepeatsTheCellPlacedByThePatternMatrix()
    {
        // A coloured tiling pattern whose cell paints a blue square in the lower left of a 10 x 10 step.
        var data = BuildWithPattern("1 0 0 rg /Pattern cs /P1 scn 100 500 200 100 re f",
            "/PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 10 10] /XStep 10 /YStep 10 /Matrix [1 0 0 1 100 500] /Resources << >>",
            "0 0 1 rg 0 0 5 5 re f");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains("<pattern id=\"tp1\" patternUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"10\" height=\"10\" " +
            "patternTransform=\"matrix(1 0 0 -1 100 292)\">", svg);
        Assert.Contains("fill=\"url(#tp1)\"", svg);
        // The cell's square is drawn in pattern space, clipped to the cell's box.
        var cell = svg.Substring(svg.IndexOf("<pattern id=\"tp1\"", StringComparison.Ordinal));
        cell = cell.Substring(0, cell.IndexOf("</pattern>", StringComparison.Ordinal));
        Assert.Contains("clip-path=\"url(#tp1c)\"", cell);
        Assert.Contains("fill=\"#0000FF\"", cell);
        Assert.Contains("<clipPath id=\"tp1c\"><path d=\"M0 0 L10 0 L10 10 L0 10 Z\" /></clipPath>", svg);
    }

    /// <summary>A coloured tiling pattern whose 10 x 10 cell lies below and left of the pattern origin, a blue square in
    /// its lower-left quarter.</summary>
    private static byte[] BuildWithOffOriginPattern() =>
        BuildWithPattern("1 0 0 rg /Pattern cs /P1 scn 100 500 200 100 re f",
            "/PatternType 1 /PaintType 1 /TilingType 1 /BBox [-10 -10 0 0] /XStep 10 /YStep 10 /Matrix [1 0 0 1 100 500] /Resources << >>",
            "0 0 1 rg -10 -10 5 5 re f");

    [Fact]
    public void Process_TilingPatternAwayFromTheOrigin_StatesItsWindowAsTheViewBox()
    {
        // A viewer draws a pattern's content from its tile's corner: the viewBox keeps the cell in the pattern's own
        // coordinates, where the cell drawn 10 below and left of the tile's corner fell outside the tile.
        using var doc = Document.Open(BuildWithOffOriginPattern());

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains("<pattern id=\"tp1\" patternUnits=\"userSpaceOnUse\" x=\"-10\" y=\"-10\" width=\"10\" height=\"10\" " +
            "viewBox=\"-10 -10 10 10\" patternTransform=", svg);
    }

    [Fact]
    public void Process_TilingPatternAwayFromTheOrigin_ReadsBackWithItsCellInPlace()
    {
        // Read back, the viewBox maps the cell onto the tile at the tile's corner: the cell's own coordinates, unmoved.
        using var doc = Document.Open(BuildWithOffOriginPattern());
        var svg = new SvgDevice().Process(doc.Pages[1]);

        using var back = Aspose.Pdf.Converters.SvgToPdfConverter.Convert(Encoding.UTF8.GetBytes(svg));
        var page = back.Pages[1];
        var patterns = page.Reader.ResolveDict(page.Reader.ResolveDict(page.Dict.Get("Resources"))!.Get("Pattern"));
        Assert.NotNull(patterns);
        var cell = Encoding.ASCII.GetString(page.Reader.DecodeStream(page.Reader.ResolveStream(patterns!.Get(patterns.Keys.First()))!));
        Assert.StartsWith("1 0 0 1 0 0 cm", cell);
    }

    [Fact]
    public void Process_UncolouredTilingPattern_DrawsTheCellInTheOperandsColour()
    {
        var data = BuildWithPattern("/Cs1 cs 0 1 0 /P1 scn 100 500 200 100 re f",
            "/PatternType 1 /PaintType 2 /TilingType 1 /BBox [0 0 10 10] /XStep 10 /YStep 10 /Resources << >>",
            "0 0 5 5 re f", "/ColorSpace << /Cs1 [/Pattern /DeviceRGB] >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        var cell = svg.Substring(svg.IndexOf("<pattern id=\"tp1\"", StringComparison.Ordinal));
        cell = cell.Substring(0, cell.IndexOf("</pattern>", StringComparison.Ordinal));
        Assert.Contains("fill=\"#00FF00\"", cell);
    }

    [Fact]
    public void Process_NonEmbeddedHelvetica_ShipsATaggedArialSubset()
    {
        var data = PdfBuilder.BuildWithTextContent(Encoding.ASCII.GetBytes("BT /F1 12 Tf (Hello) Tj ET"));
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        var face = System.Text.RegularExpressions.Regex.Match(svg, "@font-face \\{font-family:'(?<f>[A-Z]{6}\\+Arial)';");
        Assert.True(face.Success, "no tagged Arial face shipped");
        Assert.Contains($"font-family:'{face.Groups["f"].Value}',Helvetica, Arial, sans-serif;font-size:", svg);
        Assert.DoesNotContain("font-weight", svg);
        Assert.DoesNotContain("font-style", svg);
    }

    /// <summary>The character table of the one face the drawing ships, and its glyphs' outlines.</summary>
    private static Aspose.Pdf.Text.GlyphOutlineParser ShippedFace(string svg)
    {
        var font = System.Text.RegularExpressions.Regex.Match(svg, "base64,(?<d>[A-Za-z0-9+/=]+)");
        Assert.True(font.Success, "no face shipped");
        return new Aspose.Pdf.Text.GlyphOutlineParser(Convert.FromBase64String(font.Groups["d"].Value));
    }

    [Fact]
    public void Process_ACodeWithNoTextInAStandIn_IsAPlaceholderTheFaceDrawsAsNothing()
    {
        // Code 0 decodes to a control character, which the text cannot hold: its slot is the placeholder.
        var data = BuildWithResources("BT /F1 12 Tf 100 700 Td (a\\000b) Tj ET",
            "/Font << /F1 << /Type /Font /Subtype /TrueType /BaseFont /Arial /Encoding /WinAnsiEncoding >> >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains(">aꢀb</text>", svg);
        var face = ShippedFace(svg);
        Assert.True(face.CMap.TryGetValue(0xA880, out var gid) && gid > 0, "the face has no glyph for the placeholder");
        Assert.True(face.GetOutline(gid) is not { Contours.Length: > 0 });
    }

    [Fact]
    public void Process_TextShownToClip_ClipsTheFillAfterItsTextObjectToTheGlyphs()
    {
        // An advertisement's letters: text added to the clip (mode 7), then a fill over the whole box shows through them.
        var data = BuildWithResources("BT /F1 48 Tf 7 Tr 100 600 Td (O) Tj ET 1 0 0 rg 0 0 612 792 re f",
            "/Font << /F1 << /Type /Font /Subtype /TrueType /BaseFont /Arial /Encoding /WinAnsiEncoding >> >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.DoesNotContain("<text", svg);
        var fill = System.Text.RegularExpressions.Regex.Match(svg, "<path clip-path=\"url\\(#(?<c>clip\\d+)\\)\"[^>]*fill=\"#FF0000\"");
        Assert.True(fill.Success, "the fill is not clipped");
        var clip = System.Text.RegularExpressions.Regex.Match(svg, $"<clipPath id=\"{fill.Groups["c"].Value}\"[^>]*><path d=\"(?<d>[^\"]*)\"");
        Assert.True(clip.Success);
        // The letter's curves, within its box on the page: 100 to about 137 across, about 158 to 192 down.
        Assert.Contains("C", clip.Groups["d"].Value);
        var numbers = System.Text.RegularExpressions.Regex.Matches(clip.Groups["d"].Value, @"-?\d+(\.\d+)?")
            .Cast<System.Text.RegularExpressions.Match>().Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var xs = numbers.Where((_, i) => i % 2 == 0).ToList();
        var ys = numbers.Where((_, i) => i % 2 == 1).ToList();
        Assert.InRange(xs.Min(), 100, 105);
        Assert.InRange(xs.Max(), 130, 140);
        Assert.InRange(ys.Min(), 150, 160);
        Assert.InRange(ys.Max(), 190, 194);
    }

    [Fact]
    public void Process_ASpaceTheEncodingNamesInAStandIn_HasAnEmptyGlyphInTheFace()
    {
        // /space names no glyph of the program: the code shows nothing, and the face still carries its character.
        var data = BuildWithResources("BT /F1 12 Tf 100 700 Td (a b) Tj ET",
            "/Font << /F1 << /Type /Font /Subtype /TrueType /BaseFont /Arial " +
            "/Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [32 /space] >> >> >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains(">a b</text>", svg);
        var face = ShippedFace(svg);
        Assert.True(face.CMap.TryGetValue(' ', out var gid) && gid > 0, "the face has no glyph for the space");
        Assert.True(face.GetOutline(gid) is not { Contours.Length: > 0 });
    }

    [Fact]
    public void Process_ASpaceTheEncodingNamesInTurnedText_IsAsWideAsTheFontSaysInTheFace()
    {
        // Text turned on the page is written without a place for each glyph: a reader lays it out by the face's
        // advances, so the empty glyph of the space is as wide as the font's own width for it (400 of 1000), where a
        // guessed half em moved every later word along and left a raised figure standing inside the line.
        var widths = "400 " + string.Join(" ", Enumerable.Repeat("556", 'b' - ' '));
        var data = BuildWithResources("BT /F1 12 Tf 0 1 -1 0 100 100 Tm (a b) Tj ET",
            "/Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /FirstChar 32 /LastChar 98 /Widths [" + widths + "] " +
            "/Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [32 /space] >> >> >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains(">a b</text>", svg);
        var face = ShippedFace(svg);
        Assert.True(face.CMap.TryGetValue(' ', out var gid) && gid > 0, "the face has no glyph for the space");
        Assert.Equal((int)Math.Round(400 * face.UnitsPerEm / 1000.0), face.GetAdvanceWidth(gid));
    }

    [Fact]
    public void Process_NonEmbeddedTimesBoldItalic_ShipsTheStyledSubstituteAndAsksForItsStyle()
    {
        var data = BuildWithResources("BT /F1 12 Tf (Hello) Tj ET",
            "/Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Times-BoldItalic /Encoding /WinAnsiEncoding >> >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        var face = System.Text.RegularExpressions.Regex.Match(svg, "@font-face \\{font-family:'(?<f>[A-Z]{6}\\+Times New Roman Bold Italic)';");
        Assert.True(face.Success, "no tagged Times New Roman Bold Italic face shipped");
        Assert.Contains($"font-family:'{face.Groups["f"].Value}',Times New Roman, serif;font-style:italic;font-weight:bold;font-size:", svg);
    }

    [Fact]
    public void Process_NonEmbeddedTimesBoldItalic_DeclaresTheStandInsWeightAndSlant()
    {
        // The run asks for bold italic: the face declares it is, so a browser draws its glyphs as they are, not bolder
        // and slanted again.
        var data = BuildWithResources("BT /F1 12 Tf (Hello) Tj ET",
            "/Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Times-BoldItalic /Encoding /WinAnsiEncoding >> >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Matches("@font-face \\{font-family:'[A-Z]{6}\\+Times New Roman Bold Italic';\\s*font-weight:bold;\\s*font-style:italic;", svg);
    }

    [Fact]
    public void Process_EmbeddedFont_ShipsASubsetWithTheLineMetricsTheFontDeclares()
    {
        // The descriptor declares ascent 800 and descent -200, the glyphs drawn reach only 0..700: the subset's line
        // metrics are the font's, so a reader of the subset places the line's box where the page did.
        var data = PdfBuilder.BuildWithEmbeddedTrueTypeFont("Hello");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        var font = System.Text.RegularExpressions.Regex.Match(svg, "base64,(?<d>[A-Za-z0-9+/=]+)");
        Assert.True(font.Success, "no embedded face shipped");
        var ttf = System.Convert.FromBase64String(font.Groups["d"].Value);
        var hhea = SfntTable(ttf, "hhea");
        Assert.Equal(800, (short)((ttf[hhea + 4] << 8) | ttf[hhea + 5]));
        Assert.Equal(-200, (short)((ttf[hhea + 6] << 8) | ttf[hhea + 7]));
        var os2 = SfntTable(ttf, "OS/2");
        Assert.Equal(800, (short)((ttf[os2 + 68] << 8) | ttf[os2 + 69]));
        Assert.Equal(-200, (short)((ttf[os2 + 70] << 8) | ttf[os2 + 71]));
    }

    /// <summary>Where the table <paramref name="tag"/> of a font program starts.</summary>
    private static int SfntTable(byte[] sfnt, string tag)
    {
        var count = (sfnt[4] << 8) | sfnt[5];
        for (var i = 0; i < count; i++)
        {
            var entry = 12 + 16 * i;
            if (Encoding.ASCII.GetString(sfnt, entry, 4) == tag)
                return (sfnt[entry + 8] << 24) | (sfnt[entry + 9] << 16) | (sfnt[entry + 10] << 8) | sfnt[entry + 11];
        }
        throw new InvalidDataException($"the program has no {tag} table");
    }

    [Fact]
    public void Process_AxialShWithABoundingBox_PaintsTheBoxWhateverItsExtend()
    {
        // The axis (150..250) is shorter than the box (100..300 x 100..200) and neither end is extended:
        // the box is painted, the gradient padding the bands beyond the axis ends with the end colours.
        var data = BuildWithResources("q 50 50 300 300 re W n /Sh0 sh Q",
            "/Shading << /Sh0 << /ShadingType 2 /ColorSpace /DeviceRGB /BBox [100 100 300 200] /Coords [150 150 250 150] " +
            "/Extend [false false] /Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >> >>");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains("x1=\"150\" y1=\"150\" x2=\"250\" y2=\"150\"", svg);
        Assert.DoesNotContain("spreadMethod", svg);
        Assert.Contains("d=\"M100 692 L300 692 L300 592 L100 592 Z\" fill=\"url(#sh1)\"", svg);
        Assert.DoesNotContain("fill=\"#ff0000\"", svg);
        Assert.DoesNotContain("fill=\"#0000ff\"", svg);
    }

    /// <summary>Red at the inner circle (centre 200,200, radius r0) to blue at the outer one (radius 100).</summary>
    private static string RedToBlueRadial(int r0, string extend) =>
        $"<< /ShadingType 3 /ColorSpace /DeviceRGB /Coords [200 200 {r0} 200 200 100] /Extend [{extend}] " +
        "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >>";

    private static string RadialSvg(int r0, string extend)
    {
        var data = BuildWithResources("q 20 20 360 360 re W n /Sh0 sh Q", $"/Shading << /Sh0 {RedToBlueRadial(r0, extend)} >>");
        using var doc = Document.Open(data);
        return new SvgDevice().Process(doc.Pages[1]);
    }

    // The outer circle (radius 100 about 200,200 on the flipped page: centre 200,592) and the inner one of radius 30.
    private const string OuterCircle = "d=\"M300 592 C";
    private const string InnerCircle = " M230 592 C";
    private const string WholePage = "d=\"M0 0 L612 0 L612 792 L0 792 Z\"";

    [Fact]
    public void Process_RadialSh_UnextendedPaintsOnlyTheDiscOfItsOuterCircle()
    {
        var svg = RadialSvg(0, "false false");
        Assert.Contains("<radialGradient id=\"sh1\"", svg);
        Assert.Contains("<stop offset=\"0%\" stop-color=\"#ff0000\" />", svg);
        Assert.Contains(OuterCircle, svg);
        Assert.DoesNotContain(WholePage, svg);
    }

    [Fact]
    public void Process_RadialSh_ExtendedOuterEndPaintsBeyondItsCircle()
    {
        var svg = RadialSvg(0, "false true");
        Assert.Contains(WholePage + " fill=\"url(#sh1)\" fill-rule=\"evenodd\"", svg);
    }

    [Fact]
    public void Process_RadialSh_InnerRadiusStartsTheRampAndLeavesItsDiscUnpaintedUnlessExtended()
    {
        // The ramp runs from the inner circle: its first stop sits at 30% of the outer radius.
        var hole = RadialSvg(30, "false false");
        Assert.Contains("<stop offset=\"30%\" stop-color=\"#ff0000\" />", hole);
        Assert.Contains("<stop offset=\"100%\" stop-color=\"#0000ff\" />", hole);
        Assert.Contains(OuterCircle, hole);
        Assert.Contains(InnerCircle, hole);
        Assert.Contains("fill-rule=\"evenodd\"", hole);

        // Extending the inner end fills its disc - the gradient's padding gives it the first stop's red.
        var disc = RadialSvg(30, "true false");
        Assert.Contains(OuterCircle, disc);
        Assert.DoesNotContain(InnerCircle, disc);

        var both = RadialSvg(30, "true true");
        Assert.Contains(WholePage, both);
        Assert.DoesNotContain(InnerCircle, both);
    }

    /// <summary>A page whose resources name one tiling pattern, P1: a pattern stream of the given dictionary entries and
    /// cell content, as object 5.</summary>
    private static byte[] BuildWithPattern(string content, string patternEntries, string cellContent, string extraResources = "") =>
        BuildWithStream(content, $"/Pattern << /P1 5 0 R >> {extraResources}", patternEntries, Encoding.ASCII.GetBytes(cellContent));

    /// <summary>A one-page letter-size PDF with the given content and page resources, and one more stream - of the given
    /// dictionary entries and data - as object 5, which the resources name as <c>5 0 R</c>.</summary>
    private static byte[] BuildWithStream(string content, string resources, string streamEntries, byte[] streamData)
    {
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
        Write($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << {resources} >> >>\nendobj\n");
        offsets[3] = ms.Position;
        Write($"4 0 obj\n<< /Length {bytes.Length} >>\nstream\n");
        ms.Write(bytes);
        Write("\nendstream\nendobj\n");
        offsets[4] = ms.Position;
        Write($"5 0 obj\n<< {streamEntries} /Length {streamData.Length} >>\nstream\n");
        ms.Write(streamData);
        Write("\nendstream\nendobj\n");
        var xref = ms.Position;
        Write("xref\n0 6\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:D10} 00000 n \n");
        Write($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    [Fact]
    public void Process_TransparencyGroupDrawnMultiplied_CompositesTheGroupMultipliedAndItsContentNormally()
    {
        // The group's own state resets the blend mode: its content paints normally inside the group, and the group as a
        // whole is multiplied over the page.
        var data = BuildWithStream("q /GM gs /Fm0 Do Q",
            "/ExtGState << /GM << /Type /ExtGState /BM /Multiply >> >> /XObject << /Fm0 5 0 R >>",
            "/Type /XObject /Subtype /Form /BBox [0 0 612 792] /Group << /S /Transparency >> " +
            "/Resources << /ExtGState << /GN << /Type /ExtGState /BM /Normal >> >> >>",
            Encoding.ASCII.GetBytes("/GN gs 1 0 0 rg 100 100 200 200 re f"));
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        const string MultipliedGroup = "<g style=\"mix-blend-mode:multiply\">";
        var group = svg.IndexOf(MultipliedGroup, StringComparison.Ordinal);
        Assert.True(group >= 0, "the group is not multiplied");
        var square = svg.IndexOf("fill=\"#FF0000\"", StringComparison.Ordinal);
        Assert.True(square > group, "the group's square is not inside the group");
        // Only the group is multiplied: the square itself states no mode.
        Assert.DoesNotContain("mix-blend-mode", svg.Substring(group + MultipliedGroup.Length));
    }

    [Fact]
    public void Process_PageSettingABlendMode_DeclaresItsClassInThePageStyleSheet()
    {
        var svg = new SvgDevice().Process(Document.Open(BuildWithResources(
            "q /GB gs 1 0 0 rg 100 100 200 200 re f Q q /GM gs 0 0 1 rg 150 150 200 200 re f Q q /GN gs 0 1 0 rg 10 10 5 5 re f Q",
            "/ExtGState << /GB << /Type /ExtGState /BM /ColorBurn >> /GM << /Type /ExtGState /BM /Multiply >> " +
            "/GN << /Type /ExtGState /BM /Normal >> >>")).Pages[1]);

        Assert.Contains("<style type=\"text/css\">.colorburn{ mix-blend-mode:color-burn; }.multiply{ mix-blend-mode:multiply; }</style>", svg);
    }

    [Theory]
    [InlineData("BT /F1 10 Tf 50 Tz 100 700 Td (AB) Tj ET", "106.67")]
    [InlineData("BT /F1 1 Tf 6 0 0 12 100 700 Tm (AB) Tj ET", "108.004")]
    public void Process_TextScaledAcross_IsDrawnScaledAboutItsOriginWithItsGlyphsPlacedInThatSpace(string content, string secondX)
    {
        // Helvetica's A is 667 units wide: at half its height's width the run is scaled to half about x = 100, and the B
        // standing 3.335 pt (or 4.002 pt) after the A on the page stands twice that far after it in the scaled space.
        var svg = new SvgDevice().Process(Document.Open(BuildWithResources(content,
            "/Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >>")).Pages[1]);

        Assert.Contains($"<text transform=\"matrix(0.5 0 0 1 50 0)\" x=\"100.0 {secondX}\" y=\"92.0\"", svg);
    }

    [Theory]
    [InlineData("200 0 0 100 100 500 cm", "<image x=\"100\" y=\"192\" width=\"200\" height=\"100\" ")]
    [InlineData("200 0 0 -100 100 600 cm", "transform=\"matrix\\(200 -?0 -?0 100 100 192\\) scale\\(1,-1\\)\"")]
    [InlineData("-200 0 0 100 300 500 cm", "transform=\"matrix\\(-200 -?0 -?0 -100 300 292\\) scale\\(1,-1\\)\"")]
    public void Process_AxisAlignedImage_KeepsItsOrientation(string placement, string expected)
    {
        // A two-pixel picture, red then blue: drawn the page's way up it is placed by its box; turned over (an image the
        // unflipped space of a pattern cell draws upright) or mirrored, by its matrix, so it is not drawn the wrong way.
        var data = BuildWithStream($"q {placement} /Im0 Do Q", "/XObject << /Im0 5 0 R >>",
            "/Type /XObject /Subtype /Image /Width 2 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8",
            new byte[] { 255, 0, 0, 0, 0, 255 });
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Matches(expected, svg);
    }

    /// <summary>The number of times a pattern occurs in the drawing.</summary>
    private static int Count(string svg, string pattern) => System.Text.RegularExpressions.Regex.Matches(svg, pattern).Count;

    [Fact]
    public void Process_Type3Text_DefinesEachGlyphOncePerPaintAndUsesItWhereEachShowingStands()
    {
        // A Type 3 font whose glyph "square" fills 750 x 750 glyph units and advances 1000: at 10 pt the squares are
        // 7.5 pt wide, 10 pt apart, filled in the text's colour (the procedure describes only the shape, d1). The two red
        // showings use one definition, the blue one a second.
        var data = BuildWithStream("1 0 0 rg BT /F3 10 Tf 100 700 Td (aa) Tj ET 0 0 1 rg BT /F3 10 Tf 100 600 Td (a) Tj ET",
            "/Font << /F3 << /Type /Font /Subtype /Type3 /FontBBox [0 0 750 750] /FontMatrix [0.001 0 0 0.001 0 0] " +
            "/CharProcs << /square 5 0 R >> /Encoding << /Type /Encoding /Differences [97 /square] >> " +
            "/FirstChar 97 /LastChar 97 /Widths [1000] >> >>",
            "", Encoding.ASCII.GetBytes("1000 0 0 0 750 750 d1 0 0 750 750 re f"));
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.DoesNotContain("<text", svg);
        Assert.Equal(2, Count(svg, "<g id=\"t3g"));
        Assert.Matches("<g id=\"t3g1\"><path [^>]*d=\"M0 0 L750 0 [^\"]*\"[^>]*fill=\"#FF0000\"", svg);
        Assert.Matches("<g id=\"t3g2\"><path [^>]*d=\"M0 0 L750 0 [^\"]*\"[^>]*fill=\"#0000FF\"", svg);
        Assert.Equal(3, Count(svg, "<use "));
        Assert.Contains("<use xlink:href=\"#t3g1\" transform=\"matrix(0.01 0 0 -0.01 100 92)\" />", svg);
        Assert.Contains("<use xlink:href=\"#t3g1\" transform=\"matrix(0.01 0 0 -0.01 110 92)\" />", svg);
        Assert.Contains("<use xlink:href=\"#t3g2\" transform=\"matrix(0.01 0 0 -0.01 100 192)\" />", svg);
    }

    /// <summary>The pixels of the one PNG the drawing embeds, four bytes a pixel when it has alpha and three when not.</summary>
    private static (byte[] Pixels, bool HasAlpha) OnlyPicture(string svg)
    {
        var m = Assert.Single(System.Text.RegularExpressions.Regex.Matches(svg, "data:image/png;base64,([^\"]+)")
            .Cast<System.Text.RegularExpressions.Match>());
        var (pixels, _, _, hasAlpha) = Aspose.Pdf.Facades.PdfFileMend.DecodePng(Convert.FromBase64String(m.Groups[1].Value));
        return (pixels, hasAlpha);
    }

    [Theory]
    [InlineData("/CS [/I /RGB 1 <FF00000000FF>] /F [/AHx]", "")]
    [InlineData("/CS /CS0 /F /AHx", "/ColorSpace << /CS0 [/Indexed /DeviceRGB 1 <FF00000000FF>] >>")]
    public void Process_InlineImage_IsDrawnAsAnImageOfItsEntriesIs(string entries, string resources)
    {
        // A two-pixel picture set inline, red then blue through a palette: placed by its box as the image XObject is.
        var svg = new SvgDevice().Process(Document.Open(BuildWithResources(
            $"q 200 0 0 100 100 500 cm BI /W 2 /H 1 /BPC 8 {entries} ID 0001> EI Q 0 0 1 rg 10 10 5 5 re f", resources)).Pages[1]);

        Assert.Contains("<image x=\"100\" y=\"192\" width=\"200\" height=\"100\" ", svg);
        Assert.Equal(new byte[] { 255, 0, 0, 0, 0, 255 }, OnlyPicture(svg).Pixels);
        // The content after the image is read on.
        Assert.Contains("fill=\"#0000FF\"", svg);
    }

    [Fact]
    public void Process_ImagesUnderAFillAlpha_AreDrawnAtThatOpacity()
    {
        // A picture placed by its box and one turned a quarter, both at a fill alpha of a half; then a stencil at the
        // same alpha, which carries it in its colour.
        const string Picture = "BI /W 2 /H 1 /BPC 8 /CS [/I /RGB 1 <FF00000000FF>] /F [/AHx] ID 0001> EI";
        var svg = new SvgDevice().Process(Document.Open(BuildWithResources(
            $"/GS1 gs q 200 0 0 100 100 500 cm {Picture} Q q 0 100 -200 0 400 300 cm {Picture} Q " +
            "0 0 1 rg q 16 0 0 16 100 100 cm BI /IM true /W 2 /H 1 ID @ EI Q",
            "/ExtGState << /GS1 << /ca 0.5 >> >>")).Pages[1]);

        Assert.Contains("<image x=\"100\" y=\"192\" width=\"200\" height=\"100\" preserveAspectRatio=\"none\" opacity=\"0.5\" xlink:href=", svg);
        Assert.Contains("<image x=\"0\" y=\"-1\" width=\"1\" height=\"1\" preserveAspectRatio=\"none\" opacity=\"0.5\" transform=", svg);
        Assert.Equal(2, Count(svg, "opacity=\"0.5\""));
    }

    [Fact]
    public void Process_InlineImageMask_PaintsTheFillColourThroughItsSamples()
    {
        // Samples 0 then 1 ('@'): the first pixel paints blue, the second leaves the page as it is.
        var svg = new SvgDevice().Process(Document.Open(BuildWithResources(
            "0 0 1 rg q 16 0 0 16 100 500 cm BI /IM true /W 2 /H 1 ID @ EI Q", "")).Pages[1]);

        var (pixels, hasAlpha) = OnlyPicture(svg);
        Assert.True(hasAlpha);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 0, 0, 0 }, pixels);
    }

    [Fact]
    public void Process_ImageMaskXObject_PaintsTheFillColourThroughItsSamples()
    {
        var data = BuildWithStream("0 0 1 rg q 16 0 0 16 100 500 cm /Im0 Do Q", "/XObject << /Im0 5 0 R >>",
            "/Type /XObject /Subtype /Image /ImageMask true /Width 2 /Height 1", new byte[] { 0x40 });
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        var (pixels, hasAlpha) = OnlyPicture(svg);
        Assert.True(hasAlpha);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 0, 0, 0 }, pixels);
        // The mask keeps its one bit a pixel, under a palette of the clear entry and the fill colour.
        var png = Convert.FromBase64String(System.Text.RegularExpressions.Regex.Match(svg, "data:image/png;base64,([^\"]+)").Groups[1].Value);
        Assert.Equal((1, 3), (png[24], png[25]));
    }

    [Fact]
    public void Process_ImageMaskFilledWithAPattern_PaintsThePatternThroughItsSamples()
    {
        // Samples 0 then 1: the first pixel paints the pattern's blue cells, not the red set before the pattern.
        var data = BuildWithPattern("1 0 0 rg /Pattern cs /P1 scn q 16 0 0 16 100 500 cm BI /IM true /W 2 /H 1 ID @ EI Q",
            "/PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 10 10] /XStep 10 /YStep 10 /Resources << >>",
            "0 0 1 rg 0 0 5 5 re f");
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Contains("<path d=\"M100 292 L116 292 L116 276 L100 276 Z\" fill=\"url(#tp1)\" mask=\"url(#stm1)\" />", svg);
        Assert.Contains("<mask id=\"stm1\" maskUnits=\"userSpaceOnUse\"", svg);
        // The mask is the stencil in white: opaque where it paints, clear where it leaves the page.
        var (pixels, hasAlpha) = OnlyPicture(svg);
        Assert.True(hasAlpha);
        Assert.Equal(new byte[] { 255, 255, 255, 255, 0, 0, 0, 0 }, pixels);
    }

    [Fact]
    public void Process_ImageMaskXObjectUnderAnInvertingDecode_PaintsWhereItsSamplesAreOne()
    {
        var data = BuildWithStream("1 0 0 rg q 16 0 0 16 100 500 cm /Im0 Do Q", "/XObject << /Im0 5 0 R >>",
            "/Type /XObject /Subtype /Image /ImageMask true /Width 2 /Height 1 /Decode [1 0]", new byte[] { 0x40 });
        using var doc = Document.Open(data);

        var (pixels, _) = OnlyPicture(new SvgDevice().Process(doc.Pages[1]));
        Assert.Equal(new byte[] { 0, 0, 0, 0, 255, 0, 0, 255 }, pixels);
    }

    [Fact]
    public void Process_Type3GlyphsOfInlineImageMasks_AreDrawnInTheTextColourWhereTheGlyphsStand()
    {
        // A bitmap font: the glyph procedure paints a 750 x 750 unit stencil, at 10 pt a 7.5 pt square per glyph.
        var data = BuildWithStream("1 0 0 rg BT /F3 10 Tf 100 700 Td (aa) Tj ET",
            "/Font << /F3 << /Type /Font /Subtype /Type3 /FontBBox [0 0 750 750] /FontMatrix [0.001 0 0 0.001 0 0] " +
            "/CharProcs << /dot 5 0 R >> /Encoding << /Type /Encoding /Differences [97 /dot] >> " +
            "/FirstChar 97 /LastChar 97 /Widths [1000] >> >>",
            "", Encoding.ASCII.GetBytes("1000 0 0 0 750 750 d1 750 0 0 750 0 0 cm BI /IM true /W 1 /H 1 ID \0 EI"));
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        // One picture of the glyph, its 750 units square in glyph space, used at each showing.
        Assert.Matches("<g id=\"t3g1\"><image [^>]*transform=\"matrix\\(750 0 0 750 0 0\\) scale\\(1,-1\\)\"", svg);
        Assert.Contains("<use xlink:href=\"#t3g1\" transform=\"matrix(0.01 0 0 -0.01 100 92)\" />", svg);
        Assert.Contains("<use xlink:href=\"#t3g1\" transform=\"matrix(0.01 0 0 -0.01 110 92)\" />", svg);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, OnlyPicture(svg).Pixels);
    }

    [Fact]
    public void Process_Type3GlyphShownClipped_IsClippedInThePageSpaceAroundItsUse()
    {
        var data = BuildWithStream("1 0 0 rg 0 0 300 300 re W n BT /F3 10 Tf 100 200 Td (a) Tj ET",
            "/Font << /F3 << /Type /Font /Subtype /Type3 /FontBBox [0 0 750 750] /FontMatrix [0.001 0 0 0.001 0 0] " +
            "/CharProcs << /square 5 0 R >> /Encoding << /Type /Encoding /Differences [97 /square] >> " +
            "/FirstChar 97 /LastChar 97 /Widths [1000] >> >>",
            "", Encoding.ASCII.GetBytes("1000 0 0 0 750 750 d1 0 0 750 750 re f"));
        using var doc = Document.Open(data);

        var svg = new SvgDevice().Process(doc.Pages[1]);
        Assert.Matches("<g clip-path=\"url\\(#[^)]+\\)\"><use xlink:href=\"#t3g1\" transform=\"matrix\\(0.01 0 0 -0.01 100 592\\)\" /></g>", svg);
        Assert.DoesNotMatch("<g id=\"t3g1\">[^\n]*clip-path", svg);
    }

    private const string AlphaResources =
        "/Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> " +
        "/ExtGState << /G0 << /Type /ExtGState /ca 0 /CA 0 >> /G5 << /Type /ExtGState /ca 0.5 /CA 0.5 >> " +
        "/G1 << /Type /ExtGState /ca 1 /CA 1 >> >>";

    /// <summary>The style attribute of the text element that draws the given word.</summary>
    private static string TextStyle(string svg, string word)
    {
        var m = System.Text.RegularExpressions.Regex.Match(svg, "<text[^>]*style=\"([^\"]*)\"[^>]*>" + word + "</text>");
        Assert.True(m.Success, $"no text run for {word}");
        return m.Groups[1].Value;
    }

    [Fact]
    public void Process_TransparentText_StatesItsAlphaAsFillOpacityBesideAnSvg11Colour()
    {
        var svg = new SvgDevice().Process(Document.Open(BuildWithResources(
            "q /G0 gs BT /F1 24 Tf 72 700 Td (Grow) Tj ET Q " +
            "q /G5 gs 1 0 0 rg BT /F1 24 Tf 72 650 Td (Half) Tj ET Q " +
            "q /G1 gs BT /F1 24 Tf 72 600 Td (Solid) Tj ET Q", AlphaResources)).Pages[1]);

        Assert.DoesNotMatch("#[0-9A-Fa-f]{8}", svg);
        var grow = TextStyle(svg, "Grow");
        Assert.Contains("fill:#000000;", grow);
        Assert.Contains("fill-opacity:0;", grow);
        var half = TextStyle(svg, "Half");
        Assert.Contains("fill:#FF0000;", half);
        Assert.Contains("fill-opacity:0.5;", half);
        var solid = TextStyle(svg, "Solid");
        Assert.Contains("fill:#000000;", solid);
        Assert.DoesNotContain("opacity", solid);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Process_TransparentStrokedText_StatesItsAlphaAsStrokeOpacity(int mode)
    {
        var svg = new SvgDevice().Process(Document.Open(BuildWithResources(
            $"q /G5 gs 0 0 1 RG BT {mode} Tr /F1 24 Tf 72 650 Td (Half) Tj ET Q " +
            $"q /G1 gs BT {mode} Tr /F1 24 Tf 72 600 Td (Solid) Tj ET Q", AlphaResources)).Pages[1]);

        Assert.DoesNotMatch("#[0-9A-Fa-f]{8}", svg);
        var half = TextStyle(svg, "Half");
        Assert.Contains("stroke:#0000FF;", half);
        Assert.Contains("stroke-opacity:0.5;", half);
        Assert.DoesNotContain("opacity", TextStyle(svg, "Solid"));
    }

    /// <summary>A one-page letter-size PDF with the given content and page resources.</summary>
    private static byte[] BuildWithResources(string content, string resources)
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
        return ms.ToArray();
    }
}
