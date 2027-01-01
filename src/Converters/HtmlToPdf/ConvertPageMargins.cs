using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
// The css @page margin rule, lifted out of ConvertFromHtml; it reads and
// writes the conversion state only. Body is verbatim.
    private static void ApplyCssPageMargins(ConvertState cv)
    {
        if (cv.cssPageRule is not { } cp) return;
        if (cp.MarginLeftPt is { } cpL) cv.marginLeft = cpL;
        if (cp.MarginRightPt is { } cpR) cv.marginRight = cpR;
        if (cp.MarginTopPt is { } cpT) cv.marginTop = cpT;
        if (cp.MarginBottomPt is { } cpB) cv.marginBottom = cpB;
        cv.cssPageFirstTopLift = cp.FirstMarginTopPt is { } cpF ? cv.marginTop - cpF : 0.0;
    }

    /// <summary>The sheet's `@page` margins once more before the pages are drawn - a document class may have seated
    /// calibrated margins of its own meanwhile - with the body's authored box inside the side margins the rule
    /// states, where the body scan set it (a browser seats the body's margin and padding inside the page box); the
    /// flow opens below the body's top inset itself.</summary>
    private static void ReassertCssPageMargins(ConvertState cv)
    {
        ApplyCssPageMargins(cv);
        if (!cv.marginsFromSheet || !AuthoredBodyBox(cv) || cv.cssPageRule is not { } cp) return;
        if (cp.MarginLeftPt is not null) cv.marginLeft += cv.bodyBox.Left;
        // (the flow spends the UA inset at the right edge itself, as under the calibrated defaults)
        if (cp.MarginRightPt is not null) cv.marginRight += cv.bodyBox.Right - UaBodyMarginPt;
    }

    /// <summary>The body tag's own style attribute, or null when the tag carries none.</summary>
    private static string? BodyTagStyleAttr(string html)
    {
        var m = SafeRegex.Match(html, @"<body\b[^>]*style\s*=\s*(['""])([^'""]*)\1", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[2].Value : null;
    }

    /// <summary>One side of the margin a body tag's style states: the side's longhand first, else its
    /// slot in the `margin` shorthand; null when the style states neither.</summary>
    private static double? BodyAttrMarginPt(string style, string side, double emPt)
    {
        var longhand = SafeRegex.Match(style, @"(?<![-\w])margin-" + side + @"\s*:\s*([^;]+)", RegexOptions.IgnoreCase);
        if (longhand.Success) return StatedMarginPt(longhand.Groups[1].Value, emPt);
        var shorthand = SafeRegex.Match(style, @"(?<![-\w])margin\s*:\s*([^;]+)", RegexOptions.IgnoreCase);
        if (!shorthand.Success) return null;
        var (t, r, b, l) = ChainPadPt(shorthand.Groups[1].Value, emPt);
        return side switch { "top" => t, "right" => r, "bottom" => b, _ => l };
    }
}
