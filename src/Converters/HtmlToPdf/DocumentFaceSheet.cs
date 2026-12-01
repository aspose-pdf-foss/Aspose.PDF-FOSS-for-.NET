using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The page's own faces, for the conversion and its document's save to enter: each @font-face rule of its style elements whose
    /// sources hold a TrueType program the page carries - a file beside it (or under its base path) or a data: URI,
    /// a WOFF unwrapped - draws its family at its weight and slant in that program, on every flow. A face with no
    /// such source (a web address, an EOT or SVG program) stays unresolved, as before. Null when the page declares
    /// no face it carries.</summary>
    private static Text.FontRepository.DocumentFaces? ReadDocumentFaces(string html, HtmlLoadOptions? options)
    {
        if (html.IndexOf("@font-face", StringComparison.OrdinalIgnoreCase) < 0) return null;
        var faces = new List<FragmentFace>();
        foreach (var sheet in SafeRegex.Matches(html, @"<style\b[^>]*>(.*?)</style\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline).Select(m => m.Groups[1].Value))
            AddSheetFaces(sheet, faces);
        var programs = new List<(string Family, bool Bold, bool Italic, byte[] Program)>();
        foreach (var face in faces)
            if (CarriedFaceProgram(face, options) is { } program)
                programs.Add((face.Family, face.Weight >= SemiBoldWeight, face.Italic, program));
        if (programs.Count == 0) return null;
        return new Text.FontRepository.DocumentFaces(programs);
    }

    /// <summary>The weight from which a declared face is its family's bold (CSS: 600 and over draw as bold).</summary>
    private const int SemiBoldWeight = 600;

    /// <summary>The first source of a declared face the page itself carries, read as a TrueType program; null when
    /// none does.</summary>
    private static byte[]? CarriedFaceProgram(FragmentFace face, HtmlLoadOptions? options)
    {
        foreach (var source in face.Sources)
        {
            var lower = source.ToLowerInvariant();
            if (lower.StartsWith("http:") || lower.StartsWith("https:") || lower.StartsWith("//")
                || lower.Contains(".eot") || lower.Contains(".svg")) continue;
            try
            {
                var bytes = LoadConverterImage(source, options);
                if (bytes is { Length: > 4 } && bytes[0] == (byte)'w' && bytes[1] == (byte)'O' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F')
                    bytes = TryUnwrapWoff(bytes);
                if (bytes is not { Length: > 12 }) continue;
#pragma warning disable S1848 // constructed only to validate the font program - it throws on a bad one
                new Text.GlyphOutlineParser(bytes);
#pragma warning restore S1848
                return bytes;
            }
            catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or IndexOutOfRangeException or System.IO.IOException)
            {
                // an unreadable source: the next one
            }
        }
        return null;
    }
}
