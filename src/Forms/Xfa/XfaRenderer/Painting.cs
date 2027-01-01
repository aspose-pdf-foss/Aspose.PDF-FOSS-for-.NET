using System.Globalization;
using System.Text;
using System.Xml;

namespace Aspose.Pdf.Forms.Xfa;

internal static partial class XfaRenderer
{
    private static void PaintContainerFill(Ctx ctx, XmlElement e, double x, double y, double w, double h)
    {
        var radius = CornerRadius(FirstChild(e, "border"));
        var fill = FillColor(e);
        if (fill is not null)
            ctx.Items.Add(new Item { Kind = "fill", X = x, Y = ctx.PageH - (y + h), W = w, H = h, Color = fill, Radius = radius });
        // A container border strokes its VISIBLE edges individually (XFA edge order
        // top, right, bottom, left; a single <edge> applies to all four sides).
        // Painting a full box off the first edge alone both drew hidden sides
        // (a bottom-hidden box gained a phantom rule at its floor)
        // and dropped borders whose FIRST edge is hidden (such a box's
        // bottom-only rule under the address never painted).
        var border = FirstChild(e, "border");
        if (border is not null && border.GetAttribute("presence") is not ("hidden" or "invisible")
            && w > 0 && h > 0)
        {
            var edges = border.ChildNodes.OfType<XmlElement>()
                .Where(c => c.LocalName == "edge").ToList();
            static bool EdgeVis(XmlElement ed) =>
                ed.GetAttribute("presence") is not ("hidden" or "invisible");
            if (edges.Count == 1)
            {
                if (EdgeVis(edges[0]))
                    ctx.Items.Add(new Item { Kind = "box", X = x, Y = ctx.PageH - (y + h), W = w, H = h, Radius = radius, Color = EdgeColor(border) });
            }
            else if (edges.Count > 1)
            {
                var vis = new bool[4];
                for (var i = 0; i < 4; i++) vis[i] = i < edges.Count && EdgeVis(edges[i]);
                if (vis[0] && vis[1] && vis[2] && vis[3])
                    ctx.Items.Add(new Item { Kind = "box", X = x, Y = ctx.PageH - (y + h), W = w, H = h, Radius = radius, Color = EdgeColor(border) });
                else
                {
                    const double th = 0.66;
                    double[] black = { 0, 0, 0 };
                    if (vis[0]) ctx.Items.Add(new Item { Kind = "fill", X = x, Y = ctx.PageH - y - th, W = w, H = th, Color = black });
                    if (vis[1]) ctx.Items.Add(new Item { Kind = "fill", X = x + w - th, Y = ctx.PageH - (y + h), W = th, H = h, Color = black });
                    if (vis[2]) ctx.Items.Add(new Item { Kind = "fill", X = x, Y = ctx.PageH - (y + h), W = w, H = th, Color = black });
                    if (vis[3]) ctx.Items.Add(new Item { Kind = "fill", X = x, Y = ctx.PageH - (y + h), W = th, H = h, Color = black });
                }
            }
        }
    }

