using System.Linq;
using System.Text;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.Forms;
using Aspose.Pdf.IO;
using Aspose.Pdf.IO.Filters;
using Aspose.Pdf.Optimization;
using Aspose.Pdf.Security;
using Aspose.Pdf.Tagged;
using DocumentPrivilege = Aspose.Pdf.Facades.DocumentPrivilege;

namespace Aspose.Pdf;

public sealed partial class Document : IDisposable
{
    /// <summary>The TOC title block of the page's TOC header.</summary>
    private bool LayoutTocTitle(Page page, PageLayoutState pl, Aspose.Pdf.Text.TextFragment tocTitle)
    {
        pl.fontName ??= Table.RegisterFont(page);
        var titleState = tocTitle.TextState;
        var titleSize = titleState.FontSize > 0 ? titleState.FontSize : 16;
        var titleColor = titleState.ForegroundColor ?? Color.Black;
        // The title is set in its own font (a bold one in that family's bold member), else in
        // Helvetica or Helvetica-Bold; it was always the Helvetica pair.
        var titleFace = TocTitleFace(titleState, titleColor);
        var titleFont = titleFace.Std14 == "Helvetica" ? pl.fontName : Table.RegisterFont(page, titleFace.Std14);
        // Measure with the REAL rendered widths of the face drawn: a length×avg-width
        // guess over/under-shoots and shifts the title off centre.
        double TitleMeasure(string s) => titleFace.Measure(s, titleSize);
        // The title band: the first column of a multi-column TOC,
        // else the page's content width.
        var titleBandLeft = pl.tocColCount > 1 && pl.tocColLefts.Length > 0 ? pl.tocColLefts[0] : pl.marginLeft;
        var titleBandWidth = pl.tocColCount > 1 && pl.tocColWidths.Length > 0
            ? pl.tocColWidths[0]
            : page.LayoutFrameWidth - pl.marginLeft - pl.marginRight;
        // Wrap the title to the band: word-wrap first, and when a
        // single word alone exceeds the band (e.g. a 120 pt
        // "TableOfContents") fill CHARACTER-wise — such a title
        // breaks mid-word across several lines rather
        // than overflowing the page.
        var titleLines = new List<string>();
        foreach (var logical in tocTitle.Text.Replace("\r\n", "\n").Split('\n'))
        {
            var cur = new System.Text.StringBuilder();
            foreach (var word in logical.Split(' '))
            {
                var trial = cur.Length == 0 ? word : cur + " " + word;
                if (TitleMeasure(trial) <= titleBandWidth || cur.Length == 0)
                {
                    if (cur.Length > 0) cur.Append(' ');
                    cur.Append(word);
                }
                else
                {
                    titleLines.Add(cur.ToString());
                    cur.Clear();
                    cur.Append(word);
                }
                // Character-fill an over-wide run (single word or the
                // current accumulation) into full lines.
                while (TitleMeasure(cur.ToString()) > titleBandWidth && cur.Length > 1)
                {
                    var fit = cur.Length - 1;
                    while (fit > 1 && TitleMeasure(cur.ToString(0, fit)) > titleBandWidth) fit--;
                    titleLines.Add(cur.ToString(0, fit));
                    cur.Remove(0, fit);
                }
            }
            if (cur.Length > 0) titleLines.Add(cur.ToString());
        }
        if (titleLines.Count == 0) titleLines.Add(string.Empty);

        // Columns other than the first anchor at the PRE-title top.
        pl.tocTopY = pl.curY;
        // Each title line occupies a 1-em line box below the cursor:
        // baseline at (1 - |descent|) of the em, cursor advancing by
        // the full em (a 12 pt title at cursor
        // 770 draws its baseline at 760.48 and the next box starts
        // at 758). The title's own LineSpacing is leading above each line, and its
        // Margin.Top and Margin.Bottom are space above and below the whole title: a 9 pt
        // title with leading 9 and margins 10/20 at 770 sits on 743.86, and what follows
        // it starts at 722. All three were ignored.
        var descFrac = -Text.Standard14Fonts.GetDescent("Helvetica") / 1000.0;
        var titleAscFrac = 1 - descFrac;
        var titleLeading = titleState.LineSpacing > 0 ? (double)titleState.LineSpacing : 0;
        var titleBand = titleState.ExplicitBackgroundColor;
        pl.curY -= tocTitle.Margin?.Top ?? 0;
        // The title's own alignment and colour: a title ALIGNED left or right stands against the
        // band's edge, any other is centred as before; the fill is its ForegroundColor, else
        // black. Both used to be ignored (always centred, always black). Both alignment
        // properties default to Left, so a Left counts only from the text state, and only
        // once written there; the fragment's own property can ask for Right alone.
        var titleAlign = tocTitle.HorizontalAlignment == HorizontalAlignment.Right
            ? HorizontalAlignment.Right
            : tocTitle.TextState.HorizontalAlignmentTouched ? tocTitle.TextState.HorizontalAlignment : HorizontalAlignment.None;
        var builder = new Content.ContentStreamBuilder();
        foreach (var tl in titleLines)
        {
            var titleWidth = TitleMeasure(tl);
            // Single-column: centre on the PAGE (the title
            // x is independent of asymmetric margins). Multi-column:
            // centre within the first column.
            var titleX = titleAlign switch
            {
                HorizontalAlignment.Left => titleBandLeft,
                HorizontalAlignment.Right => System.Math.Max(titleBandLeft, titleBandLeft + titleBandWidth - titleWidth),
                _ => pl.tocColCount > 1
                    ? System.Math.Max(titleBandLeft, titleBandLeft + (titleBandWidth - titleWidth) / 2)
                    : System.Math.Max(pl.marginLeft, (page.LayoutFrameWidth - titleWidth) / 2),
            };
            var baseline = pl.curY - titleLeading - titleSize * titleAscFrac;
            // A background colour fills the line's text, from its descent up 1.1 em.
            if (titleBand is { } band && tl.Length > 0)
                builder.SaveState().SetFillColor(band.R / 255.0, band.G / 255.0, band.B / 255.0)
                    .Rectangle(titleX, baseline - descFrac * titleSize, titleWidth, TitleBandEm * titleSize)
                    .FillEvenOdd().RestoreState();
            var lineFont = titleFont;
            byte[]? glyphIds = null;
            if (titleFace.Program is { } program && tl.Length > 0)
                (lineFont, glyphIds) = Text.Type0FontEmbedder.Embed(Table.ResolvePageFontDict(page), program,
                    titleFace.Name, Text.BidiReorderer.HebrewToVisual(tl), stripSpacesInBaseFont: true);
            builder.BeginText()
                .SetFont(lineFont, titleSize)
                .SetFillColor(titleColor.R / 255.0, titleColor.G / 255.0, titleColor.B / 255.0)
                .MoveTextPosition(titleX, baseline);
            if (glyphIds is not null) builder.ShowTextHex(glyphIds);
            else builder.ShowText(tl);
            builder.EndText();
            pl.curY -= titleSize + titleLeading;
        }
        pl.curY -= tocTitle.Margin?.Bottom ?? 0;
        // The title of an authored tagged document is the marked content of the header bound to it.
        if (page.TocInfo?.TitleHeader is { } titleHeader)
        {
            var mcid = NextTocMcid(page);
            page.AddContentStream(Encoding.ASCII.GetBytes($"/H1 <</MCID {mcid}>> BDC\n"));
            page.AddContentStream(builder.Build());
            page.AddContentStream(Encoding.ASCII.GetBytes("EMC\n"));
            PendingTocTags.Add(new Tagged.TocTag(titleHeader, null, page, mcid, null, tocTitle.Text));
            return true;
        }
        page.AddContentStream(builder.Build());
        return true;
    }

