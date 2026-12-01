using Aspose.Pdf.Core;

namespace Aspose.Pdf.IO;

internal sealed class PdfParser
{
    private readonly PdfLexer _lexer;
    private byte[] _data;

    /// <summary>
    /// Optional callback to resolve an indirect object number to a long integer.
    /// Set by PdfReader so that stream /Length indirect refs can be resolved at parse time.
    /// </summary>
    public Func<int, long>? LengthResolver { get; set; }

    /// <summary>
    /// Whether a file may be read against what it says about itself.
    ///
    /// A lenient read repairs a stream whose declared length disagrees with its
    /// own "endstream"; a strict one takes the file at its word and reads
    /// exactly the bytes it declared.
    /// </summary>
    public bool Lenient { get; set; } = true;

    /// <summary>
    /// The file the parsed bytes are a window of. When set, a stream's data is not copied out of the
    /// window - which may not even hold it - but left in the file, found by its offset there.
    /// </summary>
    internal PdfSource? Source { get; set; }

    /// <summary>Where in <see cref="Source"/> the parsed window begins.</summary>
    internal long WindowBase { get; set; }

    /// <summary>True once a stream was read whose data lies beyond what the window holds.</summary>
    private bool _streamLeftInSource;

    private const int FirstWindow = 4 * 1024;
    private const int WindowGrowth = 8;
    private const int LargestWindow = 128 * 1024 * 1024;
    private const int EndstreamLength = 9;
    private const int EolLength = 2;
    private const int StreamEolReach = 16;
    private const int EndstreamReach = 64;

    /// <summary>
    /// The indirect object at <paramref name="offset"/> of a file read through a source: parsed from
    /// a small window, which is widened when the object turns out to run past it.
    /// </summary>
    internal static IndirectObject ParseIndirectAt(PdfSource source, long offset, Func<int, long>? lengthResolver, bool lenient)
    {
        for (var size = FirstWindow; ; size *= WindowGrowth)
        {
            var window = source.ReadBytes(offset, size);
            var last = offset + window.Length >= source.Length || size >= LargestWindow;
            var parser = new PdfParser(window)
            {
                Source = source, WindowBase = offset, LengthResolver = lengthResolver, Lenient = lenient,
            };
            IndirectObject parsed;
            try
            {
                parsed = parser.ParseIndirectObject();
            }
            catch (Exception) when (!last)
            {
                continue; // cut off by the window's end: read it again from a wider one
            }
            if (last || parser._streamLeftInSource || parser._lexer.Position < window.Length) return parsed;
        }
    }

    public PdfParser(byte[] data)
    {
        _data = data;
        _lexer = new PdfLexer(data);
    }

    public PdfParser(PdfLexer lexer, byte[] data)
    {
        _lexer = lexer;
        _data = data;
    }

    public PdfLexer Lexer => _lexer;

    /// <summary>Drops the source buffer so it can be collected once the owning document is disposed.</summary>
    internal void ReleaseBuffers()
    {
        _data = Array.Empty<byte>();
        _lexer.ReleaseBuffer();
    }

    /// <summary>
    /// Parse a direct object, with indirect-ref lookahead for "N G R" sequences.
    /// </summary>
    public PdfObject ParseObject()
    {
        var token = _lexer.NextToken();
        return ParseObjectFromToken(token);
    }

    private PdfObject ParseObjectFromToken(Token token)
    {
        switch (token.Kind)
        {
            case TokenKind.Integer:
            {
                // Lookahead for indirect reference: int int R
                var saved = _lexer.Position;
                var next = _lexer.NextToken();
                if (next.Kind == TokenKind.Integer)
                {
                    var next2 = _lexer.NextToken();
                    if (next2.Kind == TokenKind.Keyword && next2.StringValue == "R")
                    {
                        return new PdfIndirectRef((int)token.IntValue, (int)next.IntValue);
                    }
                }
                _lexer.Position = saved;
                return new PdfInteger(token.IntValue);
            }

            case TokenKind.Real:
                return new PdfReal(token.RealValue);

            case TokenKind.LiteralString:
                return new PdfString(token.BytesValue!, isHex: false);

            case TokenKind.HexString:
                return new PdfString(token.BytesValue!, isHex: true);

            case TokenKind.Name:
                return new PdfName(token.StringValue!);

            case TokenKind.Boolean:
                return token.BoolValue ? PdfBoolean.True : PdfBoolean.False;

            case TokenKind.Null:
                return PdfNull.Instance;

            case TokenKind.ArrayStart:
                return ParseArray();

            case TokenKind.DictStart:
                return ParseDictionaryOrStream();

            case TokenKind.Keyword when token.StringValue == "null":
                return PdfNull.Instance;

            default:
                throw new InvalidOperationException(
                    $"Unexpected token {token.Kind} at position {token.Position}");
        }
    }

