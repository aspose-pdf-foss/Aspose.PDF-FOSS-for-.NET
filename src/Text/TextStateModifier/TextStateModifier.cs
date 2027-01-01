using System.Globalization;
using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

/// <summary>
/// Modifies text state properties (font size, etc.) in PDF content streams.
/// Finds the Tf operator associated with a given text string and updates its size parameter.
/// </summary>
internal sealed partial class TextStateModifier
{
    /// <summary>The x/y of the nearest simple `1 0 0 1 x y Tm` seat preceding
    /// <paramref name="showStart"/>, or null when the run is positioned any other
    /// way (Td chains, rotated matrices — those lines are never re-laid).</summary>
    private static (double x, double y)? FindSeatBefore(byte[] content, int showStart)
    {
        var s = Compat.Latin1.GetString(content, 0, System.Math.Min(showStart, content.Length));
        System.Text.RegularExpressions.Match? last = null;
        foreach (System.Text.RegularExpressions.Match m in SafeRegex.Matches(SimpleTm, s))
            last = m;
        if (last is null) return null;
        return (double.Parse(last.Groups[1].Value, CultureInfo.InvariantCulture),
                double.Parse(last.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>One text-showing operator: the byte span of the Tf name operand governing it,
    /// that name, the text it decodes to, the span of its operand, the Tf size, and whether
    /// its font is composite (Type0) - a run a Tf repoint cannot restyle.</summary>
    private readonly record struct ShowOp(int NameStart, int NameEnd, string? Res, string Decoded,
        int ShowStart, int ShowEnd, double Size, bool Composite);

    /// <summary>The show operators of the shortest run of CONSECUTIVE ones whose
    /// concatenated text contains <paramref name="text"/> — the case where one absorbed
    /// fragment is drawn by several operators (a word split as <c>(c) Tj … (reated) Tj</c>,
    /// each with its own Tf, or a Japanese date whose ideographs stand under a composite font
    /// between Latin runs of a simple one). Restyling such a fragment has to reach every one of
    /// them, or the leftovers keep the original font alive. A simple-font operator is listed
    /// once per Tf that governs it; a composite one is listed on its own. Null when no window
    /// matches; operators already showing <paramref name="alreadyReplacedRes"/> are dropped, so
    /// re-running over a converted region changes nothing.</summary>
    private static List<ShowOp>? FindSpannedShowOps(byte[] streamBytes, string text,
        PdfDictionary pageDict, PdfReader reader, string? alreadyReplacedRes)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var ops = CollectShowOps(streamBytes, pageDict, reader);
        if (ops.Count < 2) return null;

        for (var start = 0; start < ops.Count; start++)
        {
            var head = ops[start].Decoded;
            if (head.Length == 0 || head.Contains(text, StringComparison.Ordinal)) continue;

            // The fragment starts inside this operator: its text ends with some prefix of
            // the fragment. Take the longest such overlap, then walk forward consuming the
            // remainder operator by operator — the last one may overshoot (it carries the
            // text that follows the fragment).
            var overlap = 0;
            for (var k = Math.Min(head.Length, text.Length); k >= 1; k--)
                if (head.EndsWith(text[..k], StringComparison.Ordinal)) { overlap = k; break; }
            if (overlap == 0) continue;

            var remaining = text[overlap..];
            var last = start;
            var matched = remaining.Length == 0;
            for (var end = start + 1; end < ops.Count && !matched; end++)
            {
                var piece = ops[end].Decoded;
                if (piece.Length == 0) { last = end; continue; }
                if (remaining.StartsWith(piece, StringComparison.Ordinal))
                {
                    remaining = remaining[piece.Length..];
                    last = end;
                    matched = remaining.Length == 0;
                }
                else if (piece.StartsWith(remaining, StringComparison.Ordinal))
                {
                    last = end;
                    matched = true;
                }
                else break;
            }
            if (!matched || last == start) continue;

            var window = new List<ShowOp>();
            for (var i = start; i <= last; i++)
            {
                var op = ops[i];
                if (op.NameStart < 0) continue;
                if (string.Equals(op.Res, alreadyReplacedRes, StringComparison.Ordinal)) continue;
                if (op.Composite ? op.Decoded.Length > 0
                        : !window.Exists(w => !w.Composite && w.NameStart == op.NameStart))
                    window.Add(op);
            }
            if (window.Count > 0) return window;
        }
        return null;
    }

    /// <summary>Every text-showing operator in the stream, in order. Composite (Type0) runs
    /// decode through their ToUnicode like the simple ones.</summary>
    private static List<ShowOp> CollectShowOps(byte[] streamBytes, PdfDictionary pageDict, PdfReader reader)
    {
        var result = new List<ShowOp>();
        var fonts = TextAbsorber.ResolveFonts(pageDict, reader);
        var lexer = new PdfLexer(streamBytes);
        var operands = new List<(TokenKind kind, PdfObject obj, int startPos, int endPos)>();
        int tfNameStart = -1, tfNameEnd = -1;
        string? tfRes = null;
        double tfSize = 0;
        Dictionary<int, string>? toUnicode = null;
        ShowCodespace? codes = null;
        string? arrayDecoded = null;
        var simple = false;
        var resolved = false;

        while (true)
        {
            var startPos = (int)lexer.Position;
            var token = lexer.NextToken();
            if (token.Kind == TokenKind.Eof) break;
            var endPos = (int)lexer.Position;
            switch (token.Kind)
            {
                case TokenKind.Integer:
                    operands.Add((token.Kind, new PdfInteger(token.IntValue), startPos, endPos));
                    break;
                case TokenKind.Real:
                    operands.Add((token.Kind, new PdfReal(token.RealValue), startPos, endPos));
                    break;
                case TokenKind.LiteralString:
                    operands.Add((token.Kind, new PdfString(token.BytesValue!), startPos, endPos));
                    break;
                case TokenKind.HexString:
                    operands.Add((token.Kind, new PdfString(token.BytesValue!, isHex: true), startPos, endPos));
                    break;
                case TokenKind.Name:
                    operands.Add((token.Kind, new PdfName(token.StringValue!), startPos, endPos));
                    break;
                case TokenKind.ArrayStart:
                {
                    var arr = new StringBuilder();
                    while (true)
                    {
                        var t = lexer.NextToken();
                        if (t.Kind == TokenKind.Eof) return result;
                        if (t.Kind == TokenKind.ArrayEnd) break;
                        if ((t.Kind == TokenKind.LiteralString || t.Kind == TokenKind.HexString)
                            && t.BytesValue is not null)
                            arr.Append(DecodeTextString(t.BytesValue, toUnicode, codes));
                    }
                    arrayDecoded = arr.ToString();
                    operands.Add((TokenKind.ArrayStart, new PdfString(Cp1252.GetBytes(arrayDecoded)),
                        startPos, (int)lexer.Position));
                    break;
                }
                case TokenKind.Keyword:
                {
                    var op = token.StringValue!;
                    if (op == "Tf" && operands.Count >= 2 && operands[0].obj is PdfName fn)
                    {
                        tfRes = fn.Value;
                        tfNameStart = operands[0].startPos;
                        tfNameEnd = operands[0].endPos;
                        tfSize = operands[1].obj switch
                        {
                            PdfInteger i => i.Value,
                            PdfReal r => r.Value,
                            _ => tfSize,
                        };
                        resolved = fonts.TryGetValue(fn.Value, out var fontDict);
                        if (resolved)
                        {
                            toUnicode = TextAbsorber.ParseToUnicodeFromDict(fontDict!, reader);
                            codes = ShowCodespace.OfFont(fontDict, reader);
                            simple = fontDict!.GetName("Subtype") != "Type0";
                        }
                        else { toUnicode = null; codes = null; simple = false; }
                    }
                    else if (op is "Tj" or "TJ" or "'" or "\"" && operands.Count >= 1
                             && operands[^1].obj is PdfString show)
                    {
                        // A TJ operand is its array's text, already decoded.
                        var decoded = operands[^1].kind == TokenKind.ArrayStart && arrayDecoded is not null
                            ? arrayDecoded
                            : DecodeTextString(show.Value, toUnicode, codes);
                        // A run under a font the resources do not resolve cannot be restyled at all.
                        result.Add(resolved
                            ? new ShowOp(tfNameStart, tfNameEnd, tfRes, decoded,
                                operands[^1].startPos, operands[^1].endPos, tfSize, !simple)
                            : new ShowOp(-1, -1, tfRes, decoded, -1, -1, tfSize, false));
                    }
                    operands.Clear();
                    break;
                }
                default:
                    operands.Clear();
                    break;
            }
        }
        return result;
    }

    /// <summary>The text a show string reads as through the ToUnicode map, each code cut as the font cuts it
    /// (<paramref name="codes"/>: one byte for a simple font, a composite font's codespace), so a simple font's
    /// code 0 is not read together with the byte after it. A font not known has its codes guessed: two bytes
    /// when every pair maps, else one.</summary>
    private static string DecodeTextString(byte[] bytes, Dictionary<int, string>? toUnicode, ShowCodespace? codes)
    {
        if (toUnicode is not null && toUnicode.Count > 0)
        {
            if (codes is not null) return DecodeCodes(bytes, toUnicode, codes);
            var sb = new StringBuilder();
            // Try 2-byte codes first (CID fonts)
            if (bytes.Length >= 2 && bytes.Length % 2 == 0)
            {
                bool allMapped = true;
                for (int i = 0; i < bytes.Length; i += 2)
                {
                    int code = (bytes[i] << 8) | bytes[i + 1];
                    if (toUnicode.TryGetValue(code, out var ch))
                        sb.Append(ch);
                    else
                    {
                        allMapped = false;
                        break;
                    }
                }
                if (allMapped) return sb.ToString();
                sb.Clear();
            }
            // 1-byte codes
            foreach (var b in bytes)
            {
                if (toUnicode.TryGetValue(b, out var ch))
                    sb.Append(ch);
                else
                    sb.Append((char)b);
            }
            return sb.ToString();
        }
        // Default: WinAnsiEncoding / Latin1
        return Cp1252.GetString(bytes);
    }

    /// <summary>Each code of <paramref name="bytes"/> as <paramref name="codes"/> cuts it, through the map; a code
    /// the map does not name reads as its own value.</summary>
    private static string DecodeCodes(byte[] bytes, Dictionary<int, string> toUnicode, ShowCodespace codes)
    {
        var sb = new StringBuilder(bytes.Length);
        for (var i = 0; i < bytes.Length;)
        {
            var length = codes.CodeLength(bytes, i);
            var code = CodeAt(bytes, i, length);
            if (toUnicode.TryGetValue(code, out var mapped)) sb.Append(mapped);
            else if (code is < 0xD800 or > 0xDFFF and <= 0xFFFF) sb.Append((char)code);
            else sb.Append('\uFFFD');
            i += length;
        }
        return sb.ToString();
    }

    /// <summary>The code of <paramref name="length"/> bytes at <paramref name="at"/>, big-endian.</summary>
    private static int CodeAt(byte[] bytes, int at, int length)
    {
        const int byteBits = 8;
        var code = 0;
        for (var k = 0; k < length; k++) code = (code << byteBits) | bytes[at + k];
        return code;
    }

    private static List<byte[]> GetContentStreams(Page page, PdfReader reader)
    {
        var result = new List<byte[]>();
        var contentsObj = reader.Resolve(page.Dict.Get("Contents"));
        if (contentsObj is PdfStream stream)
            result.Add(reader.DecodeStream(stream));
        else if (contentsObj is PdfArray arr)
        {
            foreach (var item in arr)
            {
                var s = reader.ResolveStream(item);
                if (s is not null) result.Add(reader.DecodeStream(s));
            }
        }
        return result;
    }

    private static byte[] CombineStreams(List<byte[]> streams)
    {
        if (streams.Count == 1) return streams[0];
        var total = 0;
        foreach (var s in streams) total += s.Length + 1;
        var result = new byte[total];
        var pos = 0;
        foreach (var s in streams)
        {
            Array.Copy(s, 0, result, pos, s.Length);
            pos += s.Length;
            result[pos++] = (byte)'\n';
        }
        return result;
    }
}
