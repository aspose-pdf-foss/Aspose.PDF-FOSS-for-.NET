using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Optimization;

namespace Aspose.Pdf;

public sealed partial class Document
{
    private const string PdfX1aVersion = "PDF/X-1a:2003";
    private const string PdfX3Version = "PDF/X-3:2003";

    /// <summary>The characterised press condition the library's own CMYK table follows: the
    /// name a PDF/X output intent states when the caller brings no profile of their own. It is
    /// a registered condition, so the intent needs no embedded profile.</summary>
    private const string RegisteredPressCondition = "CGATS TR 001";

    /// <summary>The inks a conversion for print uses: the caller's press profile when it gives
    /// one that can be followed, the library's own table otherwise.</summary>
    private static ProcessInks ProcessInksFor(PdfFormatConversionOptions options)
    {
        if (options.IccProfileFileName is { } path && File.Exists(path))
        {
            try
            {
                if (ProcessInks.FromProfile(File.ReadAllBytes(path)) is { } fromProfile) return fromProfile;
            }
            catch (IOException) { /* an unreadable profile: the library's own table stands in */ }
        }
        return ProcessInks.BuiltIn;
    }

    /// <summary>
    /// PDF/X-1a and PDF/X-3 files go to a press that prints in cyan, magenta, yellow and
    /// black: nothing in them may be stated in device RGB. Every colour and every image the
    /// document states in RGB is restated in the inks that print it, and what could not be
    /// restated is named in the conversion log.
    /// </summary>
    private void RestateColoursInProcessInks(PdfAConvertState pa)
    {
        var converter = new ProcessInkConverter(_reader, pa.inks ??= ProcessInksFor(pa.options), stream =>
        {
            var number = AllocateObjectNumber();
            AddNewObject(number, stream, registerOverlay: true);
            return new PdfIndirectRef(number, 0);
        });
        foreach (var page in Pages)
        {
            var resources = _reader.ResolveDict(page.Dict.Get("Resources"))
                            ?? _reader.ResolveDict(FindInheritedRaw(page.Dict, "Resources"));
            if (resources is not null) HardenImageSoftMasks(resources, new HashSet<PdfDictionary>());
            BakeSoftMaskedImages(page);
            converter.Page(page, resources);
        }
        if (_reader.ResolveDict(_reader.Catalog.Get("AcroForm")) is { } acroForm) converter.Form(acroForm);
        converter.Finish();
        foreach (var left in converter.Left)
            pa.options.ConversionLog.Add(new PdfAViolation
            {
                Rule = "DeviceRGB",
                Description = $"Stays in RGB, which the standard does not admit: {left}.",
                Convertable = false,
            });
    }

    /// <summary>A soft mask of only opaque and clear samples says what a stencil says, and a
    /// stencil is no transparency: each such mask on an image of these resources (and of the
    /// forms they reach) is restated as one.</summary>
    private void HardenImageSoftMasks(PdfDictionary resources, HashSet<PdfDictionary> visited)
    {
        if (!visited.Add(resources) || _reader.ResolveDict(resources.Get("XObject")) is not { } xobjects) return;
        foreach (var key in xobjects.Keys.ToList())
        {
            if (_reader.ResolveStream(xobjects.Get(key)) is not { } xobject) continue;
            if (xobject.Dict.GetName("Subtype") == "Image") ReplacePartOneSoftMask(xobject.Dict);
            else if (_reader.ResolveDict(xobject.Dict.Get("Resources")) is { } inner) HardenImageSoftMasks(inner, visited);
        }
    }

    /// <summary>What a PDF/X-1a or PDF/X-3 file says of itself beside its content: the version
    /// key and the trapping state in the information dictionary, a title, and on every page
    /// the box the finished sheet is trimmed to.</summary>
    private void WritePdfXIdentification(PdfAConvertState pa)
    {
        Info.SetCustom("GTS_PDFXVersion", pa.format == PdfFormat.PDF_X_1A ? PdfX1aVersion : PdfX3Version);
        if (Info.Trapped is not ("True" or "False")) Info.Trapped = "False";
        if (string.IsNullOrEmpty(Info.Title))
            Info.Title = string.IsNullOrEmpty(FileName) ? "Untitled" : Path.GetFileNameWithoutExtension(FileName);
        foreach (var dict in Pages.Select(page => page.Dict))
        {
            if (dict.ContainsKey("TrimBox") || dict.ContainsKey("ArtBox")) continue;
            var box = _reader.Resolve(dict.Get("CropBox") ?? FindInheritedRaw(dict, "CropBox"))
                      ?? _reader.Resolve(dict.Get("MediaBox") ?? FindInheritedRaw(dict, "MediaBox"));
            if (box is PdfArray { Count: 4 } sides) dict.Set("TrimBox", new PdfArray(sides.ToList()));
        }
    }
}
