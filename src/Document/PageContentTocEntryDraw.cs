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

public sealed partial class Document
{
// TOC entry helpers: the entry line wrap and the positioned text show.
    // Wrap the entry, honouring explicit line breaks in the heading
    // text (\r\n) first and width-wrapping each. Every rendered line
    // after the entry's first hangs at the prefix end plus
    // SubsequentLinesIndent, so its available width is
    // correspondingly narrower.
    private static List<(string text, double x)> WrapEntryLines(TocEntryState te)
    {
        var outLines = new List<(string, double)>();
        var firstX = te.indent + te.prefixWidth;
        var hangX = firstX + te.subIndent;
        var logical = te.entryBody.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var ll in logical)
            foreach (var w in WrapEntry(ll, te.pageNumX - 6 - (outLines.Count == 0 ? firstX : hangX), te.entrySize, te.entryFace))
                outLines.Add(outLines.Count == 0 ? (te.prefix + w, te.indent) : (w, hangX));
        return outLines;
    }

    private static void TmShow(TocEntryState te, PageLayoutState pl, double x, double y, string s)
    {
        // CJK entry text (Japanese outline titles and the like) has no
        // glyphs in the Standard-14 set — embed a script-matched CJK
        // face and show the run as CID hex.
        if (te.entryFace.Program is null && s.Length > 0 && ContainsCjkText(s))
            pl.tocCjkTtf ??= Text.CjkFallbackFont.ResolveEmbeddableBytes(s);
        var cjk = te.entryFace.Program is null && s.Length > 0 && ContainsCjkText(s) ? pl.tocCjkTtf : null;
        ShowTocRun(te.b, pl.page, te.entryFace, te.entryFontRes, te.entrySize, x, y, s, cjkTtf: cjk);
    }

    /// <summary>Emit the entry: its lines and prefix as positioned text shows, the deferred leader and page number, the link rectangle and the pending slot.</summary>
    private static void EmitTocEntry(TocEntryState te, PageLayoutState pl, Heading h, int destIdx)
    {
        te.b = new Content.ContentStreamBuilder();
        te.entryFontRes = te.entryFace.Std14 == "Helvetica"
            ? pl.fontName! : Table.RegisterFont(pl.page, te.entryFace.Std14);
        // Every entry opens with an EMPTY text show at the
        // line start (extraction reports an empty fragment before each
        // entry's text), keeping fragment counts and order stable.
        TmShow(te, pl, te.wrapped[0].x, te.entryY, string.Empty);
        te.deferFinal = te.entryLeader != Text.TabLeaderType.None
            && pl.page.TocInfo?.IsShowPageNumbers != false
            && te.fmtState?.Underline != true;
        for (var li = 0; li < te.wrapped.Count; li++)
        {
            var finalLine = li == te.wrapped.Count - 1;
            // The first line carries the auto-number as its OWN show ("1  "
            // digit + two spaces, the prefix fragment) with the
            // heading text show starting exactly at the prefix's end.
            if (li == 0 && te.prefix.Length > 0 && te.wrapped[0].text.StartsWith(te.prefix, StringComparison.Ordinal))
            {
                TmShow(te, pl, te.wrapped[0].x, te.entryY, te.prefix);
                if (!(te.deferFinal && finalLine))
                    TmShow(te, pl, te.wrapped[0].x + te.prefixWidth, te.entryY,
                        te.wrapped[0].text.Substring(te.prefix.Length));
                continue;
            }
            if (te.deferFinal && finalLine) continue;
            TmShow(te, pl, te.wrapped[li].x, te.entryY - li * te.lineH, te.wrapped[li].text);
        }

        te.lastY = te.entryY - (te.wrapped.Count - 1) * te.lineH;
        te.lastLineW = te.entryFace.Measure(te.wrapped[^1].text, te.entrySize);

        te.linkTop = te.entryY - te.descFrac * te.entrySize + te.lineH;
        te.linkRect = new Rectangle(te.indent, te.linkTop - te.wrapped.Count * te.lineH,
            te.colLeft + te.colWidth, te.linkTop);

        // Emission is deferred (see tocPending above): the leader's page
        // number must reflect the FINAL page sequence, which isn't known
        // until every entry is laid out and the continuation pages are
        // inserted. The pre-leader shows (empty + prefix + lines) are
        // final bytes already.
        pl.tocPending.Add((pl.tocSlot, te.b.Build(), te.wrapped[^1].x + te.lastLineW, te.lastY,
            te.entrySize, te.entryFace, te.entryLeader, te.rightStop,
            pl.page.TocInfo?.IsShowPageNumbers != false,
            te.fmtState?.Underline == true,
            te.prefix, te.wrapped[0].x,
            h.DestinationPage, destIdx, te.linkRect, h,
            te.deferFinal ? te.wrapped[^1].text : string.Empty, te.wrapped[^1].x));

        // The next entry (or paragraph) continues from this entry's last
        // line-box BOTTOM (baseline minus descent) — the next entry then
        // subtracts its OWN pitch, chaining rect bottoms one pitch apart.
        // Margin.Bottom resolves like Margin.Top: level format first, then
        // the heading's own margin (which can space entries 300 pt apart
        // via heading.Margin.Bottom with no FormatArray set).
    }

    /// <summary>A grouped entry that would split from its group, or one forced to a new column, moves to the next column or page first.</summary>
    private static void BreakTocEntryColumn(TocEntryState te, PageLayoutState pl, Heading h, double startY)
    {
        te.grpIdx = pl.tocEntries.FindIndex(e => ReferenceEquals(e.h, h));
        if (te.grpIdx > 0 && pl.tocColCount == 1
            && (pl.tocEntries[te.grpIdx - 1].h.Level > 0 ? pl.tocEntries[te.grpIdx - 1].h.Level : 1) != te.level)
        {
            double groupH = 0, firstTwoH = 0;
            var grpCount = 0;
            for (var gi = te.grpIdx; gi < pl.tocEntries.Count; gi++)
            {
                var gh = pl.tocEntries[gi].h;
                var gLevel = gh.Level > 0 ? gh.Level : 1;
                if (gLevel != te.level) break;
                var gText = HeadingChainText(gh);
                var gLines = 0;
                foreach (var gl in (gText ?? string.Empty)
                             .Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                    gLines += WrapEntry(gl, te.pageNumX - 6 - te.indent, te.entrySize, te.entryFace).Count;
                // An entry's footprint carries its level format's top AND
                // bottom margins — the fit rule below requires the bottom
                // margin to clear the page margin too.
                var gH = (te.fmt?.Margin?.Top ?? gh.Margin?.Top ?? 0)
                    + System.Math.Max(1, gLines) * te.lineH
                    + (te.fmt?.Margin?.Bottom ?? gh.Margin?.Bottom ?? 0);
                groupH += gH;
                grpCount++;
                if (grpCount <= 2) firstTwoH += gH;
            }
            var tocPageCapacity = pl.page.LayoutFrameHeight - pl.marginTop - pl.marginBottom;
            var tocRemaining = startY - pl.marginBottom;
            if (grpCount >= 2 && groupH <= tocPageCapacity + 0.5
                && firstTwoH > tocRemaining + 0.5)
                te.forceTocGroupBreak = true;
        }
        // Fit rule: the entry stays when its LAST line's ink bottom
        // (baseline minus the font descent) plus the entry's own
        // bottom margin clears the page bottom margin — a 45-entry
        // A4-landscape page keeps a line whose bottom lands 1 pt
        // above the margin; requiring a full
        // line height of clearance breaks one entry early.
        if (te.forceTocGroupBreak
            || te.entryY - (te.wrapped.Count - 1) * te.lineH - te.descFrac * te.entrySize - te.entryMarginBottom < pl.marginBottom)
        {
            if (pl.tocCol + 1 >= pl.tocColCount)
            {
                pl.tocSlot++;
                pl.tocCol = 0;
                // The continuation page has no title: its entry chain
                // anchors at the page's top margin cursor, first entry
                // one pitch below it (LLY = top − pitch, same rule as
                // any other line).
                pl.tocTopY = pl.page.LayoutFrameHeight - pl.marginTop;
                te.entryY = pl.tocTopY.Value
                    - (te.fmt?.Margin?.Top ?? h.Margin?.Top ?? 0)
                    - te.lineH + te.descFrac * te.entrySize;
            }
            else
            {
                pl.tocCol++;
                te.entryY = pl.tocTopY!.Value - te.lineH + te.descFrac * te.entrySize;
            }
            te.colLeft = pl.tocColLefts[pl.tocCol];
            te.colWidth = pl.tocColWidths[pl.tocCol];
            te.indent = te.colLeft + EntryIndent(te, h);
            te.rightStop = te.colLeft + te.colWidth - (te.fmt?.Margin?.Right ?? 0);
            te.pageNumX = te.rightStop - te.pageNumWidth;
            te.wrapped = WrapEntryLines(te);
        }

    }

    /// <summary>A heading's text as its segments spell it, one after another.</summary>
    private static string HeadingChainText(Heading h)
    {
        var text = new System.Text.StringBuilder();
        foreach (Text.TextSegment segment in h.Segments) text.Append(segment.Text);
        return text.ToString();
    }

    /// <summary>How far an entry stands in from its column: the level format's left margin,
    /// else the heading's own (a level-2 heading with Margin.Left 24 and no format starts 24 pt
    /// in, where it used to start at the column's edge).</summary>
    private static double EntryIndent(TocEntryState te, Heading h) => te.fmt?.Margin?.Left ?? h.Margin?.Left ?? 0;

    /// <summary>The entry's prefix, heading text, per-glyph advance from the heading's own face, page number, indent and wrapped lines.</summary>
    private static void ResolveTocEntryText(TocEntryState te, PageLayoutState pl, Heading h, int destIdx)
    {
        if (h.IsAutoSequence)
        {
            if (te.level < pl.tocCounters.Length)
            {
                pl.tocCounters[te.level]++;
                for (var k = te.level + 1; k < pl.tocCounters.Length; k++) pl.tocCounters[k] = 0;
            }
            // The section number prints for every auto-
            // sequenced heading in the heading’s OWN style: the DEFAULT
            // style is arabic ("1  Heading 1") while
            // NumberingStyle.None prints no number at all and leaves
            // the bare separator ("  Heading 1").
            // The number is followed by TWO spaces (the
            // prefix fragment is "1  " — digit plus two space glyphs).
            var parts = new List<string>();
            for (var k = 1; k <= te.level && k < pl.tocCounters.Length; k++)
                parts.Add(Heading.FormatNumber(h.Style, pl.tocCounters[k]));
            if (parts.Count > 0) te.prefix = string.Join(".", parts) + "  ";
        }
        // The entry reads the whole segment chain: Heading.Text is the first segment alone, and a
        // heading of a bold label plus a plain run listed only its label.
        te.headingText = HeadingChainText(h);
        te.entryBody = te.headingText ?? string.Empty;
        te.pageNumStr = destIdx > 0
            ? destIdx.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : string.Empty;
        te.pageNumWidth = te.entryFace.Measure(te.pageNumStr, te.entrySize);

        te.colLeft = pl.tocColLefts[pl.tocCol];
        te.colWidth = pl.tocColWidths[pl.tocCol];
        te.indent = te.colLeft + EntryIndent(te, h);
        te.rightStop = te.colLeft + te.colWidth - (te.fmt?.Margin?.Right ?? 0);
        te.pageNumX = te.rightStop - te.pageNumWidth;

        te.prefixWidth = te.entryFace.Measure(te.prefix, te.entrySize);

        te.wrapped = WrapEntryLines(te);

        te.entryMarginBottom = (te.fmt?.Margin?.Bottom ?? h.Margin?.Bottom ?? 0);
        te.forceTocGroupBreak = false;
    }

    /// <summary>The entry's face and colour, each from the first that names one: the level
    /// format, then - for a heading authored on the TOC page - the heading's own text state and
    /// its first segment's. With no font named the entry is set in the Helvetica variant of the
    /// level format's style. It used to be that Helvetica in black whatever the heading asked for
    /// (a red Courier level format, a green Times segment, a blue Times heading).</summary>
    private static TocEntryFace ResolveTocEntryFace(TocEntryState te, Heading h)
    {
        Text.TextState? seg0 = null;
#pragma warning disable S1751 // takes the first segment
        foreach (Text.TextSegment s in h.Segments) { seg0 = s.TextState; break; }
#pragma warning restore S1751
        var own = te.authored;
        var fill = te.fmtState?.ExplicitForegroundColor
            ?? (own ? h.TextState.ExplicitForegroundColor ?? seg0?.ExplicitForegroundColor : null)
            ?? Color.Black;
        var font = te.fmtState?.ExplicitFont ?? (own ? h.TextState.ExplicitFont ?? seg0?.ExplicitFont : null);
        if (font is not null && TocEntryFace.Of(font, fill) is { } face) return face;
        var style = te.fmtState is null ? 0
            : (te.fmtState.IsBold ? Text.FontStyles.Bold : 0) | (te.fmtState.IsItalic ? Text.FontStyles.Italic : 0);
        return TocEntryFace.Standard(EntryFace(style), fill);
    }

    /// <summary>The entry's format row, face, size, leader, indent, line pitch and the first baseline below the top margin.</summary>
    private static void ResolveTocEntryFormat(TocEntryState te, PageLayoutState pl, Heading h, double startY)
    {
        te.formatArray = pl.page.TocInfo!.FormatArray;
        te.entryY = startY;

        te.level = h.Level > 0 ? h.Level : 1;
        te.fmt = te.formatArray is { Length: > 0 } fa && te.level - 1 < fa.Length
            ? fa[te.level - 1] : null;
        te.fmtState = te.fmt?.TextState;
        te.segSize = null;
        te.segSpacing = 0;
        foreach (var textState in h.Segments.Select(hs => hs.TextState))
        {
            if (te.segSize is null && textState.FontSizeTouched) te.segSize = textState.FontSize;
            if (te.segSpacing == 0) te.segSpacing = textState.LineSpacing;
            if (te.segSize is not null && te.segSpacing != 0) break;
        }
        // A heading authored on the TOC page sizes its entry by its own text state after its
        // segments (a 12 pt heading lists at 12, where it listed at the 10 pt default).
        te.entrySize = te.fmtState is { FontSizeTouched: true } fts
            ? (double)fts.FontSize
            : te.segSize ?? (te.authored ? h.TextState.ExplicitFontSize : null) ?? DefaultTocEntrySize;
        te.entryFace = ResolveTocEntryFace(te, h);
        // Text the Standard-14 face cannot encode is set in an installed face that covers it, not in question
        // marks (an ideograph has its own fallback at the show).
        if (te.entryFace.Program is null && !ContainsCjkText(h.Text)
            && Text.FontRepository.SubstituteForUnencodableStandard14Text(h.Text, null, te.entryFace.Std14) is { TtfData: { Length: > 0 } cover } substitute
            && TocEntryFace.OfProgram(cover, substitute.FontName, te.entryFace.Fill) is { } covering)
            te.entryFace = covering;
        te.entryLeader = te.fmt?.LineDash
            ?? pl.page.TocInfo?.LineDash ?? Text.TabLeaderType.Dot;
        te.subIndent = (double)(te.fmt?.SubsequentLinesIndent ?? 0);
        if (te.fmtState is { } fmtTs && fmtTs.LineSpacing != 0) te.lineSpacing = (double)fmtTs.LineSpacing;
        else if (te.segSpacing != 0) te.lineSpacing = te.segSpacing;
        else te.lineSpacing = (double)h.TextState.LineSpacing;
        te.lineH = te.entrySize + te.lineSpacing;
        te.descFrac = -Text.Standard14Fonts.GetDescent("Helvetica") / 1000.0;
        // The level format's (or heading's) Margin.Top is leading reserved
        // ABOVE the entry — every entry (the first
        // included) is pushed down by it, so consecutive entries sit lineH + Top apart.
        te.entryY -= te.fmt?.Margin?.Top ?? h.Margin?.Top ?? 0;
        te.entryY -= te.lineH - te.descFrac * te.entrySize;
        te.prefix = string.Empty;
    }
}
