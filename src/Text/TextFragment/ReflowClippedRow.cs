
using Aspose.Pdf.Operators;

namespace Aspose.Pdf.Text;

public partial class TextFragment
{
    /// <summary>A row's own clip is taken for its line pitch while it stands within this many ems of the font size.</summary>
    private const double RowPitchMaxEm = 1.5;
    /// <summary>The line pitch of a row whose clip says nothing usable, in ems.</summary>
    private const double RowDefaultPitchEm = 1.2;
    /// <summary>A filled rectangle no taller than this share of the font size, just under the baseline, is the line's underline.</summary>
    private const double RowUnderlineMaxEm = 0.15;
    /// <summary>How far under the baseline an underline may stand, in ems.</summary>
    private const double RowUnderlineReachEm = 0.35;
    /// <summary>Slack in comparing a row's edges with what stands at them, in points.</summary>
    private const double RowEdgeTolerancePt = 0.5;

    /// <summary>A line of text drawn alone inside its own clip - <c>q x y w h re W n ... Q</c>, the way a table
    /// cell of one line is written.</summary>
    private sealed class ClippedRow
    {
        public int Open;
        public int Close;
        public Re Clip = null!;
        public SetTextMatrix? Seat;
        public Re? Underline;
        public int UnderlineFill;
        public int Shows;
        public bool Plain = true;
    }

    /// <summary>The clipped row whose clip holds the point, read off the page's operators (positions 1-based).</summary>
    private static ClippedRow? FindClippedRow(OperatorCollection ops, double x, double y, double fs)
    {
        var transformed = new System.Collections.Generic.Stack<bool>();
        var moved = false;
        for (var i = 1; i + 2 <= ops.Count; i++)
        {
            var op = ops[i];
            if (op is GRestore) { if (transformed.Count > 0) moved = transformed.Pop(); continue; }
            if (op is ConcatenateMatrix) { moved = true; continue; }
            if (op is not GSave) continue;
            transformed.Push(moved);
            if (moved || ops[i + 1] is not Re clip || ops[i + 2] is not (Clip or EOClip)) continue;
            if (x < clip.X - RowEdgeTolerancePt || x > clip.X + clip.Width || y < clip.Y - RowEdgeTolerancePt || y > clip.Y + clip.Height)
                continue;
            var row = new ClippedRow { Open = i, Clip = clip };
            var depth = 1;
            for (var j = i + 3; j <= ops.Count && depth > 0; j++)
            {
                switch (ops[j])
                {
                    case GSave: depth++; break;
                    case GRestore: if (--depth == 0) row.Close = j; break;
                    case TextShowOperator: row.Shows++; break;
                    case SetTextMatrix tm when row.Seat is null && tm.A == 1 && tm.B == 0 && tm.C == 0 && tm.D == 1: row.Seat = tm; break;
                    case SetTextMatrix or MoveTextPosition or MoveTextPositionSetLeading or MoveToNextLine or ConcatenateMatrix: row.Plain = false; break;
                    case Re r when row.Seat is { } seat && r.Height <= fs * RowUnderlineMaxEm && r.Y <= seat.F && r.Y >= seat.F - fs * RowUnderlineReachEm
                        && Math.Abs(r.X - seat.E) <= 2 * RowEdgeTolerancePt && j < ops.Count && ops[j + 1] is Fill or EOFill or ObsoleteFill:
                        row.Underline = r; row.UnderlineFill = j + 1; break;
                }
            }
            return row.Close > 0 ? row : null;
        }
        return null;
    }

