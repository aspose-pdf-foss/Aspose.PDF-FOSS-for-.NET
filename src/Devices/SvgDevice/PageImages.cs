using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Devices;

public sealed partial class SvgDevice
{
    private const double PlacementTolerance = 0.01;     // points: two edges this close are one edge
    private const double ScaleTolerance = 0.01;         // relative: strips of one picture share its pixel size
    private const int PngRgb = 2;
    private const int PngRgba = 6;
    private const int GrayChannels = 1;
    private const int RgbChannels = 3;
    private const int RgbaChannels = 4;
    private const int EightBits = 8;

    /// <summary>One picture drawn on the page: where its markup lies in the page body, and what
    /// it takes to draw it again from a shared definition or to join it to the strip below it.</summary>
    private sealed class ImageDraw
    {
        public PdfStream Source = null!;
        public int Start;
        public int Length;
        public string Href = "";
        public string Clip = "";
        public string Opacity = "";
        public bool Box;                    // placed by x, y, width, height; else by Transform
        public double X, Y, W, H;
        public string Transform = "";
        public int PixelWidth, PixelHeight;
        public byte[]? Png;                 // kept while the next picture may be the strip that continues it
        public bool JoinsPrevious;
        public bool Folded;
    }

    // The pictures drawn straight into the page body, in drawing order; the definitions of
    // those drawn more than once.
    private readonly List<ImageDraw> _imageDraws = new();
    private readonly StringBuilder _imageDefs = new();
    private StringBuilder? _pageBody;
    private int _sharedImages;

    private void BeginPageImages(StringBuilder body)
    {
        _imageDraws.Clear();
        _imageDefs.Clear();
        _sharedImages = 0;
        _pageBody = body;
    }

    /// <summary>Note a picture just written to the page body. A picture that starts where the one
    /// before it ends - same left edge, width and pixel size, nothing drawn between - is the next
    /// strip of one picture a producer cut in bands.</summary>
    private void NoteImageDraw(StringBuilder sb, ImageDraw draw, byte[]? png)
    {
        if (!ReferenceEquals(sb, _pageBody)) return;
        draw.Length = sb.Length - draw.Start;
        var previous = _imageDraws.Count > 0 ? _imageDraws[_imageDraws.Count - 1] : null;
        draw.JoinsPrevious = previous is not null && ContinuesAsStrip(previous, draw);
        if (previous is { JoinsPrevious: false } && !draw.JoinsPrevious) previous.Png = null;
        draw.Png = draw.Box ? png : null;
        _imageDraws.Add(draw);
    }

    private static bool ContinuesAsStrip(ImageDraw above, ImageDraw below)
    {
        if (above.Png is null || !above.Box || !below.Box) return false;
        if (above.Start + above.Length != below.Start) return false;
        if (above.Clip != below.Clip || above.Opacity != below.Opacity) return false;
        if (above.PixelWidth != below.PixelWidth || above.PixelWidth <= 0 || above.PixelHeight <= 0 || below.PixelHeight <= 0) return false;
        if (Math.Abs(above.X - below.X) > PlacementTolerance || Math.Abs(above.W - below.W) > PlacementTolerance) return false;
        var meets = Math.Abs(above.Y + above.H - below.Y) <= PlacementTolerance
            || Math.Abs(below.Y + below.H - above.Y) <= PlacementTolerance;
        var rowAbove = above.H / above.PixelHeight;
        var rowBelow = below.H / below.PixelHeight;
        return meets && Math.Abs(rowAbove - rowBelow) <= ScaleTolerance * rowAbove;
    }

    /// <summary>Close the page's pictures: strips of one picture become one image - two images
    /// that meet on a fraction of a device pixel show the page through the seam, a light line
    /// across the picture - and a picture drawn more than once is embedded once and referenced,
    /// where each drawing carried its own copy of the data.</summary>
    private void FoldPageImages(StringBuilder body)
    {
        var edits = new List<(int Start, int Length, string Text)>();
        for (var i = 0; i < _imageDraws.Count; i++)
        {
            var last = i;
            while (last + 1 < _imageDraws.Count && _imageDraws[last + 1].JoinsPrevious) last++;
            if (last == i) continue;
            if (JoinStrips(_imageDraws.GetRange(i, last - i + 1)) is { } joined)
            {
                var first = _imageDraws[i];
                var end = _imageDraws[last];
                edits.Add((first.Start, end.Start + end.Length - first.Start, joined));
                for (var k = i; k <= last; k++) _imageDraws[k].Folded = true;
            }
            i = last;
        }

        var bySource = new Dictionary<PdfStream, List<ImageDraw>>(ReferenceEqualityComparer.Instance);
        foreach (var draw in _imageDraws)
        {
            if (draw.Folded) continue;
            if (!bySource.TryGetValue(draw.Source, out var draws)) bySource[draw.Source] = draws = new List<ImageDraw>();
            draws.Add(draw);
        }
        foreach (var draws in bySource.Values)
        {
            if (draws.Count < 2 || draws.Exists(d => d.Href != draws[0].Href)) continue;
            var id = $"image{++_sharedImages}";
            _imageDefs.AppendLine($"<image id=\"{id}\" x=\"0\" y=\"0\" width=\"1\" height=\"1\" " +
                $"preserveAspectRatio=\"none\" xlink:href=\"{draws[0].Href}\" />");
            foreach (var draw in draws) edits.Add((draw.Start, draw.Length, SharedImageMarkup(draw, id)));
        }

        edits.Sort((a, b) => b.Start.CompareTo(a.Start));
        foreach (var (start, length, text) in edits)
            body.Remove(start, length).Insert(start, text);
        _imageDraws.Clear();
    }

