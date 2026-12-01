using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The wrapper box of a page whose body holds ONE block element - a `main`, or a `div` - that the sheet
    /// gives a stated width between auto side margins: the selector of the rule, the content width and the side
    /// paddings in points. Null for every other page.</summary>
    private static (string Selector, double WidthPt, double PadLeftPt, double PadRightPt)? CentredWrapperBox(ConvertState cv)
    {
        if (cv.centredWrapperRead) return cv.centredWrapper;
        cv.centredWrapperRead = true;
        var body = SafeRegex.Match(MarkupSansScripts(cv), @"<body\b[^>]*>([\s\S]*?)</body\s*>", RegexOptions.IgnoreCase);
        if (!body.Success) return null;
        var inner = SafeRegex.Replace(body.Groups[1].Value, @"<!--[\s\S]*?-->", "").Trim();
        var open = SafeRegex.Match(inner, @"^<(main|div)\b([^>]*)>", RegexOptions.IgnoreCase);
        if (!open.Success) return null;
        var tag = open.Groups[1].Value.ToLowerInvariant();
        // (the wrapper closes where the body's content ends, and no sibling of its kind stands after its own close)
        if (!inner.EndsWith("</" + tag + ">", StringComparison.OrdinalIgnoreCase)) return null;
        var depth = 0;
        foreach (Match t in SafeRegex.Matches(inner, @"<(/?)" + tag + @"\b[^>]*>", RegexOptions.IgnoreCase))
        {
            depth += t.Groups[1].Length > 0 ? -1 : 1;
            if (depth == 0 && t.Index + t.Length < inner.Length) return null;
        }
        var selectors = new List<string> { tag };
        if (SafeRegex.Match(open.Groups[2].Value, @"\bid\s*=\s*[""']?([\w-]+)", RegexOptions.IgnoreCase) is { Success: true } id) selectors.Add("#" + id.Groups[1].Value);
        if (SafeRegex.Match(open.Groups[2].Value, @"\bclass\s*=\s*[""']?([\w-]+)", RegexOptions.IgnoreCase) is { Success: true } cls) selectors.Add("." + cls.Groups[1].Value);
        foreach (var selector in selectors)
        {
            if (!cv.css.TryGetValue(selector, out var rule) || !rule.TryGetValue("width", out var width)
                || TryParseLength(StripImportant(width).Trim()) is not { } widthPt || widthPt <= 0) continue;
            var left = rule.TryGetValue("margin-left", out var ml) ? ml.Trim() : null;
            var right = rule.TryGetValue("margin-right", out var mr) ? mr.Trim() : null;
            if (rule.TryGetValue("margin", out var margin) && CssSideValues(StripImportant(margin).Trim()) is { } sides)
            {
                left ??= sides[3];
                right ??= sides[1];
            }
            if (!string.Equals(left, "auto", StringComparison.OrdinalIgnoreCase) || !string.Equals(right, "auto", StringComparison.OrdinalIgnoreCase)) continue;
            double padLeft = 0, padRight = 0;
            if (rule.TryGetValue("padding", out var padding) && CssSideValues(StripImportant(padding).Trim()) is { } pads)
            {
                padRight = TryParseLength(pads[1]) ?? 0;
                padLeft = TryParseLength(pads[3]) ?? 0;
            }
            if (rule.TryGetValue("padding-left", out var pl) && TryParseLength(pl.Trim()) is { } plPt) padLeft = plPt;
            if (rule.TryGetValue("padding-right", out var pr) && TryParseLength(pr.Trim()) is { } prPt) padRight = prPt;
            cv.centredWrapper = (selector, widthPt, Math.Max(0, padLeft), Math.Max(0, padRight));
            return cv.centredWrapper;
        }
        return null;
    }

    /// <summary>The flow's side margins take the wrapper box in: what the body's box leaves beside the wrapper's
    /// padded width is shared between the two sides, and each side's padding stands inside it. A wrapper wider than
    /// the body's box starts at its left edge, as a block that overflows does.</summary>
    private static void SeatCentredWrapperBox(ConvertState cv)
    {
        if (CentredWrapperBox(cv) is not { } box) return;
        // (the body's box ends the flow's text inset short of the right margin on the default sheet: the wrapper is
        //  centred in that box, and the right margin holds the inset from here on - Chrome: a 400 px wrapper on the
        //  default sheet stands 147.75 .. 447.75)
        var bodyInset = UaFlowTextInsetPt(cv);
        cv.profile.wrapperBoxDoc = true;
        var free = cv.pageWidth - cv.marginLeft - cv.marginRight - bodyInset - box.WidthPt - box.PadLeftPt - box.PadRightPt;
        var side = Math.Max(0, free / 2);
        cv.marginLeft += side + box.PadLeftPt;
        cv.marginRight += bodyInset + (free >= 0 ? side : free) + box.PadRightPt;
    }
}
