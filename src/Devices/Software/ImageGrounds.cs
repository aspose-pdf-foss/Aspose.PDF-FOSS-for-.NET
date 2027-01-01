using Aspose.Pdf.Content;
using Aspose.Pdf.Core;

namespace Aspose.Pdf.Devices;

public sealed partial class SoftwarePageRenderer
{
    /// <summary>What lies on the page at each sample of an image, noted as the image is first drawn.</summary>
    internal sealed class ImageGround
    {
        /// <summary>The colours at the samples' centres, red, green and blue, the first row at the top; a sample off
        /// the page has the white of the paper.</summary>
        public required byte[] Rgb { get; init; }

        /// <summary>The constant alpha the image is drawn at.</summary>
        public required double Alpha { get; init; }

        /// <summary>The colours have the image in them: it is drawn through a blend mode or a soft mask of the
        /// graphics state, so its own colours over the ground are not what the page shows.</summary>
        public required bool HasImage { get; init; }
    }

    /// <summary>The images whose ground a page render notes: the caller names them by their dictionaries, and the
    /// render sets the value of each one the page or a form of it draws.</summary>
    internal Dictionary<PdfDictionary, ImageGround?>? ImageGrounds { get; set; }

    private static void DrawImage(RenderContext ctx, PdfStream xobjStream, GraphicsState state)
    {
        if (ctx.ImageGrounds is not { } grounds || !grounds.TryGetValue(xobjStream.Dict, out var noted) || noted is not null
            || IsOcHidden(xobjStream.Dict.Get("OC"), ctx.Reader, ctx.OcgHidden))
        {
            DrawImageSamples(ctx, xobjStream, state);
            return;
        }
        var hasImage = state.BlendMode is not ("Normal" or "Compatible") || state.SoftMask is not null;
        if (hasImage) DrawImageSamples(ctx, xobjStream, state);
        grounds[xobjStream.Dict] = new ImageGround
        {
            Rgb = GroundColours(ctx, state.Ctm, (int)xobjStream.Dict.GetInt("Width"), (int)xobjStream.Dict.GetInt("Height")),
            Alpha = state.FillAlpha,
            HasImage = hasImage,
        };
        if (!hasImage) DrawImageSamples(ctx, xobjStream, state);
    }

    private static byte[] GroundColours(RenderContext ctx, double[] ctm, int width, int height)
    {
        const byte Paper = 255;
        var rgb = new byte[Math.Max(0, width) * Math.Max(0, height) * RgbSampleSize];
        for (int y = 0, to = 0; y < height; y++)
            for (var x = 0; x < width; x++, to += RgbSampleSize)
            {
                // The sample's centre in the image's unit square, through the matrix, onto the pixels.
                double u = (x + HalfPixel) / width, v = 1 - (y + HalfPixel) / height;
                var px = (int)Math.Floor((ctm[0] * u + ctm[2] * v + ctm[4] - ctx.MediaBox.LLX) * ctx.Scale);
                var py = ctx.PixelH - 1 - (int)Math.Floor((ctm[1] * u + ctm[3] * v + ctm[5] - ctx.MediaBox.LLY) * ctx.Scale);
                var onPage = px >= 0 && py >= 0 && px < ctx.PixelW && py < ctx.PixelH;
                for (var c = 0; c < RgbSampleSize; c++)
                    rgb[to + c] = onPage ? ColourSeen(ctx, (py * ctx.PixelW + px) * RgbaSampleSize, c) : Paper;
            }
        return rgb;
    }

    /// <summary>A channel of a pixel as the page shows it: a transparency group's own buffer over what the
    /// group is drawn on.</summary>
    private static byte ColourSeen(RenderContext ctx, int pixel, int channel)
    {
        const int Opaque = 255;
        int alpha = ctx.Pixels[pixel + RgbSampleSize], colour = ctx.Pixels[pixel + channel];
        if (alpha == Opaque) return (byte)colour;
        var below = ctx.GroupGround is { } ground ? ColourSeen(ground, pixel, channel) : Opaque;
        return (byte)((colour * alpha + below * (Opaque - alpha) + Opaque / 2) / Opaque);
    }

    private const int RgbSampleSize = 3;
    private const int RgbaSampleSize = 4;
}
