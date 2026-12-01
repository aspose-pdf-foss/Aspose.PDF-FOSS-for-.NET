using Aspose.Pdf.Core;
using Aspose.Pdf.Functions;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Annotations;

/// <summary>
/// Base class for the text-markup annotations (Highlight, Underline, StrikeOut,
/// Squiggly) — those whose geometry is a set of QuadPoints over page text. Adds
/// the ability to recover the text the markup covers.
/// </summary>
public partial class TextMarkupAnnotation : MarkupAnnotation
{
    internal TextMarkupAnnotation(PdfDictionary dict, PdfReader reader) : base(dict, reader) { }
    protected TextMarkupAnnotation(Page page, Rectangle rect) : base(page, rect) { }
    protected TextMarkupAnnotation(Document document, Rectangle rect) : base(document, rect) { }
    /// <summary>Document-bound ctor (added to a page later).</summary>
    public TextMarkupAnnotation(Document document) : base(document) { }

    /// <summary>The text covered by this annotation's QuadPoints, with the text of
    /// each quad (each highlighted line) separated by <see cref="System.Environment.NewLine"/>.</summary>
    public string GetMarkedText()
    {
        if (Page is not { } page || QuadPoints is not { Length: >= 4 } quadPoints)
            return string.Empty;
        var quads = QuadsInExtractionSpace(page, quadPoints);
        var fragments = AbsorbFragments(page);
        var pieces = new System.Collections.Generic.List<(double midY, double minX, double maxX, string text)>();
        for (var i = 0; i + 3 < quads.Length; i += 4)
        {
            var (minX, minY, maxX, maxY) = QuadBounds(quads, i);
            var sb = new System.Text.StringBuilder();
            foreach (var f in fragments)
                CollectChars(f, minX, minY, maxX, maxY, sb);
            pieces.Add(((minY + maxY) / 2.0, minX, maxX, sb.ToString()));
        }

        // Reading order, whatever order the quads are stored in: column by column, the
        // lines of a column top down, and the quads that share a line joined left to right.
        var parts = new System.Collections.Generic.List<string>();
        foreach (var column in MarkedColumns(pieces, MarkedLineTolerance))
        {
            column.Sort((a, b) => b.midY.CompareTo(a.midY));
            for (var start = 0; start < column.Count;)
            {
                var end = start + 1;
                while (end < column.Count && System.Math.Abs(column[start].midY - column[end].midY) <= MarkedLineTolerance) end++;
                parts.Add(JoinMarkedLine(column.GetRange(start, end - start)));
                start = end;
            }
        }
        return string.Join(System.Environment.NewLine, parts);
    }

    /// <summary>How far apart, in points, the vertical centres of two quads of one line may lie.</summary>
    private const double MarkedLineTolerance = 6.0;

    /// <summary>The gap between two quads of a line, in points, from which they are separate words.</summary>
    private const double MarkedWordGap = 1.5;

