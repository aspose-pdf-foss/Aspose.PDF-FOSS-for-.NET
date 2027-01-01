using Aspose.Pdf.Core;

namespace Aspose.Pdf.Text;

public sealed partial class TextFragmentAbsorber
{
    private const int TintSpaceParts = 4;   // family, colorant name(s), alternate space, tint transform
    private const int GrayComponents = 1;
    private const int RgbComponents = 3;
    private const int CmykComponents = 4;
    private const int MaxResourceAncestors = 6;

    /// <summary>`cs` / `CS`: the colour space the following `scn` operands are read in. Only a
    /// spot space (Separation, DeviceN) is kept - its tints say nothing by their count, they go
    /// through the space's transform to its alternate space; any other space leaves the count
    /// of the operands to tell grey, RGB and CMYK apart, as before.</summary>
    private static void SelectInkSpace(ExtractRunsState xr, bool stroking)
    {
        PdfArray? spot = null;
        if (xr.operands.Count >= 1 && xr.operands[0] is PdfName name
            && NamedColorSpace(xr, name.Value) is PdfArray space
            && space.Count >= TintSpaceParts
            && xr.reader.Resolve(space[0]) is PdfName { Value: "Separation" or "DeviceN" })
        {
            spot = space;
        }
        if (stroking) xr.strokeSpot = spot; else xr.fillSpot = spot;
    }

    // The colour space a name stands for in the resources of the page or form being read, a
    // page's taken from its ancestors where it states none (as its fonts and XObjects are).
    private static PdfObject? NamedColorSpace(ExtractRunsState xr, string name)
    {
        var current = xr.resourceDict;
        for (var depth = 0; current is not null && depth < MaxResourceAncestors; depth++)
        {
            if (xr.reader.ResolveDict(current.Get("Resources")) is { } resources
                && xr.reader.ResolveDict(resources.Get("ColorSpace")) is { } spaces)
            {
                return xr.reader.Resolve(spaces.Get(name));
            }
            current = xr.reader.ResolveDict(current.Get("Parent"));
        }
        return null;
    }

    /// <summary>The colour of tints in a spot space: through the tint transform, in the
    /// alternate space the transform answers in. Null when the space's parts cannot be read -
    /// the caller then reads the operands by their count.</summary>
    private static Color? SpotColor(ExtractRunsState xr, PdfArray spot)
    {
        var tints = new double[xr.operands.Count];
        for (var i = 0; i < tints.Length; i++)
        {
            if (xr.operands[i] is PdfName) return null;
            tints[i] = GetNum(xr.operands[i]);
        }
        if (tints.Length == 0) return null;
        var transform = Functions.PdfFunction.Parse(spot[3], xr.reader);
        var alternate = Devices.SoftwarePageRenderer.ResolveAltSpaceFamily(spot[2], xr.reader);
        if (transform is null || alternate is null) return null;
        double[]? inks;
        try { inks = transform.Evaluate(tints); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidOperationException) { return null; }
        if (inks is null) return null;
        return alternate switch
        {
            "DeviceGray" when inks.Length >= GrayComponents => GrayAsRgb(inks[0]),
            "DeviceRGB" when inks.Length >= RgbComponents => Color.FromRgb(inks[0], inks[1], inks[2]),
            "DeviceCMYK" when inks.Length >= CmykComponents => Color.FromCmyk(inks[0], inks[1], inks[2], inks[3]),
            _ => null,
        };
    }
}
