using System.Globalization;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public partial class TextFragment
{
    /// <summary>How far, in points, the fragment's position may stand outside a clip box and still be in it.</summary>
    private const double ClipContainTolerancePt = 0.5;

    /// <summary>How much of the new text, in points, may stand past a clip's edge before the clip is widened.</summary>
    private const double ClipFitSlackPt = 0.25;

    /// <summary>The room, in points, a widened clip leaves past the end of the new text.</summary>
    private const double ClipRoomPt = 0.75;

    /// <summary>How far, in points, a clip's right side may stand from the end of a text and still be fitted to it.</summary>
    private const double FittedClipTolerancePt = 1.0;

    /// <summary>How far two coordinates of a clip path may differ and still be one edge, in user units.</summary>
    private const double ClipEdgeTolerance = 1e-4;

    /// <summary>The corners of a box; a path may state the first one again to close it.</summary>
    private const int BoxCorners = 4;

    /// <summary>One coordinate a clip path states: its value and where its number stands in the content.</summary>
    private readonly record struct PathNumber(double Value, int Start, int End);

    /// <summary>A path operator of a clip box: an <c>re</c> (x, y, width, height) or a corner (x, y).</summary>
    private readonly record struct PathStep(bool Rectangle, PathNumber X, PathNumber Y, PathNumber Width, PathNumber Height);

    /// <summary>Widen every clip box that contains the point (x, y) but is too narrow for
    /// <paramref name="neededWidth"/> of text starting at x: a box given as a rectangle (<c>re</c>) or as a
    /// closed path of four corners (<c>m l l l h</c>), followed by <c>W</c>/<c>W*</c>, under whatever scaling
    /// or mirroring matrix the content sets for it. Used by <see cref="Text"/> under
    /// <see cref="TextEditOptions.ClippingPathsProcessingMode.Expand"/>; with <paramref name="fittedTo"/> - where
    /// the text ended before the edit - only a clip that ended there, the old text's own box, is widened.
    /// The numbers are rewritten in the content's bytes: the page's operators are not read into objects, which a
    /// later edit of the same bytes would leave behind.</summary>
    private static void ExpandTightClipsAround(Page page, double x, double y, double neededWidth,
        double? fittedTo = null)
    {
        if (page.GetContentStreamBytes() is not { Length: > 0 } content) return;
        var edits = new List<(int Start, int End, double Value)>();
        var lexer = new PdfLexer(content);
        var saved = new Stack<double[]>();
        double[] ctm = [1, 0, 0, 1, 0, 0];
        var numbers = new List<PathNumber>();
        var path = new List<PathStep>();
        var pathIsBox = true;
        try
        {
            while (true)
            {
                var token = lexer.NextToken();
                if (token.Kind == TokenKind.Eof) break;
                if (token.Kind is TokenKind.Integer or TokenKind.Real)
                {
                    numbers.Add(new PathNumber(token.Kind == TokenKind.Integer ? token.IntValue : token.RealValue,
                        (int)token.Position, (int)lexer.Position));
                    continue;
                }
                if (token.Kind != TokenKind.Keyword) { numbers.Clear(); continue; }
                var keepPath = false;
                switch (token.StringValue)
                {
                    case "m" or "l" when numbers.Count == 2:
                        if (token.StringValue == "m" && path.Count > 0) pathIsBox = false;
                        path.Add(new PathStep(false, numbers[0], numbers[1], default, default));
                        keepPath = true;
                        break;
                    case "re" when numbers.Count == 4:
                        path.Add(new PathStep(true, numbers[0], numbers[1], numbers[2], numbers[3]));
                        keepPath = true;
                        break;
                    case "h":
                        keepPath = true;
                        break;
                    case "W" or "W*":
                        // (the path lives on until it is painted or ended, so it is kept here)
                        if (pathIsBox) CollectClipEdits(path, ctm, x, y, neededWidth, fittedTo, edits);
                        keepPath = true;
                        break;
                    case "q": saved.Push(ctm); break;
                    case "Q": if (saved.Count > 0) ctm = saved.Pop(); break;
                    case "cm" when numbers.Count == 6:
                        ctm = RunWalk.Multiply([numbers[0].Value, numbers[1].Value, numbers[2].Value, numbers[3].Value, numbers[4].Value, numbers[5].Value], ctm);
                        break;
                    case "BI": TextReplacer.SkipInlineImage(lexer); break;
                }
                if (!keepPath) { path.Clear(); pathIsBox = true; }
                numbers.Clear();
            }
        }
        catch { return; } // content that does not lex is left as it is
        if (edits.Count == 0) return;
        page.SetContentStream(Rewritten(content, edits));
    }

    /// <summary>The content with each edited number written anew, the rest byte for byte.</summary>
    private static byte[] Rewritten(byte[] content, List<(int Start, int End, double Value)> edits)
    {
        var output = new MemoryStream(content.Length + edits.Count * 8);
        var at = 0;
        foreach (var (start, end, value) in edits.OrderBy(e => e.Start))
        {
            if (start < at) continue; // (a number named twice keeps its first edit)
            output.Write(content, at, start - at);
            var text = System.Text.Encoding.ASCII.GetBytes(Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture));
            output.Write(text, 0, text.Length);
            at = end;
        }
        output.Write(content, at, content.Length - at);
        return output.ToArray();
    }

    /// <summary>Notes the numbers to rewrite so that the right edge of the clip box <paramref name="path"/> draws
    /// moves out to the end of the new text, when the box holds the text's start and ends short of its end. Only
    /// an upright box under an unturned matrix has such an edge.</summary>
    private static void CollectClipEdits(List<PathStep> path, double[] ctm, double x, double y, double neededWidth,
        double? fittedTo, List<(int Start, int End, double Value)> edits)
    {
        if (Math.Abs(ctm[1]) > ClipEdgeTolerance || Math.Abs(ctm[2]) > ClipEdgeTolerance
            || Math.Abs(ctm[0]) < double.Epsilon || ClipBoxOf(path) is not { } box)
            return;
        double x0 = box.MinX * ctm[0] + ctm[4], x1 = box.MaxX * ctm[0] + ctm[4];
        double y0 = box.MinY * ctm[3] + ctm[5], y1 = box.MaxY * ctm[3] + ctm[5];
        double left = Math.Min(x0, x1), right = Math.Max(x0, x1), bottom = Math.Min(y0, y1), top = Math.Max(y0, y1);
        if (left > x + ClipContainTolerancePt || right < x - ClipContainTolerancePt
            || bottom > y + ClipContainTolerancePt || top < y - ClipContainTolerancePt
            || right >= x + neededWidth - ClipFitSlackPt)
            return;
        if (fittedTo is { } oldEnd && Math.Abs(right - oldEnd) > FittedClipTolerancePt) return;
        // The page's right edge is the box's larger x under a matrix that keeps direction, its smaller
        // under one that mirrors.
        var oldEdge = ctm[0] > 0 ? box.MaxX : box.MinX;
        var newEdge = (x + neededWidth + ClipRoomPt - ctm[4]) / ctm[0];
        foreach (var step in path)
        {
            if (!step.Rectangle)
            {
                if (Math.Abs(step.X.Value - oldEdge) < ClipEdgeTolerance) edits.Add((step.X.Start, step.X.End, newEdge));
            }
            else if (Math.Abs(step.X.Value + step.Width.Value - oldEdge) < ClipEdgeTolerance)
                edits.Add((step.Width.Start, step.Width.End, newEdge - step.X.Value));
            else if (Math.Abs(step.X.Value - oldEdge) < ClipEdgeTolerance)
            {
                edits.Add((step.Width.Start, step.Width.End, step.Width.Value + step.X.Value - newEdge));
                edits.Add((step.X.Start, step.X.End, newEdge));
            }
        }
    }

    /// <summary>The box a clip path draws, in user space: one rectangle, or one subpath whose corners stand on
    /// two verticals and two horizontals. Null for any other path.</summary>
    private static (double MinX, double MinY, double MaxX, double MaxY)? ClipBoxOf(List<PathStep> path)
    {
        if (path.Count == 1 && path[0].Rectangle)
        {
            var re = path[0];
            return (Math.Min(re.X.Value, re.X.Value + re.Width.Value), Math.Min(re.Y.Value, re.Y.Value + re.Height.Value),
                Math.Max(re.X.Value, re.X.Value + re.Width.Value), Math.Max(re.Y.Value, re.Y.Value + re.Height.Value));
        }
        if (path.Count is not (BoxCorners or BoxCorners + 1) || path.Any(step => step.Rectangle)) return null;
        double minX = path.Min(c => c.X.Value), maxX = path.Max(c => c.X.Value), minY = path.Min(c => c.Y.Value), maxY = path.Max(c => c.Y.Value);
        if (maxX - minX < ClipEdgeTolerance || maxY - minY < ClipEdgeTolerance) return null;
        foreach (var corner in path)
        {
            if (Math.Min(Math.Abs(corner.X.Value - minX), Math.Abs(corner.X.Value - maxX)) > ClipEdgeTolerance
                || Math.Min(Math.Abs(corner.Y.Value - minY), Math.Abs(corner.Y.Value - maxY)) > ClipEdgeTolerance)
                return null;
        }
        return (minX, minY, maxX, maxY);
    }
}
