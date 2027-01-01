using System.Globalization;
using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.Drawing;
using Aspose.Pdf.Text;

namespace Aspose.Pdf;

public partial class FloatingBox : BaseParagraph
{
    /// <summary>Floating box paragraphs: one paragraph of the box laid out into the content stream.</summary>
    private bool BuildParagraph(FloatingBoxBuildState bx, BaseParagraph paragraph)
    {
        if (paragraph is TextFragment textFragment)
        {
            if (!BuildTextParagraph(bx, textFragment)) return false;
        }
        else if (paragraph is HtmlFragment flowChild && TryFlowHtmlChild(bx, flowChild))
        {
            // Set on the page flow's line boxes, in the box's content area.
        }
        else if (paragraph is HtmlFragment htmlChild)
        {
            // An HtmlFragment child sets in the HTML engine's own face and rhythm
            // (Times New Roman 12 in a 13.5 pt line box, bold runs inline, <br> a
            // forced break) — the box only supplies the content origin. Without this
            // the fragment was silently dropped: the loop knew TextFragment, Table
            // and Image only. A box that sized itself to its content has the lines
            // already wrapped; they are drawn, not parsed again.
            var consumed = _measuredHtml is not null && _measuredHtml.TryGetValue(htmlChild, out var measured)
                ? measured.Draw(bx.builder, bx.page, bx.contentX, bx.contentY)
                : Table.DrawHtmlEngineFragment(bx.builder, bx.page, htmlChild.HtmlContent,
                    bx.contentX, bx.contentY, ContentWidth());
            if (consumed is { } usedH) bx.contentY -= usedH;
            else FlowHtmlChildAsBody(bx, htmlChild);
        }
        else if (paragraph is Table table)
        {
            BuildTableParagraph(bx, table);
        }
        else if (paragraph is Graph graph)
        {
            BuildGraphParagraph(bx, graph);
        }
        else if (paragraph is Image image && TryBuildImageParagraph(bx, image)) return true;
        return true;
    }

    /// <summary>An HTML child the page flow can set - styled text, paragraphs, headings, lists - sets in
    /// the box as it sets in the page body, from the content cursor down between the box's content
    /// edges (probed: an 18 pt paragraph's lines stand 16.57 and 37.57 under the box's content top, as
    /// they stand under a body's top edge), over the box's background and border. A box that sized
    /// itself to its content keeps the lines it measured.</summary>
    private bool TryFlowHtmlChild(FloatingBoxBuildState bx, HtmlFragment child)
    {
        if (bx.page.OwnerDocument is not { } document || _measuredHtml?.ContainsKey(child) == true) return false;
        bx.builder.RestoreState();
        bx.page.AddContentStream(bx.builder.Build());
        bx.builder = new ContentStreamBuilder();
        bx.builder.SaveState();
        var right = bx.page.LayoutFrameWidth - bx.contentX - ContentWidth();
        if (document.LayoutBandFragment(child, bx.page, bx.contentX, right, bx.contentY) is not { } spent) return false;
        bx.contentY -= spent;
        return true;
    }

    /// <summary>An HTML child neither the band flow nor the HTML engine's cell family sets - a table, centred
    /// lines, a sheet of its own - is laid out as the page body lays such a fragment out, in the box's content
    /// area. It was dropped: a header box of a centred title over a table's heading row drew nothing.</summary>
    private void FlowHtmlChildAsBody(FloatingBoxBuildState bx, HtmlFragment child)
    {
        if (bx.page.OwnerDocument is not { } document) return;
        bx.builder.RestoreState();
        bx.page.AddContentStream(bx.builder.Build());
        bx.builder = new ContentStreamBuilder();
        bx.builder.SaveState();
        var right = bx.page.LayoutFrameWidth - bx.contentX - ContentWidth();
        bx.contentY -= document.LayoutBoxFragment(child, bx.page, bx.contentX, right, bx.contentY);
    }

    /// <summary>A graph child draws with its top-left corner at the content cursor, over the box's
    /// background and border, and the cursor moves below it.</summary>
    private static void BuildGraphParagraph(FloatingBoxBuildState bx, Graph graph)
    {
        bx.contentY -= graph.Height;
        bx.builder.RestoreState();
        bx.page.AddContentStream(bx.builder.Build());
        bx.page.AddContentStream(graph.Build(bx.page, bx.contentX, bx.contentY));
        bx.builder = new ContentStreamBuilder();
        bx.builder.SaveState();
    }
}
