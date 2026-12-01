using System.Globalization;
using System.Text;

namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    /// <summary>What a flow document shares across its pages: the text styles its spans name
    /// and the pictures it refers to, each saved once.</summary>
    private sealed class FlowResources
    {
        private readonly HtmlSaveOptions _options;
        private readonly List<SidecarFile>? _sidecars;
        private readonly string _imagesUrl;
        private readonly bool _embed;
        private readonly Dictionary<FlowStyle, int> _classes = new();
        private readonly Dictionary<string, string> _images = new(StringComparer.Ordinal);
        private int _imageCount;

        public FlowResources(HtmlSaveOptions options, List<SidecarFile>? sidecars, string imagesUrl, bool embed)
        {
            _options = options; _sidecars = sidecars; _imagesUrl = imagesUrl; _embed = embed || sidecars is null;
            Namer = new ClassNamer(options.CssClassNamesPrefix);
        }

        public ClassNamer Namer { get; }

        /// <summary>The page of the output the pictures being added belong to (1-based).</summary>
        public int HtmlPage { get; set; } = 1;

        public List<FlowStyle> Styles { get; } = new();

        public int ClassOf(FlowStyle style)
        {
            if (_classes.TryGetValue(style, out var n)) return n;
            Styles.Add(style);
            return _classes[style] = Styles.Count;
        }

        /// <summary>The address a picture is referred to by: what the caller's resource strategy
        /// returns, else a data address when everything is kept in the document, else a file
        /// beside it. The same bytes are saved once.</summary>
        public string? AddImage(byte[] bytes, string extension, int pdfPage)
        {
            string key;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                key = Convert.ToBase64String(sha.ComputeHash(bytes));
            if (_images.TryGetValue(key, out var known)) return known;
            var name = "img_" + (++_imageCount).ToString("00", CultureInfo.InvariantCulture) + "." + extension;
            string address;
            if (DispatchImageResourceCallback(_options, bytes, name, pdfPage, HtmlPage) is { } custom) address = custom;
            else if (_embed) address = "data:" + (extension == "jpg" ? "image/jpeg" : "image/png") + ";base64," + Convert.ToBase64String(bytes);
            else
            {
                _sidecars!.Add(new SidecarFile { Name = name, Content = bytes, IsImage = true });
                address = Ref(_imagesUrl, name);
            }
            return _images[key] = address;
        }
    }

    private static string Pt(double v) => Math.Round(v, CssDecimals).ToString("0.##", CultureInfo.InvariantCulture) + "pt";

    /// <summary>The most a block is pushed down from the one before it: a page's worth is a page break, not a gap.</summary>
    private const double MaxFlowGap = 400;

    private void WriteFlowBlocks(StringBuilder sb, List<FlowBlock> blocks, FlowBox container, FlowResources res, double top)
    {
        var floor = top;
        foreach (var block in blocks)
        {
            var gap = Math.Round(Math.Min(MaxFlowGap, Math.Max(0, floor - block.Box.T)), 1);
            floor = block.Box.B;
            var left = Math.Max(0, Math.Round(block.Box.L - container.L, 1));
            switch (block)
            {
                case FlowParagraph paragraph: WriteFlowParagraph(sb, paragraph, res, gap); break;
                case FlowPictureRow row: WriteFlowPictures(sb, row, container, gap, left); break;
                case FlowTable table: WriteFlowTable(sb, table, res, gap, left); break;
                case FlowFrame frame: WriteFlowFrame(sb, frame, res, gap, left); break;
                case FlowRule rule:
                    sb.Append("<hr style=\"margin:").Append(Pt(gap)).Append(" 0 0 ").Append(Pt(left))
                        .Append(";width:").Append(Pt(rule.Box.W)).Append(";max-width:100%;border:0;border-top:")
                        .Append(Pt(rule.Box.H)).Append(" solid ").Append(rule.Color).AppendLine("\" />");
                    break;
            }
        }
    }

    /// <summary>Pictures side by side share one paragraph, each pushed from the one before it by the gap the page leaves.</summary>
    private static void WriteFlowPictures(StringBuilder sb, FlowPictureRow row, FlowBox container, double gap, double left)
    {
        var centred = Math.Abs(row.Box.CenterX - container.CenterX) <= Math.Max(AxisSlackPt, AxisSlackShare * container.W) && left > CentredMinMarginPt;
        sb.Append("<p style=\"margin-top:").Append(Pt(gap));
        if (centred) sb.Append(";text-align:center");
        else if (left > 0) sb.Append(";margin-left:").Append(Pt(left));
        sb.Append("\">");
        var edge = row.Box.L;
        foreach (var picture in row.Pictures)
        {
            sb.Append("<img src=\"").Append(EscapeHtml(picture.Src)).Append("\" alt=\"\" style=\"vertical-align:top;width:")
                .Append(Pt(picture.Box.W));
            if (picture.Box.L - edge > PictureNudgePt) sb.Append(";margin-left:").Append(Pt(picture.Box.L - edge));
            if (row.Box.T - picture.Box.T > PictureNudgePt) sb.Append(";margin-top:").Append(Pt(row.Box.T - picture.Box.T));
            sb.Append("\" />");
            edge = picture.Box.R;
        }
        sb.AppendLine("</p>");
    }

    private void WriteFlowTable(StringBuilder sb, FlowTable table, FlowResources res, double gap, double left)
    {
        sb.Append("<table style=\"width:").Append(Pt(table.Box.W)).Append(";margin:").Append(Pt(gap)).Append(" 0 0 ")
            .Append(Pt(left)).AppendLine("\">");
        foreach (var row in table.Rows)
        {
            sb.AppendLine("<tr>");
            foreach (var cell in row)
            {
                sb.Append("<td");
                if (cell.ColSpan > 1) sb.Append(" colspan=\"").Append(cell.ColSpan.ToString(CultureInfo.InvariantCulture)).Append('"');
                sb.Append(" style=\"width:").Append(Pt(cell.Box.W)).Append(";height:").Append(Pt(cell.Box.H))
                    .Append(";padding:0 ").Append(Pt(CellPadding)).Append(";vertical-align:top");
                if (table.Border is not null)
                    sb.Append(";border:").Append(Pt(table.BorderWidth)).Append(" solid ").Append(table.Border);
                if (cell.Background is not null) sb.Append(";background-color:").Append(cell.Background);
                sb.AppendLine("\">");
                WriteFlowBlocks(sb, cell.Content, new FlowBox(cell.Box.L + CellPadding, cell.Box.B, cell.Box.R - CellPadding, cell.Box.T),
                    res, cell.Box.T);
                sb.AppendLine("</td>");
            }
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</table>");
    }

    private void WriteFlowFrame(StringBuilder sb, FlowFrame frame, FlowResources res, double gap, double left)
    {
        sb.Append("<div style=\"box-sizing:border-box;overflow:hidden;width:").Append(Pt(frame.Box.W))
            .Append(";max-width:100%;min-height:").Append(Pt(frame.Box.H)).Append(";margin:").Append(Pt(gap)).Append(" 0 0 ").Append(Pt(left));
        if (frame.Background is not null) sb.Append(";background-color:").Append(frame.Background);
        if (frame.Border is not null) sb.Append(";border:").Append(Pt(frame.BorderWidth)).Append(" solid ").Append(frame.Border);
        sb.AppendLine("\">");
        WriteFlowBlocks(sb, frame.Content, frame.Box, res, frame.Box.T);
        sb.AppendLine("</div>");
    }

    private static void WriteFlowParagraph(StringBuilder sb, FlowParagraph p, FlowResources res, double gap)
    {
        var style = new StringBuilder();
        if (gap > 0) style.Append("margin-top:").Append(Pt(gap)).Append(';');
        if (p.Align != FlowAlign.Left) style.Append("text-align:").Append(p.Align.ToString().ToLowerInvariant()).Append(';');
        if (p.MarginLeft > 0) style.Append("margin-left:").Append(Pt(p.MarginLeft)).Append(';');
        if (p.Indent != 0) style.Append("text-indent:").Append(Pt(p.Indent)).Append(';');
        if (p.LineHeight > 0) style.Append("line-height:").Append(p.LineHeight.ToString("0.##", CultureInfo.InvariantCulture)).Append(';');
        sb.Append("<p");
        if (style.Length > 0) sb.Append(" style=\"").Append(style, 0, style.Length - 1).Append('"');
        sb.Append('>');
        foreach (var picture in p.Floats)
            sb.Append("<img src=\"").Append(EscapeHtml(picture.Src)).Append("\" alt=\"\" style=\"float:").Append(picture.Float ?? "left")
                .Append(";width:").Append(Pt(picture.Box.W)).Append(picture.Float == "right" ? ";margin:0 0 4pt 8pt" : ";margin:0 8pt 4pt 0")
                .Append("\" />");
        var spans = new List<(FlowRun Look, StringBuilder Text)>();
        for (var li = 0; li < p.Lines.Count; li++)
        {
            if (li > 0)
            {
                if (p.BreakLines) spans.Add((BreakMark, new StringBuilder()));
                else AppendFlowSpace(spans);
            }
            AppendFlowLine(spans, p.Lines[li]);
        }
        foreach (var (look, text) in spans) WriteFlowSpan(sb, look, text.ToString(), res);
        sb.AppendLine("</p>");
    }

    /// <summary>Stands in the span list for a line break.</summary>
    private static readonly FlowRun BreakMark = new();

    private static void AppendFlowSpace(List<(FlowRun Look, StringBuilder Text)> spans)
    {
        if (spans.Count == 0) return;
        var last = spans[^1];
        if (ReferenceEquals(last.Look, BreakMark) || last.Look.Picture is not null) return;
        if (last.Text.Length > 0 && !char.IsWhiteSpace(last.Text[last.Text.Length - 1])) last.Text.Append(' ');
    }

    /// <summary>The runs of a line in order, a space set where the page leaves a gap between two
    /// runs; runs that look the same share one span.</summary>
    private static void AppendFlowLine(List<(FlowRun Look, StringBuilder Text)> spans, FlowLine line)
    {
        FlowRun? prev = null;
        for (var i = 0; i < line.Runs.Count; i++)
        {
            var run = line.Runs[i];
            var text = CollapseSpaces(run.Text);
            if (i == 0) text = text.TrimStart();
            if (i == line.Runs.Count - 1) text = text.TrimEnd();
            if (prev is not null && run.Box.L - prev.Box.R > WordGapEm * run.Style.Size && !text.StartsWith(" ", StringComparison.Ordinal))
                AppendFlowSpace(spans);
            prev = run;
            if (run.Picture is not null)
            {
                spans.Add((run, new StringBuilder()));
                continue;
            }
            if (text.Length == 0) continue;
            if (spans.Count > 0 && !ReferenceEquals(spans[^1].Look, BreakMark) && spans[^1].Look.SameLookAs(run))
                spans[^1].Text.Append(text);
            else spans.Add((run, new StringBuilder(text)));
        }
    }

    private static string CollapseSpaces(string text)
    {
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text)
        {
            var isSpace = c is ' ' or '\t' or '\r' or '\n' or ' ';
            if (isSpace && space) continue;
            sb.Append(isSpace ? ' ' : c);
            space = isSpace;
        }
        return sb.ToString();
    }

    private static void WriteFlowSpan(StringBuilder sb, FlowRun look, string text, FlowResources res)
    {
        if (ReferenceEquals(look, BreakMark))
        {
            sb.Append("<br />");
            return;
        }
        if (look.Picture is not null)
        {
            sb.Append("<img src=\"").Append(EscapeHtml(look.Picture)).Append("\" alt=\"\" style=\"width:").Append(Pt(look.Box.W))
                .Append(";height:").Append(Pt(look.Box.H)).Append(";vertical-align:middle\" />");
            return;
        }
        if (look.Href is not null) sb.Append("<a href=\"").Append(EscapeHtml(look.Href)).Append("\">");
        sb.Append("<span class=\"").Append(res.Namer.Cls(res.ClassOf(look.Style))).Append('"');
        var decoration = look.Underline && look.Strike ? "underline line-through" : look.Underline ? "underline"
            : look.Strike ? "line-through" : null;
        if (decoration is not null || look.Background is not null)
        {
            sb.Append(" style=\"");
            if (decoration is not null) sb.Append("text-decoration:").Append(decoration);
            if (decoration is not null && look.Background is not null) sb.Append(';');
            if (look.Background is not null) sb.Append("background-color:").Append(look.Background);
            sb.Append('"');
        }
        sb.Append('>');
        var tag = look.Script == FlowScript.Super ? "sup" : look.Script == FlowScript.Sub ? "sub" : null;
        if (tag is not null) sb.Append('<').Append(tag).Append('>');
        sb.Append(EscapeHtml(text));
        if (tag is not null) sb.Append("</").Append(tag).Append('>');
        sb.Append("</span>");
        if (look.Href is not null) sb.Append("</a>");
    }

    /// <summary>The stylesheet of a flow document: the body kept to the width the pages set their
    /// text in, and one class for each text style.</summary>
    private static string BuildFlowCss(FlowResources res, double contentWidth, ICollection<string> faces)
    {
        var css = new StringBuilder();
        css.Append("body {\n\tmax-width: ").Append(Pt(contentWidth)).Append(";\n\tmargin: 12pt auto;\n\tpadding: 0 12pt;\n}\n");
        css.Append("p {\n\tmargin: 0;\n}\n");
        css.Append("img {\n\tmax-width: 100%;\n}\n");
        css.Append("table {\n\tborder-collapse: collapse;\n\tmax-width: 100%;\n}\n");
        css.Append("sup, sub {\n\tfont-size: inherit;\n\tline-height: 0;\n}\n");
        for (var i = 0; i < res.Styles.Count; i++)
        {
            var s = res.Styles[i];
            css.Append(res.Namer.Sel(i + 1)).Append(" {\n\tfont-family: ");
            if (faces.Contains(s.Face) && s.Face != s.Family) css.Append('"').Append(s.Face).Append("\", ");
            if (s.Family.Length > 0) css.Append('"').Append(s.Family).Append("\", ");
            css.Append(s.Generic).Append(";\n\tfont-size: ").Append(Pt(s.Size)).Append(";\n\tcolor: ").Append(s.Color).Append(";\n");
            if (s.Bold) css.Append("\tfont-weight: bold;\n");
            if (s.Italic) css.Append("\tfont-style: italic;\n");
            css.Append("}\n");
        }
        return css.ToString();
    }
}
