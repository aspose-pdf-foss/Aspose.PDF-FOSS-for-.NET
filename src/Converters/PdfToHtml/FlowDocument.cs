using System.Text;

namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    /// <summary>The gap that parts one page's blocks from the next page's.</summary>
    private const double FlowPageGap = 12.0;

    /// <summary>
    /// Render the document in flow layout (<see cref="HtmlSaveOptions.FixedLayout"/> false): the text
    /// as paragraphs that wrap with the window, each run in the family, size and colour the page
    /// sets it in; pictures as images; ruled tables as tables; filled boxes and text backgrounds as
    /// backgrounds. Nothing is positioned absolutely, so the result can be edited. Returns one
    /// document, or one per page when <paramref name="split"/> is set.
    /// </summary>
    /// <param name="sidecars">Receives the files written beside the document; null when there is no
    /// folder to write them to, and everything is then kept inside the document.</param>
    internal string[] RenderDocumentFlow(Document doc, HtmlSaveOptions options, string filesUrl, string imagesUrl,
        List<SidecarFile>? sidecars, bool split)
    {
        var pages = options.ExplicitListOfSavedPages is { Length: > 0 } list
            ? list
            : Enumerable.Range(1, doc.PageCount).ToArray();
        var embedAll = options.PartsEmbeddingMode == HtmlSaveOptions.PartsEmbeddingModes.EmbedAllIntoHtml;
        var res = new FlowResources(options, sidecars, imagesUrl, embedAll);
        var bodies = new List<StringBuilder>();
        var width = 0.0;
        for (var i = 0; i < pages.Length; i++)
        {
            res.HtmlPage = split ? i + 1 : 1;
            var fp = CollectFlowPage(doc.Pages[pages[i]], options);
            var leaves = BuildFlowBlocks(fp, res);
            var container = fp.Box;
            if (leaves.Count > 0)
            {
                container = new FlowBox(leaves.Min(b => b.Box.L), fp.Box.B, leaves.Max(b => b.Box.R), fp.Box.T);
                width = Math.Max(width, container.W);
            }
            var blocks = ComposeFlow(leaves, container);
            if (split || bodies.Count == 0) bodies.Add(new StringBuilder());
            var top = blocks.Count == 0 ? 0 : blocks[0].Box.T + (i > 0 && !split ? FlowPageGap : 0);
            WriteFlowBlocks(bodies[^1], blocks, container, res, top);
        }
        if (bodies.Count == 0) bodies.Add(new StringBuilder());
        if (width <= 0) width = doc.PageCount > 0 ? FlowBox.Of(doc.Pages[1].Rect).W : 0;

        var linkCss = sidecars is not null && options.PartsEmbeddingMode == HtmlSaveOptions.PartsEmbeddingModes.NoEmbedding;
        var faceCss = BuildFlowFaces(doc, pages, options, res, embedAll ? null : sidecars, linkCss ? "" : filesUrl + "/", out var faces);
        var css = BuildFlowCss(res, width, faces) + faceCss;
        string? cssUrl = null;
        if (linkCss)
        {
            cssUrl = ResolveCssUrl(options, filesUrl, 0);
            EmitCssPart(options, sidecars!, cssUrl, part: 0, css);
        }
        var bodyOnly = options.HtmlMarkupGenerationMode == HtmlSaveOptions.HtmlMarkupGenerationModes.WriteOnlyBodyContent;
        var result = new string[bodies.Count];
        for (var i = 0; i < bodies.Count; i++)
            result[i] = bodyOnly ? bodies[i].ToString() : WrapFlowBody(bodies[i], cssUrl, css);
        return result;
    }

    /// <summary>The @font-face rules of the faces the pages' fonts are exported as, in the formats
    /// <see cref="HtmlSaveOptions.FontSavingMode"/> names: files beside the document, or data inside the
    /// stylesheet when there is no folder or everything is embedded. Each rule states the weight and slant
    /// of its face, so a bold class takes the bold face as it is and a missing face still falls back bold.</summary>
    private string BuildFlowFaces(Document doc, int[] pages, HtmlSaveOptions options, FlowResources res,
        List<SidecarFile>? sidecars, string urlPrefix, out HashSet<string> faces)
    {
        faces = new HashSet<string>(StringComparer.Ordinal);
        var mode = options.FontSavingMode;
        if (mode == HtmlSaveOptions.FontSavingModes.DontSave) return "";
        var css = new StringBuilder();
        List<EmbeddedFont> fonts;
        try { fonts = sidecars is null ? CollectEmbeddedFonts(doc, pages, options) : EmitFontSidecars(doc, pages, sidecars, mode, options); }
        catch { return ""; /* the text keeps its family names when the faces cannot be exported */ }
        foreach (var font in fonts)
        {
            string rule;
            if (sidecars is null)
            {
                var ttf = mode == HtmlSaveOptions.FontSavingModes.AlwaysSaveAsTTF;
                var bytes = ttf ? font.Ttf : font.Woff;
                if (bytes is not { Length: > 0 }) continue;
                rule = "@font-face {\n\tfont-family:\"" + font.Family + "\";\n\tsrc:url(\"data:application/octet-stream;base64,"
                    + Convert.ToBase64String(bytes) + "\") format(\"" + (ttf ? "truetype" : "woff") + "\");\n}\n";
            }
            else rule = FontFaceCss(font, urlPrefix, mode);
            var styles = res.Styles.Where(s => s.Face == font.Family).ToList();
            var traits = (styles.Any(s => s.Bold) ? "\tfont-weight:bold;\n" : "") + (styles.Any(s => s.Italic) ? "\tfont-style:italic;\n" : "");
            var close = rule.LastIndexOf('}');
            css.Append(traits.Length > 0 && close > 0 ? rule.Substring(0, close) + traits + rule.Substring(close) : rule);
            faces.Add(font.Family);
        }
        return css.ToString();
    }

    private string WrapFlowBody(StringBuilder body, string? cssUrl, string css)
    {
        var sb = new StringBuilder();
        sb.AppendLine(DocTypeDeclaration());
        sb.AppendLine(HtmlOpenTag());
        sb.AppendLine("<head>");
        sb.AppendLine(CharsetMeta());
        sb.AppendLine(TitleElement());
        if (cssUrl is not null)
            sb.Append("<link rel=\"stylesheet\" type=\"text/css\" href=\"").Append(EscapeHrefAmpersands(cssUrl)).AppendLine("\" />");
        else
            sb.AppendLine(StyleOpenTag()).Append(css).AppendLine(StyleCloseTag());
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.Append(body);
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }
}