    private static void PaintDraw(Ctx ctx, XmlElement e, double x, double y, double w, double h)
    {
        var drawBorder = FirstChild(e, "border");
        var radius = CornerRadius(drawBorder);
        var fill = FillColor(e);
        if (fill is not null)
            ctx.Items.Add(new Item { Kind = "fill", X = x, Y = ctx.PageH - (y + h), W = w, H = h, Color = fill, Radius = radius });
        // A draw-level border with a visible edge strokes the draw's box (info sections).
        if (drawBorder is not null && drawBorder.GetAttribute("presence") is not ("hidden" or "invisible")
            && FirstChild(drawBorder, "edge") is { } de && de.GetAttribute("presence") is not ("hidden" or "invisible"))
            ctx.Items.Add(new Item { Kind = "box", X = x, Y = ctx.PageH - (y + h), W = w, H = h, Radius = radius, Color = EdgeColor(drawBorder) });
        // Vector-shape draw (<value><rectangle>): a filled bar and/or stroked box.
        var shape = FirstChild(e, "value") is { } dv
            ? dv.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == "rectangle")
            : null;
        if (shape is not null)
        {
            var shapeFill = ColorOf(FirstChild(shape, "fill"));
            if (shapeFill is not null)
                ctx.Items.Add(new Item { Kind = "fill", X = x, Y = ctx.PageH - (y + h), W = w, H = h, Color = shapeFill });
            var edge = FirstChild(shape, "edge");
            if (edge is not null && edge.GetAttribute("presence") is not ("hidden" or "invisible"))
                ctx.Items.Add(new Item { Kind = "box", X = x, Y = ctx.PageH - (y + h), W = w, H = h });
            return;
        }
        // Vector-shape draw (<value><arc>): an ellipse in the draw's box, filled and/or stroked.
        if (PaintArc(ctx, e, x, y, w, h)) return;
        // Vector-shape draw (<value><line>): a horizontal/vertical rule spanning the
        // draw box (Designer's section separators — e.g. the thick bar under a form
        // title). Orientation follows the box's longer axis; the <edge thickness>
        // sets the stroke weight and its <color> the ink.
        var lineShape = FirstChild(e, "value") is { } dlv
            ? dlv.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == "line")
            : null;
        if (lineShape is not null)
        {
            var lEdge = FirstChild(lineShape, "edge");
            if (lEdge is null || lEdge.GetAttribute("presence") is not ("hidden" or "invisible"))
            {
                var th = lEdge is not null ? Len(lEdge.GetAttribute("thickness"), 0.5) : 0.5;
                if (th <= 0) th = 0.5;
                double[] lc = { 0, 0, 0 };
                if (lEdge is not null && FirstChild(lEdge, "color") is { } lcol)
                {
                    var parts = lcol.GetAttribute("value").Split(',');
                    if (parts.Length == 3)
                        lc = new[]
                        {
                            int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lr) ? lr / 255.0 : 0,
                            int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lg) ? lg / 255.0 : 0,
                            int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lb) ? lb / 255.0 : 0,
                        };
                }
                // A height written but no length (Designer's "=0mm" for a flat rule) leaves the line
                // flat along the top of its box; the box keeps the one-line height it takes in the flow.
                var hText = e.GetAttribute("h");
                if (hText.Length > 0 && LenN(hText) is null && w > 0.01)
                    ctx.Items.Add(new Item { Kind = "fill", X = x, Y = ctx.PageH - (y + th / 2), W = w, H = th, Color = lc });
                // A line with BOTH extents is a DIAGONAL: slope "/" rises from the
                // box's bottom-left, the default falls from its top-left.
                else if (w > 0.01 && h > 0.01)
                    ctx.Items.Add(new Item { Kind = "diag", X = x, Y = ctx.PageH - (y + h), W = w, H = h, Color = lc,
                                             Stretch = lineShape.GetAttribute("slope") == "/", FontSize = th });
                else if (w >= h)
                    ctx.Items.Add(new Item { Kind = "fill", X = x, Y = ctx.PageH - (y + h / 2 + th / 2), W = w, H = th, Color = lc });
                else
                    ctx.Items.Add(new Item { Kind = "fill", X = x + w / 2 - th / 2, Y = ctx.PageH - (y + h), W = th, H = h, Color = lc });
            }
            return;
        }
        // Image draw: resolve the href against the document's embedded XFA image table.
        // A static picture draw may declare no ui at all: its value's <image> says what it is.
        var holdsImage = FirstChild(e, "value") is { } iv && iv.ChildNodes.OfType<XmlElement>().Any(c => c.LocalName == "image");
        if (Ui(e) == "imageEdit" || holdsImage)
        {
            var data = ImageDataOf(ctx, e);
            // The picture sits inside the draw's margin insets, not over its whole box.
            var (imt, imb, iml, imr) = Margins(e);
            double iw = Math.Max(0, w - iml - imr), ih = Math.Max(0, h - imt - imb);
            if (data is not null && iw > 0 && ih > 0)
                ctx.Items.Add(new Item { Kind = "image", X = x + iml, Y = ctx.PageH - (y + imt + ih), W = iw, H = ih, ImageData = data, Stretch = ImageStretches(e) });
            return;
        }
        // Rich text (exData XHTML with <p> paragraphs) renders with per-run styles.
        var exBody = FirstChild(e, "value") is { } val
            ? Descendants(val, "exData").FirstOrDefault()
            : null;
        // A draw of a fixed height places its text in it by its paragraph's spacing as well as its vertical
        // alignment; one that grows is as tall as its text.
        bool fixedHeight = LenN(e.GetAttribute("h")) is not null;
        if (exBody is not null && exBody.SelectNodes(".//*[local-name()='p']")!.Count > 0)
        {
            AddRichText(ctx, e, x, y, w, h, exBody, spaced: fixedHeight);
            return;
        }
        var text = InnerText(e, "value");
        if (!string.IsNullOrWhiteSpace(text))
            AddText(ctx, e, x, y, w, text.Trim(), boxH: fixedHeight ? h : 0);
    }

    /// <summary>The image payload of a draw/field: the &lt;value&gt;&lt;image&gt;'s href
    /// resolved against the embedded XFA image table, or its inline base64 body.</summary>
    /// <summary>Whether an image draw/field fills its whole box. XFA's
    /// <c>aspect</c> default is "fit" (preserve the ratio inside the box,
    /// anchored top-left); only an explicit <c>aspect="none"</c> stretches.</summary>
    private static bool ImageStretches(XmlElement e)
    {
        var img = FirstChild(e, "value") is { } v
            ? v.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == "image")
            : null;
        return img?.GetAttribute("aspect") == "none";
    }

    private static byte[]? ImageDataOf(Ctx ctx, XmlElement e)
    {
        var img = FirstChild(e, "value") is { } v ? v.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == "image") : null;
        var href = img?.GetAttribute("href") ?? "";
        if (href.Length > 0 && ctx.Images.TryGetValue(href, out var d)) return d;
        if (img is not null && !string.IsNullOrWhiteSpace(img.InnerText))
        {
            try { return Convert.FromBase64String(img.InnerText.Trim()); } catch { /* malformed base64 - no image */ }
        }
        return null;
    }

    private static readonly bool DumpPos = System.Environment.GetEnvironmentVariable("XFA_DUMP") is not null;

    /// <summary>Resolve a rich-text <c>xfa:embed="#id"</c> reference to its inline text:
    /// a layout page-number script yields the CURRENT page (or the page-count sentinel,
    /// substituted after pagination), otherwise the referenced element's bound/cached
    /// value. Unresolvable embeds render as a single space (the anchor placeholder).</summary>
    private static string ResolveEmbedText(Ctx ctx, string id)
    {
        if (!ctx.IdElements.TryGetValue(id, out var el)) return " ";
        // A floating field carries an empty calculate script before its layout-ready
        // script, so the page function is looked for in every script it has.
        var script = string.Join("\n", Descendants(el, "script").Select(s => s.InnerText));
        // (a value the page's own script run gave the field is what the page shows: a page number counted
        // within its section, a name read off the section the page holds)
        if (ctx.PageScripts?.ResolvedValue(el) is { } resolved) return resolved.Length == 0 ? " " : resolved;
        if (LayoutPageText(ctx, script) is { } pageText) return pageText;
        // "this.rawValue = a.b.c.rawValue;" — resolve the referenced field's data value
        // by its last path segment against the datasets tree.
        var m = SafeRegex.Match(
            script, @"this\.rawValue\s*=\s*([A-Za-z0-9_.\[\]]+)\.rawValue\s*;");
        if (m.Success && ctx.DataRoot is not null)
        {
            var last = m.Groups[1].Value.Split('.')[^1];
            var node = ctx.DataRoot.SelectNodes(".//*")!.OfType<XmlElement>()
                .FirstOrDefault(d => d.LocalName == last && !d.ChildNodes.OfType<XmlElement>().Any());
            if (node is not null && !string.IsNullOrWhiteSpace(node.InnerText)) return node.InnerText.Trim();
        }
        // An embedded field shows what the field itself would: its bound data value, else its default.
        var val = el.LocalName == "field" ? FieldValueText(ctx, el) : InnerText(el, "value");
        return string.IsNullOrWhiteSpace(val) ? " " : ApplyPicture(el, val!.Trim());
    }

    /// <summary>The text a layout page function in a floating field's script yields on the current page:
    /// page() is the one-based page number, sheet() and absPage() the zero-based one, each plus the constant the
    /// script adds; a count function is the page-count sentinel. Null when the script calls none.</summary>
    private static string? LayoutPageText(Ctx ctx, string script)
    {
        var m = SafeRegex.Match(
            script, @"xfa\.layout\.(page|absPage|sheet|pageCount|absPageCount|sheetCount)\s*\([^)]*\)\s*(?:\+\s*(\d+))?");
        if (!m.Success) return null;
        var fn = m.Groups[1].Value;
        if (fn.EndsWith("Count", StringComparison.Ordinal)) return PageCountSentinel;
        var added = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        var number = (fn == "page" ? ctx.PageNum : ctx.PageNum - 1) + added;
        return number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>What opens the alternative of a picture that applies to a value of zero.</summary>
    private const string ZeroPicturePrefix = "zero{";

    /// <summary>What the form shows for a field's value: the value through the field's display picture.</summary>
    internal static string DisplayValue(XmlElement field, string value) => ApplyPicture(field, value);

    /// <summary>Apply the field's picture clause to a default value. Handles the
    /// Designer currency pattern <c>num{($z,zzz,zz9.99)}</c> (3000 → $3,000.00) and
    /// the COMPOUND form with quoted literal affixes —
    /// <c>null{'Federal Tax @ 0.00%'}|'Federal Tax @ 'z9.99'%'</c> renders a null
    /// value as the first alternative's literal and 5 as "Federal Tax @ 5.00%".
    /// A date picture (<c>date{DD/MM/YYYY}</c>) writes a canonical date value by its symbols.
    /// Unknown pictures leave the value unchanged.</summary>
    private static string ApplyPicture(XmlElement e, string val)
    {
        var picture = FirstChild(e, "format") is { } f ? InnerText(f, "picture") : "";
        if (picture.Length == 0) return Ui(e) == "numericEdit" ? CanonicalNumber(val) : val;

        // Split top-level alternatives on '|' (quotes and braces protect it).
        var alternatives = SplitPictureAlternatives(picture);
        var isNull = string.IsNullOrWhiteSpace(val);
        string? numericMask = null;
        foreach (var alt in alternatives)
        {
            if (alt.StartsWith("null{", StringComparison.Ordinal))
            {
                if (isNull) return StripPictureQuotes(alt[5..].TrimEnd('}'));
                continue;
            }
            // The picture of a value that is zero: it stands for such a value alone - any other value goes on to
            // the alternatives after it, where it used to be taken for the numeric mask and left the value bare.
            if (alt.StartsWith(ZeroPicturePrefix, StringComparison.Ordinal))
            {
                if (!isNull && double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out var zero) && zero == 0)
                    return StripPictureQuotes(alt[ZeroPicturePrefix.Length..].TrimEnd('}'));
                continue;
            }
            // A date picture writes a date value its own way; any other value under it stays as it is.
            if (alt.StartsWith(DatePicturePrefix, StringComparison.Ordinal))
                return isNull ? val : FormatDatePicture(alt[DatePicturePrefix.Length..].TrimEnd('}'), val) ?? val;
            numericMask ??= alt.StartsWith("num{", StringComparison.Ordinal)
                ? alt[4..].TrimEnd('}')
                : alt;
        }
        if (numericMask is null || isNull) return val;
        if (!double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out var n)) return val;

        // Walk the mask: quoted runs are literals; z/Z/9 with ',' and '.' form the
        // numeric core; '$' is a currency literal; parens are the XFA negative
        // indicator and are dropped for non-negative values.
        var prefix = new System.Text.StringBuilder();
        var suffix = new System.Text.StringBuilder();
        var coreSeen = false;
        int intDigits = 0, decDigits = 0;
        var grouped = false;
        var afterPoint = false;
        var i = 0;
        while (i < numericMask.Length)
        {
            var c = numericMask[i];
            if (c == '\'')
            {
                var end = numericMask.IndexOf('\'', i + 1);
                if (end < 0) end = numericMask.Length;
                (coreSeen ? suffix : prefix).Append(numericMask, i + 1, end - i - 1);
                i = end;
            }
            else if (c is 'z' or 'Z' or '9' or 's' or 'S')
            {
                coreSeen = true;
                if (afterPoint) decDigits++; else intDigits++;
            }
            else if (c == '.' && coreSeen) afterPoint = true;
            else if (c == ',' && !afterPoint) grouped = true;
            else if (c == '$') (coreSeen ? suffix : prefix).Append('$');
            else if (c is '(' or ')')
            {
                if (n < 0) (coreSeen ? suffix : prefix).Append(c);
            }
            else if (c == '%') (coreSeen ? suffix : prefix).Append('%');
            i++;
        }
        if (!coreSeen) return val;
        var fmt = (grouped ? "#,##0" : "0") + (decDigits > 0 ? "." + new string('0', decDigits) : "");
        return prefix.ToString() + Math.Abs(n).ToString(fmt, CultureInfo.InvariantCulture)
            .Insert(0, n < 0 && !numericMask.Contains('(') ? "-" : "") + suffix;
    }

    /// <summary>A numeric field with no picture shows its value as a plain number: the trailing zeros a
    /// saved float carries ("3.00000000") are dropped. Text that is no number is left as it is.</summary>
    private const string PlainNumberFormat = "0.############################";

    private static string CanonicalNumber(string val) =>
        decimal.TryParse(val.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            ? n.ToString(PlainNumberFormat, CultureInfo.InvariantCulture)
            : val;

    private static List<string> SplitPictureAlternatives(string picture)
    {
        var parts = new List<string>();
        var depth = 0; var inQuote = false; var start = 0;
        for (var i = 0; i < picture.Length; i++)
        {
            var c = picture[i];
            if (c == '\'') inQuote = !inQuote;
            else if (!inQuote && c == '{') depth++;
            else if (!inQuote && c == '}') depth--;
            else if (!inQuote && depth == 0 && c == '|')
            {
                parts.Add(picture[start..i].Trim());
                start = i + 1;
            }
        }
        parts.Add(picture[start..].Trim());
        return parts;
    }

    private static string StripPictureQuotes(string s)
    {
        var sb = new System.Text.StringBuilder();
        var inQuote = false;
        foreach (var c in s)
        {
            if (c == '\'') { inQuote = !inQuote; continue; }
            if (inQuote) sb.Append(c);
        }
        // an unquoted null-picture body is taken verbatim
        return sb.Length > 0 ? sb.ToString() : s;
    }

    /// <summary>Map a choice list's bound item VALUE to its display TEXT: the save-items
    /// list carries the values, the plain items list the texts, index-aligned.</summary>
    private static string? ChoiceDisplay(XmlElement e, string value)
    {
        var lists = e.ChildNodes.OfType<XmlElement>().Where(c => c.LocalName == "items").ToList();
        if (lists.Count == 0) return null;
        var saveList = lists.FirstOrDefault(l => l.GetAttribute("save") == "1") ?? (lists.Count > 1 ? lists[1] : null);
        var textList = lists.FirstOrDefault(l => l.GetAttribute("save") != "1") ?? lists[0];
        var texts = textList.ChildNodes.OfType<XmlElement>().Select(c => c.InnerText).ToList();
        if (saveList is null) return texts.Contains(value) ? value : null;
        var values = saveList.ChildNodes.OfType<XmlElement>().Select(c => c.InnerText.Trim()).ToList();
        var idx = values.IndexOf(value.Trim());
        return idx >= 0 && idx < texts.Count ? texts[idx] : null;
    }

    private static string? Ui(XmlElement e)
    {
        var ui = FirstChild(e, "ui");
        return ui?.ChildNodes.OfType<XmlElement>().FirstOrDefault()?.LocalName;
    }

    private static bool IsCheckbox(XmlElement e) => Ui(e) == "checkButton";
}
