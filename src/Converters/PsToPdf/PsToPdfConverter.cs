using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

using Aspose.Pdf.Converters.PsToPdf;

/// <summary>
/// Converts PostScript and Encapsulated PostScript to PDF by interpreting the
/// program and recording what it paints.
///
/// Supported: the interpreter core — scanner, operand/dictionary/execution stacks,
/// procedures, control flow, save and restore, resources, and reading data out of the
/// program's own source — together with coordinate transformations, path construction
/// including arcs and Beziers, clipping, filling and stroking, user paths, forms, the
/// colour operators (all converted to RGB the way the reference converter writes
/// them), the line-style parameters, sampled images and stencils in every operator
/// spelling, and text: the standard fourteen faces referenced by name, any other face
/// outlined into a Type 3 font from its own program, fonts whose glyphs the program
/// draws itself, and character paths. The page is the default size unless the job says otherwise: by the
/// medium its header comments declare, by a bounding box there that the default sheet cannot hold, or -
/// over both - by <c>setpagedevice</c>.
///
/// Also supported: tiling patterns, coloured and uncoloured; composite fonts under
/// both the escape rule and the two-byte rule; and the outline of a stroke, which a
/// program fills, clips to, or strokes again.
///
/// The raster-device controls — halftones, screens, transfer functions, undercolour
/// removal — are accepted and ignored, as they are by the reference converter.
/// </summary>
internal static class PsToPdfConverter
{
    /// <summary>Convert a PostScript file.</summary>
    public static Document Convert(string path, PsLoadOptions? options = null) =>
        Convert(File.ReadAllBytes(path), options);

    /// <summary>Convert PostScript source bytes.</summary>
    public static Document Convert(byte[] source, PsLoadOptions? options = null)
    {
        source = EncapsulatedSection(source ?? new byte[0]);
        var graphics = new PsGraphics();
        ApplyEncapsulatedExtent(graphics, source);
        ApplyDeclaredSheet(graphics, source);
        // A spool file may hold several print jobs, each opened by the printer's exit escape and a PJL header: each
        // runs as a job of its own - a fresh interpreter on the same run of pages - so a fault in one ends that job,
        // not the ones after it.
        foreach (var job in PostScriptJobs(source))
        {
            var interpreter = new PsInterpreter(graphics)
            {
                Fonts = new PsFontLibrary(options?.FontsFolders ?? new string[0]),
            };
            RunGuarded(interpreter, job);
        }
        return BuildDocument(graphics);
    }

    /// <summary>The Universal Exit Language escape a printer job opens (and closes) with: ESC %-12345X.</summary>
    private static readonly byte[] UniversalExit = { 0x1B, (byte)'%', (byte)'-', (byte)'1', (byte)'2', (byte)'3', (byte)'4', (byte)'5', (byte)'X' };

    /// <summary>The PostScript of each job in <paramref name="source"/>: the parts between exit escapes, each without
    /// its PJL command lines (<c>@PJL ...</c>, up to the one that enters PostScript). A source with no escape is one
    /// job, whole.</summary>
    private static IEnumerable<byte[]> PostScriptJobs(byte[] source)
    {
        var cuts = new List<int>();
        for (var k = source.AsSpan().IndexOf(UniversalExit); k >= 0;)
        {
            cuts.Add(k);
            var next = source.AsSpan(k + UniversalExit.Length).IndexOf(UniversalExit);
            k = next < 0 ? -1 : k + UniversalExit.Length + next;
        }
        if (cuts.Count == 0)
        {
            yield return source;
            yield break;
        }
        var start = 0;
        foreach (var cut in cuts.Append(source.Length))
        {
            var job = SkipPjl(source.AsSpan(start, cut - start));
            if (job.Any(c => !IsLineSpace(c))) yield return job;
            start = Math.Min(source.Length, cut + UniversalExit.Length);
        }
    }

    private static bool IsLineSpace(byte c) => c is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';

    /// <summary>A job's text without its leading PJL lines.</summary>
    private static byte[] SkipPjl(ReadOnlySpan<byte> part)
    {
        var at = 0;
        while (at < part.Length)
        {
            var line = part[at..];
            var end = line.IndexOfAny((byte)'\r', (byte)'\n');
            var text = end < 0 ? line : line[..end];
            var lead = 0;
            while (lead < text.Length && text[lead] is (byte)' ' or (byte)'\t') lead++;
            if (!text[lead..].StartsWith("@PJL"u8)) break;
            at += end < 0 ? line.Length : end + 1;
            while (at < part.Length && part[at] is (byte)'\r' or (byte)'\n') at++;
        }
        return part[at..].ToArray();
    }

