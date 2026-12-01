using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Devices;

public sealed partial class SvgDevice
{
    private const double LumaRed = 0.3, LumaGreen = 0.59, LumaBlue = 0.11;

    // The page's soft masks, one SVG mask per mask group and the space it was set in: a document sets the same
    // graphics state many times.
    private readonly Dictionary<(PdfStream Group, string Space), string> _masks = new();

    /// <summary>
    /// The soft mask a graphics state sets (PDF 32000-1 §11.6.5.2): /None ends the one in force; a luminosity mask
    /// is its group drawn - in the coordinate space in force when the state is set, over its backdrop colour - as an
    /// SVG mask, which reads the drawing's luminance as the opacity of everything painted under it. An alpha mask is
    /// not drawn: what it covers is painted unmasked, as before. Without this the group was never read, and an
    /// element shaped by it painted its whole extent.
    /// </summary>
    private void ApplySoftMask(SvgRenderState sv, PdfDictionary extGState, PdfDictionary? resources, PdfReader reader,
        int depth, ISet<string> usedBlendModes)
    {
        var smask = reader.Resolve(extGState.Get("SMask"));
        if (smask is PdfName)
        {
            sv.gs.MaskId = null;
            return;
        }
        if (smask is not PdfDictionary mask) return;
        var group = reader.ResolveStream(mask.Get("G"));
        if (group is null || mask.GetName("S") != "Luminosity" || depth >= MaxXObjectDepth)
        {
            sv.gs.MaskId = null;
            return;
        }
        var space = string.Join(",", sv.gs.Ctm.Select(F));
        if (_masks.TryGetValue((group, space), out var known))
        {
            sv.gs.MaskId = known;
            return;
        }
        var id = $"sm{_masks.Count + 1}";
        _masks[(group, space)] = id;
        var content = new StringBuilder();
        var maskGs = new GState { Ctm = (double[])sv.gs.Ctm.Clone(), PatternBase = (double[])sv.gs.Ctm.Clone() };
        RenderForm(group, resources, reader, content, depth + 1, maskGs, usedBlendModes, null);
        _gradientDefs.Append($"<mask id=\"{id}\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"{F(_pageWidth)}\" " +
            $"height=\"{F(_pageHeight)}\" color-interpolation=\"sRGB\">");
        if (BackdropGrey(reader.Resolve(mask.Get("BC")) as PdfArray) is { } backdrop and > 0)
        {
            var level = ColorByte.Of(backdrop);
            _gradientDefs.Append($"<path d=\"M0 0 L{F(_pageWidth)} 0 L{F(_pageWidth)} {F(_pageHeight)} L0 {F(_pageHeight)} Z\" " +
                $"fill=\"#{level:X2}{level:X2}{level:X2}\" />");
        }
        _gradientDefs.Append(content).AppendLine("</mask>");
        sv.gs.MaskId = id;
    }

    /// <summary>Whether a form XObject is a transparency group (its /Group dictionary of subtype Transparency).</summary>
    private static bool IsTransparencyGroup(PdfStream form, PdfReader reader) =>
        reader.ResolveDict(form.Dict.Get("Group")) is { } group && group.GetName("S") == "Transparency";

    /// <summary>The luminance of a mask's backdrop colour (/BC, in its group's colour space: grey, RGB or CMYK); null
    /// when it names none, which is black.</summary>
    private static double? BackdropGrey(PdfArray? bc)
    {
        if (bc is null) return null;
        var c = bc.Select(Num).ToArray();
        return c.Length switch
        {
            1 => c[0],
            3 => LumaRed * c[0] + LumaGreen * c[1] + LumaBlue * c[2],
            4 => LumaRed * (1 - c[0]) * (1 - c[3]) + LumaGreen * (1 - c[1]) * (1 - c[3]) + LumaBlue * (1 - c[2]) * (1 - c[3]),
            _ => null,
        };
    }
}