    /// <summary>A replacement too wide for a line that stands alone in its own clip - a one-line table cell - is
    /// wrapped inside that clip's width: the clip grows down by the lines added, the line's underline is drawn
    /// under each of them, and everything under the row - the rows below with their clips and rules, and the
    /// page's annotations - moves down by as much, so the rows keep their order and nothing is cut off.</summary>
    private bool TryReflowClippedRow(Page page, Position myPos, Font myFont, string oldText, string newText)
    {
        var fs = TextState.FontSize;
        var ops = page.Contents;
        ops.EnsureMaterialized();
        var probeX = (_rectangle?.LLX ?? myPos.XIndent) + RowEdgeTolerancePt;
        if (FindClippedRow(ops, probeX, myPos.YIndent, fs) is not { Seat: { } seat, Shows: 1, Plain: true } row) return false;
        var clipBox = (X: row.Clip.X, Y: row.Clip.Y, Right: row.Clip.X + row.Clip.Width, Top: row.Clip.Y + row.Clip.Height);
        var inset = seat.E - clipBox.X;
        var width = clipBox.Right - inset - seat.E;
        if (inset < 0 || width < fs) return false;

        var absorber = new TextFragmentAbsorber(".+", new TextSearchOptions(true))
        { TextReplaceOptions = new TextReplaceOptions(TextReplaceOptions.ReplaceAdjustment.None) };
        page.Accept(absorber);
        TextFragment? line = null;
        foreach (TextFragment f in absorber.TextFragments)
        {
            if (string.IsNullOrWhiteSpace(f.Text) || f.PositionOrNull is not { } p) continue;
            if (p.XIndent < clipBox.X - RowEdgeTolerancePt || p.XIndent > clipBox.Right || p.YIndent < clipBox.Y - RowEdgeTolerancePt || p.YIndent > clipBox.Top) continue;
            if (line is not null) return false;
            line = f;
        }
        if (line is null || line.Text.Trim() != oldText.Trim()) return false;

        var font = line.TextState.Font ?? myFont;
        var face = ResolveSubstituteFace(font, newText);
        var measure = face is null ? null : Standard14Measurer(face);
        var lines = WrapToWidth(newText, font, fs, width, measure: measure is null ? null : t => measure(t, fs));
        if (lines.Count < 2) return false;

        var pitch = clipBox.Top - clipBox.Y;
        if (pitch < fs || pitch > fs * RowPitchMaxEm) pitch = fs * RowDefaultPitchEm;
        var extra = (lines.Count - 1) * pitch;
        var anchor = line.PositionOrNull!.YIndent;
        if (face is not null && (line.BaselinePosition ?? line.PositionOrNull) is { } bp) anchor = bp.YIndent;
        try { line.Text = string.Empty; } catch { return false; }
        page.ResetContentsCache();

        var widths = new double[lines.Count];
        for (var i = 0; i < lines.Count; i++)
            widths[i] = measure is not null ? measure(lines[i].TrimEnd(), fs) : MeasureOrEstimate(font, lines[i].TrimEnd(), fs, false);
        GrowClippedRow(page, clipBox.X + inset + RowEdgeTolerancePt, seat.F, fs, extra, pitch, widths);

        var tb = new TextBuilder(page) { SeatsInPageSpace = true };
        for (var i = 0; i < lines.Count; i++)
        {
            var frag = new TextFragment(lines[i]);
            frag.TextState.Font = font;
            if (!string.IsNullOrEmpty(line.TextState.FontName ?? TextState.FontName)) frag.TextState.FontName = line.TextState.FontName ?? TextState.FontName;
            frag.TextState.FontSize = fs;
            if (TextState.ForegroundColor is { } fg) frag.TextState.ForegroundColor = fg;
            if (face is not null)
            {
                frag.TextState.Std14FaceOverride = face;
                frag.TextState.EmitStandard14Descriptor = true;
            }
            frag.SetPositionModel(new Position(seat.E, anchor - i * pitch));
            tb.AppendText(frag);
        }
        page.ResetContentsCache();
        MoveAnnotationsUnderRow(page, clipBox, extra, seat.E + widths.Max());
        return true;
    }

    /// <summary>Grow the row's clip down by <paramref name="extra"/>, underline each of its lines and move what
    /// stands under the row down.</summary>
    private static void GrowClippedRow(Page page, double x, double y, double fs, double extra, double pitch, double[] widths)
    {
        var ops = page.Contents;
        ops.EnsureMaterialized();
        if (FindClippedRow(ops, x, y, fs) is not { } row) return;
        ShiftContentUnder(ops, row, row.Clip.Y, extra);
        row.Clip.Y -= extra;
        row.Clip.Height += extra;
        if (row.Underline is { } rule)
        {
            rule.Width = widths[0];
            // (Insert counts from 0: position k puts the operator after the k-th)
            var at = row.UnderlineFill;
            for (var i = 1; i < widths.Length; i++)
            {
                ops.Insert(at++, new Re(rule.X, rule.Y - i * pitch, widths[i], rule.Height));
                ops.Insert(at++, ops[row.UnderlineFill] is EOFill ? new EOFill() : new Fill());
            }
        }
        ops.FlushToPage();
    }