    /// <summary>Convert to the PDF bytes the document loader wants.</summary>
    public static byte[] ConvertToBytes(byte[] source, PsLoadOptions? options = null)
    {
        using var buffer = new MemoryStream();
        Convert(source, options).Save(buffer);
        return buffer.ToArray();
    }

    /// <summary>Convert a file to PDF bytes.</summary>
    public static byte[] ConvertToBytes(string path, PsLoadOptions? options = null) =>
        ConvertToBytes(File.ReadAllBytes(path), options);

    /// <summary>Run the program, letting nothing it does abort the conversion: a
    /// source that faults must still yield the marks it made beforehand.</summary>
    private static void RunGuarded(PsInterpreter interpreter, byte[] source)
    {
        try
        {
            interpreter.Run(source);
        }
        catch (PsErrorException e)
        {
            interpreter.RecordError(e.ErrorName);
        }
        catch (PsStopException)
        {
            // stop outside any stopped context ends the job - the pages so far stand
        }
        catch (PsQuitException)
        {
            // quit ends the job - the pages so far stand
        }
        catch (PsExitException)
        {
            // exit outside any loop ends the job - the pages so far stand
        }
    }

    /// <summary>An artwork's declared extent, and the header that makes it binding.
    /// A file only DECLARES itself encapsulated on its first line; a bounding-box
    /// comment anywhere else is prose. One corpus sample discusses encapsulation and
    /// writes such a comment without the header, and honouring it there moves every
    /// mark on the page.</summary>
    private static readonly Regex EncapsulatedHeader = new(
        @"\A%!PS-Adobe-[\d.]+\s+EPSF-", RegexOptions.None, RegexLimits.Timeout);

    private static readonly Regex BoundingBoxComment = new(
        @"^%%BoundingBox:\s*(-?[\d.]+)\s+(-?[\d.]+)\s+(-?[\d.]+)\s+(-?[\d.]+)",
        RegexOptions.Multiline, RegexLimits.Timeout);

    /// <summary>How much of the source is scanned for the header and its box. Both
    /// belong at the very top, so a deeper scan would only find quoted artwork.</summary>
    private const int HeaderScanBytes = 8192;

    /// <summary>The first four bytes of an EPS file written with a binary preview header:
    /// the PostScript section's offset and length follow as little-endian 32-bit integers.</summary>
    private static readonly byte[] BinaryPreviewMagic = { 0xC5, 0xD0, 0xD3, 0xC6 };

    /// <summary>The length of the binary preview header: the magic and seven integer fields.</summary>
    private const int BinaryPreviewHeaderLength = 32;

    /// <summary>The PostScript section of an EPS file wrapped in a binary preview header,
    /// whose preview (a TIFF or metafile) would otherwise be read as the program and draw
    /// nothing; any other source is returned as it is.</summary>
    private static byte[] EncapsulatedSection(byte[] source)
    {
        if (source.Length < BinaryPreviewHeaderLength) return source;
        for (var i = 0; i < BinaryPreviewMagic.Length; i++)
            if (source[i] != BinaryPreviewMagic[i]) return source;
        var offset = LittleEndianInt32(source, 4);
        var length = LittleEndianInt32(source, 8);
        if (offset < BinaryPreviewHeaderLength || length <= 0 || offset + length > source.Length) return source;
        var section = new byte[(int)length];
        Array.Copy(source, (int)offset, section, 0, (int)length);
        return section;
    }

    private static long LittleEndianInt32(byte[] bytes, int at) =>
        bytes[at] | ((long)bytes[at + 1] << 8) | ((long)bytes[at + 2] << 16) | ((long)bytes[at + 3] << 24);