    /// <summary>
    /// The rest of an array whose "[" has already been read.
    ///
    /// For a caller driving the lexer itself: by the time it knows it is holding
    /// an array the opening bracket is gone, so parsing the whole value is no
    /// longer open to it.
    /// </summary>
    public PdfArray ParseArrayBody() => ParseArray();

    private PdfArray ParseArray()
    {
        var array = new PdfArray();
        while (true)
        {
            var token = _lexer.NextToken();
            if (token.Kind == TokenKind.ArrayEnd || token.Kind == TokenKind.Eof)
                break;
            array.AddRead(ParseObjectFromToken(token));
        }
        return array;
    }

    /// <summary>
    /// The rest of a dictionary whose "&lt;&lt;" has already been read.
    ///
    /// Stops at the matching "&gt;&gt;" and goes no further. Whether a stream
    /// follows the dictionary is the caller's question, not this one's -- the
    /// two are separate things in the file and a caller that wants only the
    /// dictionary must be able to stop between them.
    /// </summary>
    public PdfDictionary ParseDictionaryBody()
    {
        var dict = new PdfDictionary();

        while (true)
        {
            var keyToken = _lexer.NextToken();
            if (keyToken.Kind == TokenKind.DictEnd || keyToken.Kind == TokenKind.Eof)
                break;

            if (keyToken.Kind != TokenKind.Name)
                throw new InvalidOperationException(
                    $"Expected name key in dictionary, got {keyToken.Kind} at {keyToken.Position}");

            var value = ParseObject();
            dict.SetRead(keyToken.StringValue!, value);
        }

        return dict;
    }

    private PdfObject ParseDictionaryOrStream()
    {
        var dict = ParseDictionaryBody();

        // Check if followed by stream keyword
        var savedPos = _lexer.Position;
        var nextToken = _lexer.NextToken();
        if (nextToken.Kind == TokenKind.Keyword && nextToken.StringValue == "stream")
        {
            if (Source is not null) return ReadStreamLeftInSource(dict, Source);
            var streamData = ReadStreamBody(dict);
            return new PdfStream(dict, streamData);
        }

        _lexer.Position = savedPos;
        return dict;
    }

    /// <summary>
    /// The stream that follows <paramref name="dict"/> in a file read through a source: its data is
    /// bounded exactly as <see cref="ReadStreamBody"/> bounds it, but stays in the file.
    /// </summary>
    private PdfStream ReadStreamLeftInSource(PdfDictionary dict, PdfSource source)
    {
        var start = SkipStreamEol(source, WindowBase + _lexer.Position);
        var length = dict.GetInt("Length", -1);
        if (length < 0 && dict.Get("Length") is PdfIndirectRef lenRef && LengthResolver is not null)
            length = LengthResolver(lenRef.ObjectNumber);
        var declared = length > 0 && start + length <= source.Length;

        var end = declared ? EndstreamAfter(source, start + length) : -1;
        if (end < 0)
        {
            var needle = "endstream"u8;
            var first = source.IndexOf(needle, start, source.Length);
            if (declared && !(Lenient && first >= 0))
            {
                // A strict read keeps the declared length; the lexer goes on after the next keyword.
                var next = source.IndexOf(needle, start + length, source.Length);
                end = next >= 0 ? next + EndstreamLength : start + length;
            }
            else if (first >= 0)
            {
                // The keyword bounds the data, less the end-of-line before it.
                var before = source.ReadBytes(Math.Max(start, first - EolLength), (int)Math.Min(EolLength, first - start));
                var dataEnd = first;
                if (before.Length > 0 && before[^1] == '\n')
                {
                    dataEnd--;
                    if (before.Length > 1 && before[^2] == '\r') dataEnd--;
                }
                else if (before.Length > 0 && before[^1] == '\r') dataEnd--;
                length = dataEnd - start;
                end = first + EndstreamLength;
            }
            else
            {
                length = source.Length - start;
                end = source.Length;
            }
        }
        if (length > PdfSource.LargestWholeFile)
            throw new NotSupportedException("A single stream longer than 2 GB is not supported.");

        _lexer.Position = Math.Min(end - WindowBase, _data.Length);
        _streamLeftInSource = true;
        return new PdfStream(dict, source, start, (int)length);
    }

