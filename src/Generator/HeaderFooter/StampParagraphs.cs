using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.Text;

namespace Aspose.Pdf;

public sealed partial class HeaderFooter
{
    private void StampParagraphs(Page page, bool isHeader,
        Document? document = null, int pageNumber = 0, bool tableContent = true)
    {
        var hf = new StampParagraphsState();
        hf.page = page;
        hf.isHeader = isHeader;
        hf.document = document;
        hf.pageNumber = pageNumber;
        hf.tableContent = tableContent;
        hf.pageHeight = hf.page.Height;
        hf.fontSize = TextState.FontSize > 0 ? TextState.FontSize : 10;
        hf.mTop = Margin.TopTouched ? Margin.Top : 0;
        hf.mBottom = Margin.BottomTouched ? Margin.Bottom : 20;
        // The band's side margins are the header/footer's OWN (90 when it names none):
        // probed with a 650 pt page whose document margins are 40, a text member, a
        // picture and a table all seat at x 90 and run to 560, and setting the page's
        // own margins moves nothing either; a footer Margin of 20 puts them at 20 / 630.
        hf.mLeft = Margin.LeftTouched ? Margin.Left : DefaultBandMargin;
        // A footer whose bottom margin is untouched hangs from the page's bottom
        // content margin (its top margin, when any, below that line): probed with a
        // Margin.Top-only footer, and again with NO margin at all - a single 12 pt
        // right-aligned fragment seats its baseline 72 - 9.47 = 62.53 on a page whose
        // body ends 72 up, not on the band's 20 pt default.
        hf.probedFooterBand = !hf.isHeader
            && (!Margin.BottomTouched || Margin.Bottom == 0);
        if (hf.probedFooterBand)
            foreach (var member in Paragraphs)
                if (member is not (Image or TextFragment)
                    || (member is TextFragment mtf
                        && (mtf.IsInLineParagraph || FragmentLeading(mtf) > 0)))
                { hf.probedFooterBand = false; break; }
        // A footer holding an HTML member is that same top-down stack whatever its other
        // members and its bottom margin (probed: HTML then text, text then HTML, two HTML
        // members, an image between, a bottom margin of 30 - every member hangs in its
        // added order from the body's bottom margin); it used to stand its HTML on the
        // footer margin under a text member added before it.
        if (!hf.isHeader && !hf.probedFooterBand)
            foreach (var member in Paragraphs)
                if (member is HtmlFragment) { hf.probedFooterBand = true; break; }
        if (hf.page.PageInfo?.Margin is { BottomTouched: true } bpm) hf.bodyBottom = bpm.Bottom;
        else if (hf.document?.PageInfo?.Margin is { BottomTouched: true } bdm) hf.bodyBottom = bdm.Bottom;
        else hf.bodyBottom = 72;
        if (hf.isHeader) hf.y = hf.pageHeight - hf.mTop - hf.fontSize;
        else if (hf.probedFooterBand) hf.y = hf.bodyBottom - hf.mTop;
        else hf.y = hf.mBottom + hf.fontSize;
        hf.x = hf.mLeft;
        hf.firstParagraph = true;
        hf.footerLineTop = double.NaN;
        hf.lastTextY = double.NaN;
        hf.lastTextEndX = double.NaN;

        // Surface every LocalHyperlink / WebHyperlink nested in this header
        // or footer's Paragraphs tree as a LinkAnnotation on the page. The
        // header's text rendering itself is handled per-paragraph-type below,
        // but the annotations need to be emitted regardless of which paragraph
        // types are renderable -- a TextFragment buried inside a Table cell
        // would otherwise drop its hyperlink on the floor.
        EmitNestedHyperlinks(hf.page, Paragraphs, hf.x, hf.y, hf.fontSize);

        var bandContentStart = hf.page.ContentStreamCount;
        foreach (var para in Paragraphs)
        {
            // ── Image ──────────────────────────────────────────────────
            // Images in HeaderFooter.Paragraphs (e.g. logos in a page header
            // or footer) need to drop an Image XObject into the page resources
            // and emit a Do reference. The same code path Document.cs uses for
            // page.Paragraphs Image entries, scoped to a HeaderFooter slot.
            // Headers grow downward from y; footers grow upward from the page
            // bottom so the image stays in the visible footer band even with
            // the default 20-pt margins.
            if (para is Image img) { StampImage(hf, img); continue; }

            // ── FloatingBox ────────────────────────────────────────────
            // A header/footer box honours its Top/Left (positioned at page
            // coordinates) and renders its background plus nested paragraphs
            // (e.g. a Table). Its Left is relative to the page's left content
            // margin, so offset by that
            // margin (the 90 pt Generator default when untouched) while
            // rendering, then restore the caller's values.
            if (para is FloatingBox fb) { StampFloatingBox(hf, fb); continue; }

            // ── Table ──────────────────────────────────────────────────
            // A bare table in the header/footer renders at the running y.
            if (para is Table tbl) { StampTable(hf, tbl); continue; }

            // ── Graph ──────────────────────────────────────────────────
            // A rule or other drawing in the band draws at the running y.
            if (para is Drawing.Graph graph) { StampGraph(hf, graph); continue; }

            if (para is HtmlFragment member) { StampFragment(hf, member); continue; }
            StampText(hf, para);
        }
        if (hf.probedFooterBand && !IsClipExtraContent) LiftFooterOntoPage(hf, bandContentStart);
        _stackDepth = hf.isHeader ? hf.mTop + hf.headerStackH : 0;
    }

