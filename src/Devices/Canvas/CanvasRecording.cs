using System.Globalization;
using System.Text;

namespace Aspose.Pdf.Devices;

/// <summary>
/// A drawing surface that draws nothing and writes down what it is asked to draw, one call a
/// line, under the names a browser canvas gives them: a page played onto it can be read, and
/// compared, as text.
/// </summary>
public sealed class CanvasRecording : ICanvasContext
{
    private readonly StringBuilder _calls = new();

    private readonly List<byte[]> _decoded = [];

    /// <summary>How many pictures were drawn, and how many pixels they held together.</summary>
    public int Pictures { get; private set; }

    /// <summary>The pixels of all pictures drawn, counted together.</summary>
    public long PicturePixels { get; private set; }

    /// <summary>The calls so far, one a line.</summary>
    public string Calls => _calls.ToString();

    /// <summary>A number to three places; a zero is written without the sign a product may have left it.</summary>
    private static string N(double value)
    {
        var rounded = Math.Round(value, 3);
        return (rounded == 0 ? 0 : rounded).ToString("0.###", CultureInfo.InvariantCulture);
    }

    private void Line(string call) => _calls.Append(call).Append('\n');

    /// <inheritdoc />
    public void Save() => Line("save");

    /// <inheritdoc />
    public void Restore() => Line("restore");

    /// <inheritdoc />
    public void SetTransform(double a, double b, double c, double d, double e, double f)
        => Line($"setTransform {N(a)} {N(b)} {N(c)} {N(d)} {N(e)} {N(f)}");

    /// <inheritdoc />
    public void BeginPath() => Line("beginPath");

    /// <inheritdoc />
    public void MoveTo(double x, double y) => Line($"moveTo {N(x)} {N(y)}");

    /// <inheritdoc />
    public void LineTo(double x, double y) => Line($"lineTo {N(x)} {N(y)}");

    /// <inheritdoc />
    public void BezierCurveTo(double x1, double y1, double x2, double y2, double x, double y)
        => Line($"bezierCurveTo {N(x1)} {N(y1)} {N(x2)} {N(y2)} {N(x)} {N(y)}");

    /// <inheritdoc />
    public void ClosePath() => Line("closePath");

    /// <inheritdoc />
    public void Fill(bool evenOdd) => Line(evenOdd ? "fill evenodd" : "fill");

    /// <inheritdoc />
    public void Stroke() => Line("stroke");

    /// <inheritdoc />
    public void Clip(bool evenOdd) => Line(evenOdd ? "clip evenodd" : "clip");

    /// <inheritdoc />
    public void SetFillColor(byte red, byte green, byte blue, byte alpha) => Line($"fillStyle {red} {green} {blue} {alpha}");

    /// <inheritdoc />
    public void SetStrokeColor(byte red, byte green, byte blue, byte alpha) => Line($"strokeStyle {red} {green} {blue} {alpha}");

    /// <inheritdoc />
    public void SetLine(double width, int cap, int join, double miterLimit)
        => Line($"line {N(width)} {cap} {join} {N(miterLimit)}");

    /// <inheritdoc />
    public void SetLineDash(double[] pattern, double offset)
        => Line("setLineDash [" + string.Join(" ", pattern.Select(N)) + "] " + N(offset));

    /// <inheritdoc />
    public void SetBlendMode(string mode) => Line($"blend {mode}");

    /// <inheritdoc />
    public void SetImageSmoothing(bool enabled) => Line(enabled ? "imageSmoothing on" : "imageSmoothing off");

    /// <inheritdoc />
    public void DrawPixels(byte[] rgba, int width, int height)
    {
        Pictures++;
        PicturePixels += (long)width * height;
        Line($"drawPixels {width} {height}");
    }

    /// <summary>Takes the bytes of an encoded image as decoded, as a surface that decodes images
    /// itself does before a page is played onto it: <see cref="TryDrawEncodedImage"/> then draws
    /// them.</summary>
    public void HoldDecoded(byte[] encoded) => _decoded.Add(encoded ?? throw new ArgumentNullException(nameof(encoded)));

    /// <inheritdoc />
    public bool TryDrawEncodedImage(byte[] encoded, int width, int height)
    {
        if (!_decoded.Exists(held => held.AsSpan().SequenceEqual(encoded))) return false;
        Pictures++;
        PicturePixels += (long)width * height;
        Line($"drawEncodedImage {width} {height}");
        return true;
    }
}