    /// <summary>The offset past the end-of-line that follows the "stream" keyword (see <see cref="ReadStreamBody"/>).</summary>
    private static long SkipStreamEol(PdfSource source, long pos)
    {
        var head = source.ReadBytes(pos, StreamEolReach);
        var i = 0;
        while (i < head.Length && (head[i] == ' ' || head[i] == '\t')) i++;
        if (i < head.Length && head[i] == '\r')
        {
            i++;
            if (i < head.Length && head[i] == '\n') i++;
        }
        else if (i < head.Length && head[i] == '\n')
        {
            i++;
        }
        return pos + i;
    }

    /// <summary>The offset just past an "endstream" that follows <paramref name="pos"/> after white space only, -1 when none does.</summary>
    private static long EndstreamAfter(PdfSource source, long pos)
    {
        var tail = source.ReadBytes(pos, EndstreamReach);
        var i = 0;
        while (i < tail.Length && (tail[i] == '\r' || tail[i] == '\n' || tail[i] == ' ')) i++;
        return tail.AsSpan(i).StartsWith("endstream"u8) ? pos + i + EndstreamLength : -1;
    }

    private byte[] ReadStreamBody(PdfDictionary dict)
    {
        // Skip EOL after "stream" keyword (CR, LF, or CRLF). PDF 32000 §7.3.8.1 puts
        // the EOL directly after "stream", but some writers emit a stray space/tab
        // before it ("stream \r\n"); skip those too, otherwise the stream data starts
        // a few bytes early and a filtered stream decodes to garbage (a stray
        // " \r\n" read as the first bytes of a FlateDecode stream corrupts it and
        // renders the page blank). A well-formed "stream\r\n" hits the EOL on the
        // first byte, so this skip is a no-op there.
        var pos = _lexer.Position;
        while (pos < _data.Length && (_data[pos] == ' ' || _data[pos] == '\t'))
            pos++;
        if (pos < _data.Length && _data[pos] == '\r')
        {
            pos++;
            if (pos < _data.Length && _data[pos] == '\n')
                pos++;
        }
        else if (pos < _data.Length && _data[pos] == '\n')
        {
            pos++;
        }

        // Try to use /Length — may be an indirect ref that requires resolution
        var lengthValue = dict.GetInt("Length", -1);
        if (lengthValue < 0 && dict.Get("Length") is PdfIndirectRef lenRef && LengthResolver is not null)
            lengthValue = LengthResolver(lenRef.ObjectNumber);
        if (lengthValue > 0 && pos + lengthValue <= _data.Length)
        {
            var result = new byte[lengthValue];
            Array.Copy(_data, pos, result, 0, (int)lengthValue);

            // Advance lexer past endstream. PDF spec allows one EOL before endstream,
            // but some PDFs have extra whitespace. Skip any whitespace chars before checking.
            var checkPos = pos + lengthValue;
            while (checkPos < _data.Length && (_data[checkPos] == '\r' || _data[checkPos] == '\n' || _data[checkPos] == ' '))
                checkPos++;
            if (MatchKeyword(checkPos, "endstream"u8))
                _lexer.Position = checkPos + 9;
            else
            {
                // The declared number disagrees with the stream's own "endstream",
                // so the keyword is what bounds the data. This holds both ways:
                //
                //  - A number that runs PAST the keyword (a writer that counted
                //    into the next object) would swallow the objects that follow,
                //    and an unclosed string in that overrun eats the rest of the
                //    page.
                //  - A number that stops SHORT of it drops bytes the file
                //    plainly contains, which cuts a content stream off in the
                //    middle of an operator and loses everything after it.
                //
                // Trusting the keyword is also what the readers a file is likely
                // to have been written for do, so a file that renders elsewhere
                // renders here. A reader told not to be lenient keeps the
                // declared number, since disbelieving it is a repair.
                var firstEnd = IndexOfEndstream(pos);
                if (Lenient && firstEnd >= 0) return ScanForEndstream(pos);
                // endstream not adjacent to declared length - scan forward from declared end to position lexer
                _lexer.Position = ScanForEndstreamPosition(pos + lengthValue);
            }
            return result;
        }

        // Fallback: scan for endstream (used when Length is missing or 0)
        return ScanForEndstream(pos);
    }

