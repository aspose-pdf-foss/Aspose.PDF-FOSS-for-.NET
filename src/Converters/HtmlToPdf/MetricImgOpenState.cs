using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
/// <summary>Per-call working state of the enclosing method. One instance per
/// invocation; never shared.</summary>
private sealed class MetricImgOpenState
{
    public double imgH;
    /// <summary>The width the tag's own attribute declares, in points; 0 when it declares none.</summary>
    public double imgW;
    /// <summary>The tag's own style states a length for the picture's width or height.</summary>
    public bool styleSized;
    public MetricParseState mps = default!;
    public Token tok = default!;
    public StringBuilder text = default!;
    public IReadOnlyDictionary<string, Dictionary<string, string>> css = default!;
    public bool stdSerif = false;
    public bool reportCells = false;
    public HtmlLoadOptions? loadOptions = null;
}
}
