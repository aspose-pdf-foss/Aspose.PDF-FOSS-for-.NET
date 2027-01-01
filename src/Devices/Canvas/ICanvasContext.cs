namespace Aspose.Pdf.Devices;

/// <summary>
/// A drawing surface a page can be played onto: the part of a browser canvas's two-dimensional
/// context a page needs, under the names it has there. A caller that owns such a surface - a
/// canvas in a browser, a recorder, a vector writer - implements this, and
/// <see cref="SoftwarePageRenderer.RenderPage(Page, ICanvasContext, int)"/> draws the page with it:
/// the surface fills, strokes and clips the paths itself, with its own anti-aliasing, so the
/// picture is the surface's and not, pixel for pixel, the one the library rasterises.
/// </summary>
/// <remarks>
/// Coordinates are pixels of the surface, x to the right and y down, unless a transform is set.
/// A path is built from the points as they are handed over; a transform set afterwards shapes
/// the pen of <see cref="Stroke"/> and the placing of <see cref="DrawPixels"/> only.
/// </remarks>
public interface ICanvasContext
{
    /// <summary>Keeps the clip, the transform and the styles, to be brought back by <see cref="Restore"/>.</summary>
    void Save();

    /// <summary>Brings back what the matching <see cref="Save"/> kept.</summary>
    void Restore();

    /// <summary>Sets the transform [a b c d e f]: x' = a x + c y + e, y' = b x + d y + f.</summary>
    void SetTransform(double a, double b, double c, double d, double e, double f);

    /// <summary>Starts a new path.</summary>
    void BeginPath();

    /// <summary>Starts a figure of the path at a point.</summary>
    void MoveTo(double x, double y);

    /// <summary>Adds a straight line to a point.</summary>
    void LineTo(double x, double y);

    /// <summary>Adds a cubic curve by its two control points and its end.</summary>
    void BezierCurveTo(double x1, double y1, double x2, double y2, double x, double y);

    /// <summary>Closes the figure with a line to its start.</summary>
    void ClosePath();

    /// <summary>Fills the path in the fill colour, by the even-odd rule or the non-zero one.</summary>
    void Fill(bool evenOdd);

    /// <summary>Strokes the path in the stroke colour with the pen that is set.</summary>
    void Stroke();

    /// <summary>Narrows the clip to the path, by the even-odd rule or the non-zero one.</summary>
    void Clip(bool evenOdd);

    /// <summary>Sets the colour fills are drawn in: red, green, blue and opacity, 0 to 255 each.</summary>
    void SetFillColor(byte red, byte green, byte blue, byte alpha);

    /// <summary>Sets the colour strokes are drawn in: red, green, blue and opacity, 0 to 255 each.</summary>
    void SetStrokeColor(byte red, byte green, byte blue, byte alpha);

    /// <summary>Sets the pen: its width, its cap (0 butt, 1 round, 2 square), its join (0 miter,
    /// 1 round, 2 bevel) and the miter limit.</summary>
    void SetLine(double width, int cap, int join, double miterLimit);

    /// <summary>Sets the dashes of the pen - lengths on and off in turn, none for a solid line -
    /// and how far into them a line starts.</summary>
    void SetLineDash(double[] pattern, double offset);

    /// <summary>
    /// Sets how what is drawn next mixes with what is under it, by the canvas's name for it:
    /// source-over to lay it over, else one of the blend modes multiply, screen, overlay, darken,
    /// lighten, color-dodge, color-burn, hard-light, soft-light, difference, exclusion, hue,
    /// saturation, color and luminosity.
    /// </summary>
    void SetBlendMode(string mode);

    /// <summary>Sets whether a picture drawn larger or smaller than its pixels is smoothed, or
    /// each of its pixels drawn as a block of one colour.</summary>
    void SetImageSmoothing(bool enabled);

    /// <summary>
    /// Draws a picture: rows of red, green, blue and opacity bytes, top row first, opacity not
    /// multiplied in. The picture's pixel (0, 0) corner lands at the origin of the transform that
    /// is set and each pixel is one unit of it; the clip applies.
    /// </summary>
    void DrawPixels(byte[] rgba, int width, int height);

    /// <summary>
    /// Draws a picture the surface decoded itself before the page was played onto it, from the
    /// bytes of an encoded image - one of the JPEGs
    /// <see cref="SoftwarePageRenderer.PlainJpegImages(Page)"/> lists - placed as
    /// <see cref="DrawPixels"/> places a picture of <paramref name="width"/> by
    /// <paramref name="height"/> pixels. Returns false, drawing nothing, where the surface
    /// holds no picture of these bytes; the library then decodes the image itself.
    /// </summary>
    bool TryDrawEncodedImage(byte[] encoded, int width, int height);
}