    // A drawing of a shared picture: the definition is the unit square, its first row on top;
    // the clip is in page space and so sits on a group round the transformed reference.
    private static string SharedImageMarkup(ImageDraw draw, string id)
    {
        var transform = draw.Box
            ? $"matrix({F(draw.W)} 0 0 {F(draw.H)} {F(draw.X)} {F(draw.Y)})"
            : $"{draw.Transform} translate(0,-1)";
        var sb = new StringBuilder();
        if (draw.Clip.Length > 0) sb.AppendLine($"<g{draw.Clip}>");
        sb.AppendLine($"<use xlink:href=\"#{id}\" transform=\"{transform}\"{draw.Opacity} />");
        if (draw.Clip.Length > 0) sb.AppendLine("</g>");
        return sb.ToString();
    }

    // The strips as one image element, top strip first; null when a strip's pixels cannot be read
    // (the strips then stay as they were drawn).
    private string? JoinStrips(List<ImageDraw> strips)
    {
        strips.Sort((a, b) => a.Y.CompareTo(b.Y));
        var width = strips[0].PixelWidth;
        var rows = new List<(byte[] Pixels, int Height, bool Alpha)>();
        var alpha = false;
        var height = 0;
        foreach (var strip in strips)
        {
            if (strip.Png is null) return null;
            byte[] pixels; int w, h; bool hasAlpha;
            try { (pixels, w, h, hasAlpha) = Aspose.Pdf.Facades.PdfFileMend.DecodePng(strip.Png); }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException) { return null; }
            if (w != width || h <= 0 || pixels.Length < w * h * (hasAlpha ? RgbaChannels : RgbChannels)) return null;
            rows.Add((pixels, h, hasAlpha));
            alpha |= hasAlpha;
            height += h;
        }

        var channels = alpha ? RgbaChannels : RgbChannels;
        var joined = new byte[width * height * channels];
        var at = 0;
        foreach (var (pixels, h, hasAlpha) in rows)
        {
            if (hasAlpha == alpha)
            {
                Buffer.BlockCopy(pixels, 0, joined, at, width * h * channels);
                at += width * h * channels;
                continue;
            }
            for (var p = 0; p < width * h; p++)
            {
                joined[at++] = pixels[p * RgbChannels];
                joined[at++] = pixels[p * RgbChannels + 1];
                joined[at++] = pixels[p * RgbChannels + 2];
                joined[at++] = byte.MaxValue;
            }
        }

        var png = IO.PngEncoder.Encode(joined, width, height, alpha ? PngRgba : PngRgb, EightBits);
        if (SaveOptions is not null && Compat.IsWindowsVersionAtLeast(6, 1))
        {
            try { png = GdiReencodePng(png); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException) { /* keep the managed-encoder PNG */ }
        }
        var top = strips[0];
        var bottom = strips[strips.Count - 1];
        var markup = new StringBuilder();
        markup.AppendLine($"<image{top.Clip} x=\"{F(top.X)}\" y=\"{F(top.Y)}\" width=\"{F(top.W)}\" " +
            $"height=\"{F(bottom.Y + bottom.H - top.Y)}\" preserveAspectRatio=\"none\"{top.Opacity} " +
            $"xlink:href=\"data:image/png;base64,{Convert.ToBase64String(png)}\" />");
        return markup.ToString();
    }

    /// <summary>The image's own JPEG bytes when a viewer of the SVG shows them as the page does:
    /// a baseline grey or RGB JPEG with no mask, no colour key and no inverted /Decode. A CMYK
    /// or spot JPEG, and one a mask makes translucent, go out as the PNG the page's colours give.</summary>
    private static byte[]? OwnJpeg(PdfStream xobj, PdfReader reader)
    {
        var dict = xobj.Dict;
        if (dict.ContainsKey("SMask") || dict.ContainsKey("Mask") || dict.ContainsKey("Decode")) return null;
        var filter = reader.Resolve(dict.Get("Filter"));
        if (filter is PdfArray { Count: 1 } filters) filter = reader.Resolve(filters[0]);
        if (filter is not PdfName { Value: "DCTDecode" }) return null;
        var space = reader.Resolve(dict.Get("ColorSpace"));
        var family = space switch
        {
            PdfName name => name.Value,
            PdfArray { Count: > 1 } icc when reader.Resolve(icc[0]) is PdfName { Value: "ICCBased" }
                && reader.ResolveStream(icc[1]) is { } profile => profile.Dict.GetInt("N") switch
                {
                    GrayChannels => "DeviceGray",
                    RgbChannels => "DeviceRGB",
                    _ => "",
                },
            _ => "",
        };
        if (family is not ("DeviceRGB" or "DeviceGray")) return null;
        var jpeg = new ImageXObject("", xobj, reader).GetJpegBytes();
        if (jpeg is null || ImageXObject.TryParseJpegSize(jpeg) is not (_, _, var components)) return null;
        return components == (family == "DeviceGray" ? GrayChannels : RgbChannels) ? jpeg : null;
    }
}
