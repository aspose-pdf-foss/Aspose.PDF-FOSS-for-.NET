using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TableAbsorber
{
    /// <summary>How far outside a swept band, in points, text and rules still count as touching it.</summary>
    internal const double SweepReach = 10.0;

    /// <summary>How far outside a table's rectangle, in points, its own borders may stand: a
    /// caption or a note set close to the table is no part of it.</summary>
    internal const double TableEdgeReach = 1.0;

    internal static void RemoveTableContent(Page page, Rectangle tableRect, bool wholeBlocksOnly = false, bool textOnly = false, bool decorationOnly = false,
        double reach = SweepReach)
    {
        var reader = page.Reader;
        var contentStreams = GetContentStreams(page.Dict, reader);
        if (contentStreams.Count == 0) return;
        using var combined = new MemoryStream();
        foreach (var cs in contentStreams)
        {
            if (combined.Length > 0) combined.WriteByte((byte)'\n');
            combined.Write(cs);
        }
        var allBytes = combined.ToArray();
        var filtered = FilterContentStream(allBytes, tableRect, page, wholeBlocksOnly, textOnly, decorationOnly, reach);
        page.SetContentStream(filtered);
    }

    /// <summary>How many forms deep a removal follows the forms a stream draws.</summary>
    private const int MaxFormDepth = 4;

    /// <summary>A form the stream draws (<c>Do</c>) may hold the table, or part of it: its own
    /// content is filtered the same way, under the matrix the form is drawn with, and
    /// written back to the form when anything in it fell inside the rectangle. An image,
    /// or a name the resources do not hold, is left as it is.</summary>
    private static void FilterDrawnForm(ContentFilterState cf)
    {
        if (cf.formDepth >= MaxFormDepth || cf.xobjects is null) return;
        if (cf.operands.Count == 0 || cf.operands[cf.operands.Count - 1] is not PdfName name) return;
        if (cf.reader.Resolve(cf.xobjects.Get(name.Value)) is not PdfStream form || form.Dict.GetName("Subtype") != "Form") return;

        var (a, b, c, d, e, f) = (1.0, 0.0, 0.0, 1.0, 0.0, 0.0);
        if (cf.reader.Resolve(form.Dict.Get("Matrix")) is PdfArray { Count: >= 6 } m)
            (a, b, c, d, e, f) = (Num(m[0]), Num(m[1]), Num(m[2]), Num(m[3]), Num(m[4]), Num(m[5]));
        var start = (a * cf.ctmA + b * cf.ctmC, a * cf.ctmB + b * cf.ctmD, c * cf.ctmA + d * cf.ctmC, c * cf.ctmB + d * cf.ctmD,
            e * cf.ctmA + f * cf.ctmC + cf.ctmE, e * cf.ctmB + f * cf.ctmD + cf.ctmF);
        var inner = new ContentFilterState
        {
            xobjects = cf.reader.ResolveDict(cf.reader.ResolveDict(form.Dict.Get("Resources"))?.Get("XObject")) ?? cf.xobjects,
            reader = cf.reader, formDepth = cf.formDepth + 1,
            tableRect = cf.tableRect, wholeBlocksOnly = cf.wholeBlocksOnly, textOnly = cf.textOnly, decorationOnly = cf.decorationOnly,
            reach = cf.reach,
        };
        var content = cf.reader.DecodeStream(form);
        var filtered = FilterContentStream(content, inner, start);
        if (ReferenceEquals(filtered, content)) return;
        form.Dict.Remove("Filter");
        form.Dict.Remove("DecodeParms");
        form.ReplaceData(filtered);
        if (form.ObjectNumber > 0) cf.reader.OwnerDocument?.MarkDirty(form.ObjectNumber, form);
    }

    /// <summary>
    /// Removes graphics and text from the content stream that fall inside <paramref name="tableRect"/>.
    /// Walks the stream token-by-token, tracking the current transformation matrix (CTM) and
    /// text matrix so that path/text coordinates can be mapped to page space. Any path or BT…ET
    /// block whose transformed points lie inside the table rectangle is stripped out.
    /// </summary>
    private static byte[] FilterContentStream(byte[] stream, Rectangle tableRect, Page page, bool wholeBlocksOnly, bool textOnly, bool decorationOnly,
        double reach)
    {
        var cf = new ContentFilterState
        {
            reader = page.Reader,
            xobjects = page.Reader.ResolveDict(PdfPageStamp.ResolveEffectiveResources(page.Dict, page.Reader)?.Get("XObject")),
            tableRect = tableRect, wholeBlocksOnly = wholeBlocksOnly, textOnly = textOnly, decorationOnly = decorationOnly,
            reach = reach,
        };
        return FilterContentStream(stream, cf, PageRotationCtm(page));
    }

    /// <summary>The filter pass over one stream - the page's, or a form's it draws - that
    /// starts under <paramref name="start"/>, the matrix its coordinates reach page space by.</summary>
    private static byte[] FilterContentStream(byte[] stream, ContentFilterState cf,
        (double a, double b, double c, double d, double e, double f) start)
    {
        var (rA, rB, rC, rD, rE, rF) = start;
        cf.lexer = new PdfLexer(stream);
        var result = new MemoryStream();
        cf.removals = new List<(int start, int end)>();
        cf.operands = new List<PdfObject>();
        cf.ctmStack = new Stack<(double a, double b, double c, double d, double e, double f)>();
        cf.ctmA = rA; cf.ctmB = rB; cf.ctmC = rC; cf.ctmD = rD; cf.ctmE = rE; cf.ctmF = rF;
        cf.pathStart = -1;
        cf.pathPoints = new List<(double x, double y)>();
        cf.btStart = -1;
        cf.textPoints = new List<(double x, double y)>();
        cf.tx = 0; cf.ty = 0; cf.txLine = 0; cf.tyLine = 0;
        cf.tmA = 1; cf.tmB = 0; cf.tmC = 0; cf.tmD = 1; cf.leading = 0;

        while (true)
        {
            var tokenStart = (int)cf.lexer.Position;
            var token = cf.lexer.NextToken();
            if (token.Kind == TokenKind.Eof) break;
            if (token.Kind != TokenKind.Keyword && cf.operands.Count == 0) cf.operandStart = tokenStart;

            switch (token.Kind)
            {
                case TokenKind.Integer:
                    cf.operands.Add(new PdfInteger(token.IntValue));
                    break;
                case TokenKind.Real:
                    cf.operands.Add(new PdfReal(token.RealValue));
                    break;
                case TokenKind.LiteralString:
                    cf.operands.Add(new PdfString(token.BytesValue!));
                    break;
                case TokenKind.HexString:
                    cf.operands.Add(new PdfString(token.BytesValue!, isHex: true));
                    break;
                case TokenKind.Name:
                    cf.operands.Add(new PdfName(token.StringValue!));
                    break;
                case TokenKind.ArrayStart:
                    cf.operands.Add(ParseArray(cf.lexer));
                    break;
                case TokenKind.Keyword:
                    HandleFilterOperator(cf, token.StringValue!, cf.operands.Count > 0 ? cf.operandStart : tokenStart, (int)cf.lexer.Position);
                    cf.operands.Clear();
                    break;
                default:
                    cf.operands.Clear();
                    break;
            }
        }

        if (cf.removals.Count == 0) return stream;
        return ApplyRemovals(stream, cf.removals, result);
    }

    /// <summary>
    /// Dispatches a single PDF operator during content stream filtering.
    /// Updates CTM/text matrix state and records byte ranges to remove.
    /// </summary>
    private static void HandleFilterOperator(ContentFilterState cf, string op, int tokenStart, int tokenEnd)
    {
        switch (op)
        {
            case "q": case "Q": case "cm":
                FilterStateOperator(cf, op);
                break;
            case "m": case "l": case "re": case "c": case "v": case "y": case "h": case "S": case "s": case "f": case "F": case "f*": case "B": case "B*": case "b": case "b*": case "n": case "W": case "W*":
                FilterPathOperator(cf, tokenStart, tokenEnd, op);
                break;
            case "BT": case "ET": case "TL": case "Td": case "TD": case "T*": case "Tm":
                FilterTextOperator(cf, tokenStart, tokenEnd, op);
                break;
            // ── Text showing — record the current text position ──
            case "Tj" or "TJ" or "'" or "\"":
                if (cf.btStart >= 0)
                    cf.textPoints.Add(ApplyMatrix(cf.tx, cf.ty, cf.ctmA, cf.ctmB, cf.ctmC, cf.ctmD, cf.ctmE, cf.ctmF));
                break;

            case "BI":
                SkipInlineImage(cf.lexer);
                break;

            case "Do":
                FilterDrawnForm(cf);
                break;
        }
    }

    /// <summary>
    /// Concatenates a 6-element matrix from operands into the current CTM.
    /// Formula: CTM' = M × CTM (PDF 32000 §8.3.4).
    /// </summary>
    private static void ConcatenateCtm(ContentFilterState cf)
    {
        var a = Num(cf.operands[0]); var b = Num(cf.operands[1]);
        var c = Num(cf.operands[2]); var d = Num(cf.operands[3]);
        var e = Num(cf.operands[4]); var f = Num(cf.operands[5]);
        var nA = a * cf.ctmA + b * cf.ctmC;
        var nB = a * cf.ctmB + b * cf.ctmD;
        var nC = c * cf.ctmA + d * cf.ctmC;
        var nD = c * cf.ctmB + d * cf.ctmD;
        var nE = e * cf.ctmA + f * cf.ctmC + cf.ctmE;
        var nF = e * cf.ctmB + f * cf.ctmD + cf.ctmF;
        cf.ctmA = nA; cf.ctmB = nB; cf.ctmC = nC; cf.ctmD = nD; cf.ctmE = nE; cf.ctmF = nF;
    }

    /// <summary>Applies Td/TD text position update using the text matrix.</summary>
    private static void UpdateTextPosition(ContentFilterState cf)
    {
        var dx = Num(cf.operands[0]); var dy = Num(cf.operands[1]);
        cf.txLine = cf.tmA * dx + cf.tmC * dy + cf.txLine;
        cf.tyLine = cf.tmB * dx + cf.tmD * dy + cf.tyLine;
        cf.tx = cf.txLine; cf.ty = cf.tyLine;
    }

    /// <summary>
    /// Removes byte ranges from <paramref name="stream"/> by merging overlapping removals
    /// and writing only the surviving segments.
    /// </summary>
    private static byte[] ApplyRemovals(byte[] stream, List<(int start, int end)> removals, MemoryStream result)
    {
        removals.Sort((a, b) => a.start.CompareTo(b.start));

        // Merge overlapping/adjacent removal ranges
        var merged = new List<(int start, int end)> { removals[0] };
        for (var i = 1; i < removals.Count; i++)
        {
            var last = merged[^1];
            if (removals[i].start <= last.end)
                merged[^1] = (last.start, Math.Max(last.end, removals[i].end));
            else
                merged.Add(removals[i]);
        }

        // Write only the bytes outside merged removal ranges
        var pos = 0;
        foreach (var (start, end) in merged)
        {
            if (start > pos)
                result.Write(stream, pos, start - pos);
            pos = end;
        }
        if (pos < stream.Length)
            result.Write(stream, pos, stream.Length - pos);

        return result.ToArray();
    }

    /// <summary>True when EVERY point lies inside the rectangle — the test for a
    /// sweep that must not take neighbouring text drawn in the same BT…ET block
    /// with it.</summary>
    private static bool AllPointsInRect(List<(double x, double y)> points, Rectangle rect)
    {
        foreach (var (x, y) in points)
            if (x < rect.LLX || x > rect.URX || y < rect.LLY || y > rect.URY) return false;
        return points.Count > 0;
    }

    /// <summary>True when any point lies inside the rectangle or within <paramref name="margin"/> of it.</summary>
    private static bool AnyPointInRect(List<(double x, double y)> points, Rectangle rect, double margin)
    {
        foreach (var (x, y) in points)
        {
            if (x >= rect.LLX - margin && x <= rect.URX + margin &&
                y >= rect.LLY - margin && y <= rect.URY + margin)
                return true;
        }
        return false;
    }
}