    /// <summary>Size the page to an encapsulated artwork's own extent, and put its
    /// origin at the page's, so the marks land where the artwork expects them.</summary>
    private static void ApplyEncapsulatedExtent(PsGraphics graphics, byte[] source)
    {
        var header = Compat.Latin1.GetString(source, 0, Math.Min(source.Length, HeaderScanBytes));
        if (!SafeRegex.IsMatch(EncapsulatedHeader, header)) return;
        var match = SafeRegex.Match(BoundingBoxComment, header);
        if (!match.Success) return;
        if (!Number(match, 1, out var loX) || !Number(match, 2, out var loY) ||
            !Number(match, 3, out var hiX) || !Number(match, 4, out var hiY))
            return;
        if (hiX - loX <= 0 || hiY - loY <= 0) return;
        graphics.ResizePage(hiX - loX, hiY - loY);
        graphics.State.Ctm = PsMatrix.Translation(-loX, -loY);
    }

    /// <summary>The medium a conforming job declares for its pages: <c>%%DocumentMedia: name width height ...</c>,
    /// the first when it lists several.</summary>
    private static readonly Regex DocumentMediaComment = new(
        @"^%%DocumentMedia:[ \t]*\S+[ \t]+([\d.]+)[ \t]+([\d.]+)", RegexOptions.Multiline, RegexLimits.Timeout);

    /// <summary>The bounding box in fractions of a point, which a job may give beside the whole-number one or alone.</summary>
    private static readonly Regex HiResBoundingBoxComment = new(
        @"^%%HiResBoundingBox:\s*(-?[\d.]+)\s+(-?[\d.]+)\s+(-?[\d.]+)\s+(-?[\d.]+)",
        RegexOptions.Multiline, RegexLimits.Timeout);

    /// <summary>How far a whole-number bounding box may reach past the default sheet and still be that sheet's:
    /// the box is rounded outward, so an A4 job states 596 for 595.28.</summary>
    private const double SheetSlack = 1;

    /// <summary>The largest sheet side a header comment is believed for, in points: 200 inches, the limit of a
    /// page a reader lays out.</summary>
    private const double LargestSheetSide = 14400;

    /// <summary>Size the page of a job that is no encapsulated artwork from its own header: to the medium it
    /// declares, or - declaring none - to its bounding box when the default sheet would cut its marks off. A job
    /// whose marks the default sheet holds keeps that sheet, and <c>setpagedevice</c> still overrides either.</summary>
    private static void ApplyDeclaredSheet(PsGraphics graphics, byte[] source)
    {
        var header = Compat.Latin1.GetString(source, 0, Math.Min(source.Length, HeaderScanBytes));
        if (SafeRegex.IsMatch(EncapsulatedHeader, header)) return;
        var media = SafeRegex.Match(DocumentMediaComment, header);
        if (media.Success && Number(media, 1, out var width) && Number(media, 2, out var height)
            && IsSheetSide(width) && IsSheetSide(height))
        {
            graphics.ResizePage(width, height);
            return;
        }

        var box = SafeRegex.Match(HiResBoundingBoxComment, header);
        if (!box.Success) box = SafeRegex.Match(BoundingBoxComment, header);
        if (!box.Success || !Number(box, 1, out var loX) || !Number(box, 2, out var loY)
            || !Number(box, 3, out var hiX) || !Number(box, 4, out var hiY))
            return;
        if (hiX <= PsGraphics.DefaultPageWidth + SheetSlack && hiY <= PsGraphics.DefaultPageHeight + SheetSlack) return;
        // The job addresses its sheet from the origin: the sheet reaches as far as the marks do, and a box
        // that starts below or left of the origin moves the origin in.
        var left = Math.Min(loX, 0);
        var bottom = Math.Min(loY, 0);
        if (!IsSheetSide(hiX - left) || !IsSheetSide(hiY - bottom)) return;
        graphics.ResizePage(hiX - left, hiY - bottom);
        if (left < 0 || bottom < 0) graphics.State.Ctm = PsMatrix.Translation(-left, -bottom);
    }

    private static bool IsSheetSide(double points) => points > 0 && points <= LargestSheetSide;

    private static bool Number(Match match, int group, out double value) =>
        double.TryParse(match.Groups[group].Value, NumberStyles.Float,
            CultureInfo.InvariantCulture, out value);

    /// <summary>Assemble the pages the interpreter produced.</summary>
    private static Document BuildDocument(PsGraphics graphics)
    {
        var doc = Document.Create();
        foreach (var writer in graphics.FinishedPages())
        {
            var page = doc.Pages.Add(writer.Width, writer.Height);
            writer.ApplyResources(page);
            page.SetContentStream(Compat.Latin1.GetBytes(writer.Content));
        }

        return doc;
    }
}
