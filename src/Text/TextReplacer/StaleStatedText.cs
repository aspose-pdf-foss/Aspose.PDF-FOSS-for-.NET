using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public sealed partial class TextReplacer
{
    /// <summary>One span of a content stream that states its text: the bytes that state it - the /ActualText entry, or
    /// the name of a property list that holds one - what the span is left with in their place, and what it shows.</summary>
    private sealed class StatedEntry(int start, int end, byte[]? instead = null)
    {
        public byte[] Instead { get; } = instead ?? [];
        public int Start { get; } = start;
        public int End { get; } = end;
        public StringBuilder Shown { get; } = new();
    }

    /// <summary>Replaces in one content stream. A span whose glyphs the replacement rewrote loses the /ActualText it
    /// stated for the old ones, or a reader would go on reading the old text.</summary>
    private byte[] ReplaceInContentStream(byte[] streamBytes, string search, string replacement,
        PdfDictionary pageDict, PdfReader reader,
        HashSet<int>? processedXObjects = null,
        double initCtmA = 1, double initCtmB = 0, double initCtmC = 0, double initCtmD = 1,
        double initCtmTx = 0, double initCtmTy = 0)
    {
        var before = _replacementCount;
        var replaced = ReplaceShownText(streamBytes, search, replacement, pageDict, reader, processedXObjects,
            initCtmA, initCtmB, initCtmC, initCtmD, initCtmTx, initCtmTy);
        return _replacementCount == before ? replaced : WithoutStaleStatedTexts(streamBytes, replaced, pageDict, reader);
    }

    private static byte[] WithoutStaleStatedTexts(byte[] source, byte[] replaced, PdfDictionary owner, PdfReader reader)
    {
        if (source.AsSpan().IndexOf("BDC"u8) < 0) return replaced;
        var was = StatedEntries(source, owner, reader);
        var now = StatedEntries(replaced, owner, reader);
        if (was.Count != now.Count) return replaced;
        var result = new MemoryStream(replaced.Length);
        var from = 0;
        for (var i = 0; i < now.Count; i++)
        {
            if (was[i].Shown.ToString() == now[i].Shown.ToString() || now[i].Start < from) continue;
            result.Write(replaced, from, now[i].Start - from);
            result.Write(now[i].Instead, 0, now[i].Instead.Length);
            from = now[i].End;
        }
        if (from == 0) return replaced;
        result.Write(replaced, from, replaced.Length - from);
        return result.ToArray();
    }

    /// <summary>A named property list written out without its /ActualText, for the one span that no longer reads as it
    /// says: the marked-content id its structure element knows the span by, and its other numbers and strings.</summary>
    private static byte[] RestOfProperties(PdfDictionary list)
    {
        var rest = new MemoryStream();
        rest.Write("<<"u8);
        foreach (var key in list.Keys.Where(key => key != "ActualText" && key.All(char.IsLetterOrDigit)))
        {
            if (list.Get(key) is not (PdfInteger or PdfString) || list.Get(key) is not { } value) continue;
            rest.Write(Encoding.ASCII.GetBytes($"/{key} "));
            if (value is PdfString text) WriteStringOperand(rest, text.Value, text.IsHex);
            else rest.Write(Encoding.ASCII.GetBytes($"{((PdfInteger)value).Value}"));
        }
        rest.Write(">>"u8);
        return rest.ToArray();
    }

    /// <summary>The spans whose property list - written in the content itself or named there - holds an /ActualText, in the
    /// order they open.</summary>
    private static List<StatedEntry> StatedEntries(byte[] content, PdfDictionary owner, PdfReader reader)
    {
        var entries = new List<StatedEntry>();
        var open = new Stack<StatedEntry?>();
        var lexer = new PdfLexer(content);
        StatedEntry? pending = null;
        int depth = 0, nameAt = -1;
        (string Name, int Start, int End)? list = null;
        while (true)
        {
            var token = lexer.NextToken();
            switch (token.Kind)
            {
                case TokenKind.Eof:
                    return entries;
                case TokenKind.DictStart:
                    list = null;
                    depth++;
                    break;
                case TokenKind.DictEnd:
                    depth = Math.Max(0, depth - 1);
                    break;
                case TokenKind.Name when depth == 0:
                    list = (token.StringValue!, (int)token.Position, (int)lexer.Position);
                    break;
                case TokenKind.Name when depth == 1:
                    nameAt = token.StringValue == "ActualText" ? (int)token.Position : -1;
                    break;
                case TokenKind.LiteralString or TokenKind.HexString when depth > 0:
                    if (depth == 1 && nameAt >= 0) pending = new StatedEntry(nameAt, (int)lexer.Position);
                    nameAt = -1;
                    break;
                case TokenKind.LiteralString or TokenKind.HexString:
                    foreach (var entry in open)
                        foreach (var code in token.BytesValue!) entry?.Shown.Append((char)code);
                    break;
                case TokenKind.Keyword when token.StringValue is "BDC" or "BMC":
                    if (token.StringValue == "BDC" && list is { } named && TextAbsorber.NamedProperties(owner, reader, named.Name) is { } properties
                        && TextAbsorber.ActualTextOf(properties, reader) is not null)
                        pending = new StatedEntry(named.Start, named.End, RestOfProperties(properties));
                    open.Push(pending);
                    if (pending is not null) entries.Add(pending);
                    pending = null;
                    break;
                case TokenKind.Keyword when token.StringValue == "EMC" && open.Count > 0:
                    open.Pop();
                    break;
                case TokenKind.Keyword when token.StringValue == "BI":
                    SkipInlineImage(lexer);
                    break;
            }
        }
    }
}
