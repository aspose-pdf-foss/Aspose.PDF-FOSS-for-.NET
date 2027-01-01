using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

// A span the sheet floats left at the start of a cell (`span[number-prefix] { float: left }` round a currency sign):
// its text stands at the cell's left content edge, and the rest of the line is set by the cell's alignment in the
// width the float leaves.
internal static partial class HtmlToPdfConverter
{
    /// <summary>A span opens: one the sheet floats left ahead of the cell's own ink starts the cell's leading float,
    /// and a span inside an open one is counted to its close.</summary>
    private static void OpenLeadFloatSpan(MetricTableState mt, Token tok)
    {
        if (tok.IsSelfClosing) return;
        if (mt.leadFloatDepth > 0) { mt.leadFloatDepth++; return; }
        if (mt.mps.cell is not { LeadFloat: null, InkOutsideFloat: false } cell || !SheetFloatsSpanLeft(mt, tok)) return;
        cell.LeadFloat = "";
        mt.leadFloatDepth = 1;
    }

    /// <summary>Whether a rule of the sheet reached by one of the span's classes floats it left.</summary>
    private static bool SheetFloatsSpanLeft(MetricTableState mt, Token tok)
    {
        if (tok.Attributes is not { } attrs || !attrs.TryGetValue("class", out var classes) || classes is null) return false;
        foreach (var name in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            foreach (var key in new[] { "." + name, "span." + name })
                if (mt.css.TryGetValue(key, out var rule) && rule.TryGetValue("float", out var side)
                    && StripImportant(side).Trim().Equals("left", StringComparison.OrdinalIgnoreCase))
                    return true;
        return false;
    }

    /// <summary>Whether a hidden element opening in a cell is a span hidden in place - by `visibility`, not taken
    /// out by `display` or floated - so its text still holds its width on the cell's line.</summary>
    private static bool HiddenSpanKeepsItsSpace(MetricTableState mt, Token tok, string tag)
    {
        if (tag != "span" || mt.mps.cell is null || SheetFloatsSpanLeft(mt, tok)) return false;
        if (tok.Attributes is { } attrs && attrs.TryGetValue("style", out var style) && style is not null
            && SafeRegex.IsMatch(style, @"(?<![-\w])(?:display\s*:\s*none|float\s*:)", RegexOptions.IgnoreCase)) return false;
        return mt.css is not { Count: > 0 } || SheetVisibilityValue("display", tag, tok.Attributes, mt.css) is not { } display
            || !HidesBy("display", display);
    }

    /// <summary>A span of text alone that `visibility` hides and `display` leaves in its line: the parsers skip its
    /// text themselves, and a grid cell still needs the width it holds.</summary>
    private static bool HiddenInPlaceTextSpan(string html, Match open, int end, IReadOnlyDictionary<string, Dictionary<string, string>> css)
    {
        if (!open.Groups[1].Value.Equals("span", StringComparison.OrdinalIgnoreCase)) return false;
        var bodyStart = open.Index + open.Length;
        var closeStart = html.LastIndexOf('<', end - 1);
        if (closeStart < bodyStart || html.IndexOf('<', bodyStart, closeStart - bodyStart) >= 0) return false;
        var attrs = ParseAttributes(open.Groups[2].Value);
        if (attrs is not null && attrs.TryGetValue("style", out var style) && style is not null
            && SafeRegex.IsMatch(style, @"(?<![-\w])display\s*:\s*none", RegexOptions.IgnoreCase)) return false;
        return SheetVisibilityValue("display", "span", attrs, css) is not { } display || !HidesBy("display", display);
    }

    /// <summary>The width the text hidden in place after the cell's last ink holds on its line.</summary>
    private static double TrailHiddenWidth(MetricRowsState mr)
        => mr.mc.TrailHidden?.Trim() is { Length: > 0 } hidden ? MeasureFaceText(mr.mFace, hidden, mr.cellFs) : 0;

    /// <summary>The first line of a right-aligned or centred cell that opens with a float: the float's text is drawn
    /// at the cell's left content edge and taken off the line; returns the width it holds, 0 when there is none.</summary>
    private static double EmitLeadFloat(MetricRowsState mr, Page page, double baseline, ref string line)
    {
        if (mr.mc.LeadFloat?.Trim() is not { Length: > 0 } lead || mr.mc.Runs is not null
            || mr.mc.Align is not (HorizontalAlignment.Right or HorizontalAlignment.Center)
            || !line.StartsWith(lead, StringComparison.Ordinal)) return 0;
        var width = MeasureFaceText(mr.mFace, lead, mr.cellFs);
        var x = mr.colX + mr.mc.BorderLeftW + (mr.mc.PadLeft >= 0 ? mr.mc.PadLeft : mr.p);
        EmitPlainCellLine(mr, page, x, baseline, lead, width);
        line = line[lead.Length..].TrimStart();
        return width;
    }
}