    /// <summary>The height of a TOC title's background band, in ems.</summary>
    private const double TitleBandEm = 1.1;

    /// <summary>The face a TOC title is set in: its own font - a bold or italic title in that
    /// family's styled member when the host has one - else Helvetica, bold for a bold title.</summary>
    private static TocEntryFace TocTitleFace(Text.TextState state, Color fill)
    {
        if (state.ExplicitFont is { } font)
        {
            // A Standard-14 family takes its styled member by name (Times-Roman + Bold is Times-Bold).
            if (Text.Standard14Fonts.IsCoreName(font.FontName))
            {
                var styledName = Text.FontRepository.StandardStyledName(font.FontName, state.IsBold, state.IsItalic);
                return TocEntryFace.Standard(Text.Standard14Fonts.IsCoreName(styledName) ? styledName : font.FontName, fill);
            }
            if (Text.TextBuilder.ResolveStyledFace(state, font.SourceFontData) is { TtfData: { Length: > 0 } styled } face
                && TocEntryFace.OfProgram(styled, face.FontName ?? font.FontName, fill) is { } styledFace)
                return styledFace;
            if (TocEntryFace.Of(font, fill) is { } own) return own;
        }
        return TocEntryFace.Standard(state.IsBold ? "Helvetica-Bold" : "Helvetica", fill);
    }
}