    /// <summary>The text of the quads of one line, left to right, a space between two that
    /// stand apart and none between two that touch (a hyphen, a superscript).</summary>
    private static string JoinMarkedLine(System.Collections.Generic.List<(double midY, double minX, double maxX, string text)> line)
    {
        line.Sort((a, b) => a.minX.CompareTo(b.minX));
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < line.Count; i++)
        {
            if (i > 0 && line[i].minX - line[i - 1].maxX > MarkedWordGap && sb.Length > 0
                && !char.IsWhiteSpace(sb[sb.Length - 1]) && line[i].text.Length > 0 && !char.IsWhiteSpace(line[i].text[0]))
                sb.Append(' ');
            sb.Append(line[i].text);
        }
        return sb.ToString();
    }

    /// <summary>The page text fragments covered by this annotation's QuadPoints —
    /// one clipped fragment per source fragment that each quad overlaps.</summary>
    public Aspose.Pdf.Text.TextFragmentCollection GetMarkedTextFragments()
    {
        var mt = new MarkedTextState();
        mt.result = new Aspose.Pdf.Text.TextFragmentCollection();
        if (Page is not { } page || QuadPoints is not { Length: >= 4 } quadPoints)
            return mt.result;
        var quads = QuadsInExtractionSpace(page, quadPoints);
        mt.fragments = AbsorbFragments(page);

        mt.boxes = new System.Collections.Generic.List<(double minX, double minY, double maxX, double maxY)>();
        for (var i = 0; i + 3 < quads.Length; i += 4) mt.boxes.Add(QuadBounds(quads, i));
        if (mt.boxes.Count == 0) return mt.result;

        mt.grazeTolerance = 0.1;
        mt.groups = new System.Collections.Generic.Dictionary<(int q, int fi),
            System.Collections.Generic.List<(char ch, double cx)>>();
        mt.order = new System.Collections.Generic.List<(int q, int fi)>();
        mt.fi = 0;
        foreach (var f in mt.fragments)
        {
            MatchFragmentToQuads(mt, f);
        }

        mt.pieces = new System.Collections.Generic.List<(double midY, double minX, double maxX, string text)>();
        mt.rightMargin = double.MinValue;
        foreach (var key in mt.order)
        {
            CollectMarkedLineKey(mt, key);
        }
        if (mt.pieces.Count == 0) return mt.result;

        // A highlight that runs from the foot of one column into the head of the next is
        // read column by column, left to right; within a column the lines read top down.
        mt.lineTol = MarkedLineTolerance;
        var all = mt.pieces;
        foreach (var column in MarkedColumns(all, mt.lineTol))
        {
            mt.pieces = column;
            EmitMarkedColumn(mt);
        }
        mt.pieces = all;
        return mt.result;
    }

    /// <summary>Emit one column's pieces in reading order: grouped into lines by vertical
    /// centre (top first), each line left to right - /QuadPoints order need not be the visual order.</summary>
    private static void EmitMarkedColumn(MarkedTextState mt)
    {
        mt.pieces.Sort((a, b) => b.midY.CompareTo(a.midY));
        mt.lines = new System.Collections.Generic.List<System.Collections.Generic.List<(double midY, double minX, double maxX, string text)>>();
        mt.rightMargin = double.MinValue;
        foreach (var p in mt.pieces)
        {
            if (p.maxX > mt.rightMargin) mt.rightMargin = p.maxX;
            if (mt.lines.Count > 0 && System.Math.Abs(mt.lines[^1][0].midY - p.midY) <= mt.lineTol)
                mt.lines[^1].Add(p);
            else
                mt.lines.Add(new System.Collections.Generic.List<(double, double, double, string)> { p });
        }

        for (var li = 0; li < mt.lines.Count; li++)
        {
            EmitMarkedLine(mt, li);
        }
    }

    /// <summary>The pieces split into text columns, left to right: sets of pieces whose
    /// horizontal spans do not meet. Two lines of one column never part this way unless
    /// the highlight is exactly the tail of one line and the head of the next, so the
    /// split is taken only when some set holds more than one line; otherwise all the
    /// pieces are one column.</summary>
    private static System.Collections.Generic.List<System.Collections.Generic.List<(double midY, double minX, double maxX, string text)>> MarkedColumns(
        System.Collections.Generic.List<(double midY, double minX, double maxX, string text)> pieces, double lineTol)
    {
        var byLeft = new System.Collections.Generic.List<(double midY, double minX, double maxX, string text)>(pieces);
        byLeft.Sort((a, b) => a.minX.CompareTo(b.minX));
        var columns = new System.Collections.Generic.List<System.Collections.Generic.List<(double midY, double minX, double maxX, string text)>>();
        var right = double.MinValue;
        var severalLines = false;
        foreach (var p in byLeft)
        {
            if (columns.Count == 0 || p.minX > right)
            {
                columns.Add(new System.Collections.Generic.List<(double, double, double, string)>());
                right = p.maxX;
            }
            var column = columns[^1];
            if (column.Count > 0 && System.Math.Abs(column[0].midY - p.midY) > lineTol) severalLines = true;
            column.Add(p);
            if (p.maxX > right) right = p.maxX;
        }
        if (columns.Count > 1 && severalLines) return columns;
        return new System.Collections.Generic.List<System.Collections.Generic.List<(double midY, double minX, double maxX, string text)>> { pieces };
    }

    private static System.Collections.Generic.List<Aspose.Pdf.Text.TextFragment> AbsorbFragments(Page page)
    {
        var absorber = new Aspose.Pdf.Text.TextFragmentAbsorber();
        page.Accept(absorber);
        var list = new System.Collections.Generic.List<Aspose.Pdf.Text.TextFragment>();
        foreach (Aspose.Pdf.Text.TextFragment f in absorber.TextFragments) list.Add(f);
        return list;
    }

    /// <summary>The quad points in the space the absorbed fragments are measured in: the
    /// annotation stores them in the page's user space, while the absorber reports its
    /// rectangles on the page as it is viewed, so under a /Rotate they must turn with it
    /// before they can select characters.</summary>
    private static Point[] QuadsInExtractionSpace(Page page, Point[] quads)
    {
        var rotated = new Point[quads.Length];
        for (var i = 0; i < quads.Length; i++)
            rotated[i] = Aspose.Pdf.Text.TextFragmentAbsorber.ToExtractionSpace(page, quads[i]);
        return rotated;
    }

    private static (double minX, double minY, double maxX, double maxY) QuadBounds(Point[] q, int i)
    {
        double minX = Math.Min(Math.Min(q[i].X, q[i + 1].X), Math.Min(q[i + 2].X, q[i + 3].X));
        double maxX = Math.Max(Math.Max(q[i].X, q[i + 1].X), Math.Max(q[i + 2].X, q[i + 3].X));
        double minY = Math.Min(Math.Min(q[i].Y, q[i + 1].Y), Math.Min(q[i + 2].Y, q[i + 3].Y));
        double maxY = Math.Max(Math.Max(q[i].Y, q[i + 1].Y), Math.Max(q[i + 2].Y, q[i + 3].Y));
        return (minX, minY, maxX, maxY);
    }

    /// <summary>Append the characters of <paramref name="fragment"/> that the quad
    /// box covers to <paramref name="sb"/>. A character counts as marked when its
    /// glyph box overlaps the quad's X range by more than a small grazing tolerance
    /// (so a glyph that only just touches the boundary is excluded) and its vertical
    /// centre is within the quad's Y band.</summary>
    private static void CollectChars(Aspose.Pdf.Text.TextFragment fragment,
        double minX, double minY, double maxX, double maxY, System.Text.StringBuilder sb)
    {
        const double grazeTolerance = 0.1; // points: ignore sub-0.1pt boundary overlaps
        foreach (Aspose.Pdf.Text.TextSegment seg in fragment.Segments)
        {
            var chars = seg.Characters;
            var text = seg.Text ?? string.Empty;
            for (var c = 1; c <= chars.Count && c <= text.Length; c++)
            {
                var r = chars[c].Rectangle;
                var overlapX = Math.Min(r.URX, maxX) - Math.Max(r.LLX, minX);
                var cy = (r.LLY + r.URY) / 2.0;
                if (overlapX > grazeTolerance && cy >= minY - 2 && cy <= maxY + 2)
                    sb.Append(text[c - 1]);
            }
        }
    }
}