    /// <summary>Move what the page draws under <paramref name="floor"/> down by <paramref name="extra"/>: text by
    /// its seat, rectangles and path points by their coordinates - a rectangle or a line that crosses the floor
    /// is stretched over the gap - and a transformed group by its matrix. The row itself stays.</summary>
    private static void ShiftContentUnder(OperatorCollection ops, ClippedRow row, double floor, double extra)
    {
        var transformed = new System.Collections.Generic.Stack<bool>();
        bool moved = false, lineShifted = false;
        double lineY = 0;
        var edge = floor + RowEdgeTolerancePt;
        double Under(double v) => v <= edge ? v - extra : v;
        for (var k = 1; k <= ops.Count; k++)
        {
            if (k == row.Open) { k = row.Close; continue; }
            var op = ops[k];
            if (op is GSave) { transformed.Push(moved); continue; }
            if (op is GRestore) { if (transformed.Count > 0) moved = transformed.Pop(); continue; }
            if (moved) continue;
            switch (op)
            {
                case ConcatenateMatrix cm:
                    var m = cm.Matrix;
                    if (m.F + Math.Max(m.D, 0) <= edge) cm.Matrix = new Matrix(m.A, m.B, m.C, m.D, m.E, m.F - extra);
                    moved = true;
                    break;
                case BT: lineY = 0; lineShifted = false; break;
                case SetTextMatrix tm:
                    lineY = tm.F;
                    lineShifted = tm.F < floor;
                    if (lineShifted) ops[k] = new SetTextMatrix(tm.A, tm.B, tm.C, tm.D, tm.E, tm.F - extra);
                    break;
                case MoveTextPosition td: td.Y += LineStep(ref lineY, ref lineShifted, td.Y, floor, extra); break;
                case MoveTextPositionSetLeading tl: tl.Y += LineStep(ref lineY, ref lineShifted, tl.Y, floor, extra); break;
                case Re r:
                    double bottom = Math.Min(r.Y, r.Y + r.Height), top = Math.Max(r.Y, r.Y + r.Height);
                    if (top <= edge) r.Y -= extra;
                    else if (bottom < floor - RowEdgeTolerancePt && r.Height >= 0) { r.Y -= extra; r.Height += extra; }
                    else if (bottom < floor - RowEdgeTolerancePt) r.Height -= extra;
                    break;
                case MoveTo mt: mt.Y = Under(mt.Y); break;
                case LineTo lt: lt.Y = Under(lt.Y); break;
                case CurveTo c: c.Y1 = Under(c.Y1); c.Y2 = Under(c.Y2); c.Y3 = Under(c.Y3); break;
            }
        }
    }

    /// <summary>What a relative text move must add so that a line under the floor stands lower by
    /// <paramref name="extra"/> and one above it does not.</summary>
    private static double LineStep(ref double lineY, ref bool shifted, double step, double floor, double extra)
    {
        lineY += step;
        var under = lineY < floor;
        if (under == shifted) return 0;
        shifted = under;
        return under ? -extra : extra;
    }

    /// <summary>The annotations under the row move down with what they mark; the row's own grow over its new lines.</summary>
    private static void MoveAnnotationsUnderRow(Page page, (double X, double Y, double Right, double Top) clip, double extra, double lineRight)
    {
        foreach (Aspose.Pdf.Annotations.Annotation annot in page.Annotations)
        {
            if (annot.Rect is not { } r) continue;
            if (r.URY <= clip.Y + RowEdgeTolerancePt)
                annot.Rect = new Rectangle(r.LLX, r.LLY - extra, r.URX, r.URY - extra);
            else if (r.LLY >= clip.Y - RowEdgeTolerancePt && r.LLY < clip.Top && r.LLX < clip.Right && r.URX > clip.X)
                annot.Rect = new Rectangle(r.LLX, r.LLY - extra, Math.Max(r.URX, Math.Min(lineRight, clip.Right)), r.URY);
        }
    }
}