    /// <summary>
    /// Scan forward from startPos to find "endstream" and return the position just after it.
    /// Used to advance the lexer when the declared Length doesn't have endstream immediately after.
    /// </summary>
    private long ScanForEndstreamPosition(long startPos)
    {
        var needle = "endstream"u8;
        for (var i = startPos; i <= _data.Length - needle.Length; i++)
        {
            if (MatchKeyword(i, needle))
                return i + needle.Length;
        }
        return startPos;
    }

    /// <summary>The offset of the first "endstream" at or after <paramref name="startPos"/>, -1 when none.</summary>
    private long IndexOfEndstream(long startPos)
    {
        var needle = "endstream"u8;
        for (var i = startPos; i <= _data.Length - needle.Length; i++)
            if (MatchKeyword(i, needle)) return i;
        return -1;
    }

    private byte[] ScanForEndstream(long startPos)
    {
        var needle = "endstream"u8;
        for (var i = startPos; i <= _data.Length - needle.Length; i++)
        {
            if (MatchKeyword(i, needle))
            {
                // Trim trailing EOL
                var endData = i;
                if (endData > startPos && _data[endData - 1] == '\n') endData--;
                if (endData > startPos && _data[endData - 1] == '\r') endData--;

                var length = (int)(endData - startPos);
                var result = new byte[length];
                Array.Copy(_data, startPos, result, 0, length);
                _lexer.Position = i + needle.Length;
                return result;
            }
        }

        // No endstream found — return rest
        var remaining = (int)(_data.Length - startPos);
        var fallback = new byte[remaining];
        Array.Copy(_data, startPos, fallback, 0, remaining);
        _lexer.Position = _data.Length;
        return fallback;
    }

    private bool MatchKeyword(long offset, ReadOnlySpan<byte> keyword)
    {
        if (offset + keyword.Length > _data.Length)
            return false;
        return _data.AsSpan((int)offset, keyword.Length).SequenceEqual(keyword);
    }

    /// <summary>
    /// Parse "N G obj . endobj" — returns the indirect object.
    /// Assumes lexer is positioned at the object number.
    /// </summary>
    public IndirectObject ParseIndirectObject()
    {
        var objNumToken = _lexer.NextToken();
        var genToken = _lexer.NextToken();
        var objKeyword = _lexer.NextToken();

        if (objNumToken.Kind != TokenKind.Integer || genToken.Kind != TokenKind.Integer ||
            objKeyword.Kind != TokenKind.Keyword || objKeyword.StringValue != "obj")
        {
            throw new InvalidOperationException(
                $"Expected indirect object header at position {objNumToken.Position}");
        }

        var value = ParseObject();

        // Skip to endobj
        var endToken = _lexer.NextToken();
        // The value might have consumed endobj as part of stream handling,
        // so only verify if we got a keyword
        if (endToken.Kind == TokenKind.Keyword && endToken.StringValue != "endobj")
        {
            // Unexpected — but tolerate
        }

        return new IndirectObject((int)objNumToken.IntValue, (int)genToken.IntValue, value);
    }

    /// <summary>
    /// Parse an indirect object when the lexer is already positioned at the start.
    /// This version takes explicit obj/gen numbers (for object stream parsing).
    /// </summary>
    public PdfObject ParseObjectAt(long offset)
    {
        _lexer.Position = offset;
        return ParseObject();
    }
}