    private const int FullTurnDegrees = 360;

    /// <summary>How far under the page's top edge the header stamped last reached: its top margin
    /// and the members stacked under it.</summary>
    private double _stackDepth;

    /// <summary>A header must not be drawn over the content its page holds - a body laid out from
    /// the top margin, a converted or a loaded page: where something the header draws (a line of
    /// text, a picture) lies over something the page shows, the page's content and annotations
    /// move down until the two are clear, as far as the content stays on the page. A header whose
    /// parts stand beside the content's first lines moves nothing; one its caller set down from
    /// the page top by a margin of its own stands where it was put, over whatever is there; a
    /// turned page is left as it is.</summary>
    private void KeepContentUnderHeader(Page page, Document? document)
    {
        // (a page whose body is laid out here started it under the header already: BodyTopUnder)
        if (Paragraphs.Count == 0 || page.Paragraphs.Count > 0 || page.ContentStreamCount == 0) return;
        if (Margin.TopTouched || page.RotateDegrees % FullTurnDegrees != 0) return;
        var scratch = page.CreateDetachedSibling();
        StampParagraphs(scratch, isHeader: true, document, page.Number);
        if (scratch.ContentStreamCount == 0) return;
        var drawn = DrawnBoxes(scratch);
        if (drawn.Count == 0) return;
        var shown = DrawnBoxes(page);
        double shift = 0, room = double.MaxValue;
        foreach (var b in shown)
        {
            room = Math.Min(room, b.LLY);
            foreach (var h in drawn)
                if (b.LLX < h.URX - BoxTouchPt && h.LLX < b.URX - BoxTouchPt && b.LLY < h.URY - BoxTouchPt && b.URY > h.LLY + BoxTouchPt)
                    shift = Math.Max(shift, b.URY - h.LLY);
        }
        shift = Math.Min(shift, room);
        if (shift <= 0) return;
        page.InsertContentStreamAt(0, System.Text.Encoding.ASCII.GetBytes(
            "q 1 0 0 1 0 " + (-shift).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " cm\n"));
        page.AddContentStream(System.Text.Encoding.ASCII.GetBytes("Q\n"));
        foreach (var annotation in page.Annotations)
            if (annotation.Rect is { IsEmpty: false } r)
                annotation.Rect = new Rectangle(r.LLX, r.LLY - shift, r.URX, r.URY - shift);
    }

    /// <summary>The top margin a body laid out on <paramref name="page"/> starts from, given the one
    /// it asks for: when something this header draws lies over where the body's lines begin - at
    /// the body's left margin, below the margin's line - the body starts under it, on this page and
    /// on the pages that continue it. A header that ends above the margin, or whose parts stand to
    /// the right of where the body begins, leaves the margin as it is; so does one its caller set
    /// down by a margin of its own.</summary>
    internal double BodyTopUnder(Page page, Document? document, double marginTop, double marginLeft)
    {
        if (Paragraphs.Count == 0 || Margin.TopTouched || page.RotateDegrees % FullTurnDegrees != 0) return marginTop;
        var scratch = page.CreateDetachedSibling();
        StampParagraphs(scratch, isHeader: true, document, page.Number);
        if (_stackDepth <= marginTop || scratch.ContentStreamCount == 0) return marginTop;
        var marginLine = page.Height - marginTop;
        var lowest = marginLine;
        foreach (var h in DrawnBoxes(scratch))
            if (h.LLX < marginLeft + BodyStartStripPt && h.URX > marginLeft + BoxTouchPt && h.LLY < marginLine - BoxTouchPt)
                lowest = Math.Min(lowest, h.LLY);
        return page.Height - lowest;
    }

    /// <summary>How far right of the body's left margin its lines are taken to begin: a header part
    /// that starts further right stands beside the body's first words, not over them.</summary>
    private const double BodyStartStripPt = 12;

    /// <summary>Two boxes that only touch, or overlap by less than this, do not collide.</summary>
    private const double BoxTouchPt = 0.5;

    /// <summary>The boxes of what a page shows: each run of text and each picture.</summary>
    private static List<Rectangle> DrawnBoxes(Page page)
    {
        var boxes = new List<Rectangle>();
        var text = new TextFragmentAbsorber();
        text.Visit(page);
        foreach (var fragment in text.TextFragments)
            if (fragment.Rectangle is { IsEmpty: false } r && !string.IsNullOrWhiteSpace(fragment.Text)) boxes.Add(r);
        var pictures = new ImagePlacementAbsorber();
        pictures.Visit(page);
        foreach (var placement in pictures.ImagePlacements)
            if (placement.Rectangle is { IsEmpty: false } r) boxes.Add(r);
        return boxes;
    }

    /// <summary>A fragment member stamps as text and reports the box it took: the band's left edge and
    /// width, the stack's top before it and its bottom after (probed: a one-line header paragraph
    /// reports 90, 828.5, 415 x 13.5 on an A4 page under the default band, a footer's 90, 58.5).</summary>
    private void StampFragment(StampParagraphsState hf, HtmlFragment member)
    {
        if (TryFlowFragment(hf, member)) return;
        var (stackTop, runningY) = (hf.HeaderStackTop, hf.y);
        StampText(hf, member);
        // The header's members step either the stack (text) or the running y (a table).
        var spent = Math.Max(stackTop - hf.HeaderStackTop, runningY - hf.y);
        var top = hf.isHeader ? stackTop : runningY;
        var r = member.Rectangle;
        if (r.Width > 0 || r.Height > 0 || spent <= 0) return;
        var width = hf.page.Width - hf.mLeft - (Margin.RightTouched ? Margin.Right : hf.mLeft);
        member.Rectangle = new System.Drawing.RectangleF((float)hf.x, (float)(top - spent), (float)width, (float)spent);
    }

    /// <summary>A fragment member the page flow can set - styled text, paragraphs, headings, lists -
    /// sets in the band as it sets in the page body (probed: a header's fragment in a given face
    /// and a footer's sheet-styled paragraph seat their baselines where the same fragments seat
    /// them under a body's top edge): a header's under the members stacked above it, a footer's
    /// under the stack hanging from the body's bottom margin. A member with margins of its own, a
    /// page-number token or an inline seat keeps the band's stamper.</summary>
    private bool TryFlowFragment(StampParagraphsState hf, HtmlFragment member)
    {
        if (hf.document is null || member.IsInLineParagraph || (!hf.isHeader && !hf.probedFooterBand)) return false;
        if (member.Margin.TopTouched || member.Margin.BottomTouched || member.Margin.LeftTouched || member.Margin.RightTouched) return false;
        if ((member.HtmlContent ?? "").Contains('$')) return false;
        var top = hf.isHeader ? hf.HeaderStackTop : hf.y;
        var right = Margin.RightTouched ? Margin.Right : hf.mLeft;
        if (hf.document.LayoutBandFragment(member, hf.page, hf.x, right, top) is not { } spent) return false;
        if (hf.isHeader) hf.headerStackH += spent;
        hf.y -= spent;
        if (!hf.isHeader) hf.footerInkBottom = Math.Min(hf.footerInkBottom, hf.y);
        hf.firstParagraph = false;
        return true;
    }

    /// <summary>A footer stack taller than the room under the body's bottom margin is lifted to
    /// stand on the page's bottom edge (the band's own bottom margin when it names one), so its
    /// last members stay on the page instead of running off it; the band's content streams are
    /// wrapped in one translation. A clipping band keeps its seat and loses what runs off.</summary>
    private void LiftFooterOntoPage(StampParagraphsState hf, int bandContentStart)
    {
        var floor = Margin.BottomTouched ? Margin.Bottom : 0;
        var lift = floor - Math.Min(hf.y, hf.footerInkBottom);
        if (lift <= 0 || hf.page.ContentStreamCount <= bandContentStart) return;
        hf.page.InsertContentStreamAt(bandContentStart, System.Text.Encoding.ASCII.GetBytes(
            "q 1 0 0 1 0 " + lift.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " cm\n"));
        hf.page.AddContentStream(System.Text.Encoding.ASCII.GetBytes("Q\n"));
    }
}
