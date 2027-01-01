using System.Globalization;
using System.Text;

namespace Aspose.Pdf.Scripting;

internal enum JsTokenKind : byte { Identifier, Number, String, Template, Regex, Punctuator, Eof }

/// <summary>One token of a script. A template literal arrives as one Template token per piece of
/// text, with the tokens of each <c>${...}</c> expression between them. A value: the tokens the parser has
/// ahead of it stand side by side in the lexer's window.</summary>
internal struct JsToken
{
    private string? _text;
    private string? _flags;

    public JsTokenKind Kind;

    /// <summary>The identifier, punctuator, string value, regular-expression pattern or template text.</summary>
    public string Text
    {
        readonly get => _text ?? "";
        set => _text = value;
    }

    public double Number;

    /// <summary>A regular expression's flags.</summary>
    public string Flags
    {
        readonly get => _flags ?? "";
        set => _flags = value;
    }

    /// <summary>A line break stands between this token and the one before (automatic semicolons).</summary>
    public bool NewlineBefore;

    public int Line;

    /// <summary>A template piece that opens the literal (after the backquote).</summary>
    public bool TemplateHead;

    /// <summary>A template piece that closes the literal (ends at the backquote).</summary>
    public bool TemplateTail;

    public readonly bool IsPunct(string p) => Kind == JsTokenKind.Punctuator && _text == p;

    public readonly bool IsWord(string w) => Kind == JsTokenKind.Identifier && _text == w;

    public override readonly string ToString() => Kind == JsTokenKind.Eof ? "end of input" : Text;
}

/// <summary>Cuts script source into tokens, as the parser asks for them: it keeps the tokens from the parser's
/// current one to the farthest one looked at, and no others.</summary>
internal sealed class JsLexer
{
    private static readonly string[] Punctuators =
    {
        ">>>=", "...", "===", "!==", "**=", "<<=", ">>=", ">>>", "&&=", "||=", "??=",
        "=>", "==", "!=", "<=", ">=", "&&", "||", "??", "?.", "++", "--", "+=", "-=", "*=", "/=", "%=",
        "&=", "|=", "^=", "**", "<<", ">>",
        "{", "}", "(", ")", "[", "]", ";", ",", "<", ">", "+", "-", "*", "/", "%", "&", "|", "^", "!", "~",
        "?", ":", "=", ".",
    };

    /// <summary>The punctuators by their first character (all are ASCII), the longer ones first.</summary>
    private static readonly string[]?[] PunctuatorsByFirst = ByFirst();

    private static string[]?[] ByFirst()
    {
        var table = new string[]?[AsciiEnd];
        foreach (var group in Punctuators.GroupBy(p => p[0])) table[group.Key] = group.ToArray();
        return table;
    }

    /// <summary>The words after which a slash starts a regular expression rather than dividing.</summary>
    private static readonly HashSet<string> WordsBeforeExpression = new(StringComparer.Ordinal)
    {
        "return", "typeof", "instanceof", "in", "of", "new", "delete", "void", "throw", "case", "do", "else", "yield", "await",
    };

    /// <summary>The room a name with an escape in it is given past what was read of it.</summary>
    private const int NameSlack = 16;

    /// <summary>The characters below this one are ASCII: a name's are its letters, digits, $ and _.</summary>
    private const char AsciiEnd = '\u0080';

    /// <summary>The tokens the window has room for at first: more than a look ahead needs, but for a long
    /// parenthesised expression.</summary>
    private const int FirstWindow = 1024;

    /// <summary>How many names the lexer keeps to hand out again (a power of two).</summary>
    private const int NameSeats = 4096;

    private const int HashStep = 31;

    private readonly string _s;
    /// <summary>The names read so far, each at the seat its characters hash to: a name the source writes again
    /// (compact code writes a few names thousands of times) is the same string, not a new one.</summary>
    private readonly string?[] _names = new string?[NameSeats];
    private JsToken[] _window = new JsToken[FirstWindow];

    /// <summary>Where the parser's current token stands in the window, and how many tokens the window holds.</summary>
    private int _head;
    private int _filled;

    /// <summary>The token read last, if any (what may follow depends on it), and whether it was the end of input.</summary>
    private JsToken _last;
    private bool _any;
    private bool _ended;
    private readonly Stack<int> _templateDepths = new();
    private int _i;
    private int _line;
    private int _braceDepth;
    private bool _newline;

    public JsLexer(string source, int firstLine = 1)
    {
        _s = source;
        _line = firstLine;
    }

    /// <summary>The token <paramref name="ahead"/> places past the current one (the current one at 0); the
    /// end-of-input token stands for every place past the end.</summary>
    public JsToken Ahead(int ahead)
    {
        while (_head + ahead >= _filled && !_ended) Read();
        return _window[Math.Min(_head + ahead, _filled - 1)];
    }

    /// <summary>Moves on to the next token; the end-of-input token stays the current one.</summary>
    public void Advance()
    {
        if (Ahead(0).Kind != JsTokenKind.Eof) _head++;
    }

    private void Read()
    {
        SkipSpaceAndComments();
        int line = _line;
        var token = _i >= _s.Length ? new JsToken { Kind = JsTokenKind.Eof } : ReadToken();
        token.NewlineBefore = _newline;
        token.Line = line;
        _newline = false;
        if (_filled == _window.Length) MakeRoom();
        _window[_filled++] = token;
        _last = token;
        _any = true;
        _ended = token.Kind == JsTokenKind.Eof;
    }

    /// <summary>A full window lets go of the tokens the parser has passed; if those are less than half of it, the
    /// look ahead is a long one and the window doubles.</summary>
    private void MakeRoom()
    {
        if (_head * 2 < _window.Length)
        {
            Array.Resize(ref _window, _window.Length * 2);
            return;
        }
        Array.Copy(_window, _head, _window, 0, _filled - _head);
        Array.Clear(_window, _filled - _head, _head);
        _filled -= _head;
        _head = 0;
    }

    private JsSyntaxException Error(string message) => new(message, _line);

    private static bool IsLineTerminator(char c) => c is '\n' or '\r' or '\u2028' or '\u2029';

    private void SkipSpaceAndComments()
    {
        while (_i < _s.Length)
        {
            char c = _s[_i];
            if (IsLineTerminator(c)) { NewLine(c); continue; }
            if (char.IsWhiteSpace(c) || c == '\uFEFF') { _i++; continue; }
            if (c == '/' && Peek(1) == '/') { SkipLine(); continue; }
            if (c == '/' && Peek(1) == '*') { SkipBlockComment(); continue; }
            // A page script may still wrap itself in an HTML comment: both markers read as line comments.
            if (c == '<' && string.CompareOrdinal(_s, _i, "<!--", 0, 4) == 0) { SkipLine(); continue; }
            if (c == '-' && (_newline || !_any) && string.CompareOrdinal(_s, _i, "-->", 0, 3) == 0) { SkipLine(); continue; }
            return;
        }
    }

    private void NewLine(char c)
    {
        _i += c == '\r' && Peek(1) == '\n' ? 2 : 1;
        _line++;
        _newline = true;
    }

    private char Peek(int ahead) => _i + ahead < _s.Length ? _s[_i + ahead] : '\0';

    private void SkipLine()
    {
        while (_i < _s.Length && !IsLineTerminator(_s[_i])) _i++;
    }

    private void SkipBlockComment()
    {
        _i += 2;
        while (_i < _s.Length && !(_s[_i] == '*' && Peek(1) == '/'))
        {
            if (IsLineTerminator(_s[_i])) NewLine(_s[_i]);
            else _i++;
        }
        if (_i >= _s.Length) throw Error("Unterminated comment");
        _i += 2;
    }

    private JsToken ReadToken()
    {
        char c = _s[_i];
        if (c is '"' or '\'') return ReadString(c);
        if (c == '`') { _i++; return ReadTemplate(head: true); }
        if (char.IsDigit(c) || (c == '.' && char.IsDigit(Peek(1)))) return ReadNumber();
        if (IsIdentifierStart(c)) return ReadIdentifier();
        if (c == '/' && RegexMayStart() && ReadRegex() is { } regex) return regex;
        return ReadPunctuator();
    }

    private JsToken ReadPunctuator()
    {
        var candidates = _s[_i] < AsciiEnd ? PunctuatorsByFirst[_s[_i]] : null;
        if (candidates is null) throw Error("Unexpected character '" + _s[_i] + "'");
        foreach (var p in candidates)
        {
            if (!RestStandsHere(p)) continue;
            // a?.5:1 is a conditional, not an optional chain
            if (p == "?." && char.IsDigit(Peek(2))) continue;
            _i += p.Length;
            return Punctuator(p);
        }
        throw Error("Unexpected character '" + _s[_i] + "'");
    }

    /// <summary>The source goes on with the punctuator's characters after its first.</summary>
    private bool RestStandsHere(string p)
    {
        if (_i + p.Length > _s.Length) return false;
        for (int k = 1; k < p.Length; k++)
        {
            if (_s[_i + k] != p[k]) return false;
        }
        return true;
    }

    private JsToken Punctuator(string p)
    {
        if (p == "{") _braceDepth++;
        else if (p == "}")
        {
            if (_templateDepths.Count > 0 && _templateDepths.Peek() == _braceDepth)
            {
                _templateDepths.Pop();
                return ReadTemplate(head: false);
            }
            _braceDepth--;
        }
        return new JsToken { Kind = JsTokenKind.Punctuator, Text = p };
    }

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c is '$' or '_' or '\\';

    private static bool IsIdentifierPart(char c) => c < AsciiEnd
        ? c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '$' or '_'
        : char.IsLetterOrDigit(c) || c is '\u200C' or '\u200D'
        || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.ConnectorPunctuation;

    private JsToken ReadIdentifier()
    {
        // (a name written without an escape is a piece of the source)
        int start = _i;
        while (_i < _s.Length && _s[_i] != '\\' && IsIdentifierPart(_s[_i])) _i++;
        if (_i > start && (_i >= _s.Length || _s[_i] != '\\'))
            return new JsToken { Kind = JsTokenKind.Identifier, Text = Name(start, _i - start) };
        var sb = new StringBuilder(_s, start, _i - start, _i - start + NameSlack);
        while (_i < _s.Length)
        {
            char c = _s[_i];
            if (c == '\\' && Peek(1) == 'u') { _i += 2; sb.Append(ReadUnicodeEscape()); continue; }
            if (!IsIdentifierPart(c)) break;
            sb.Append(c);
            _i++;
        }
        if (sb.Length == 0) throw Error("Unexpected character '\\'");
        return new JsToken { Kind = JsTokenKind.Identifier, Text = sb.ToString() };
    }

    private string Name(int start, int length)
    {
        int hash = length;
        for (int i = start; i < start + length; i++) hash = unchecked(hash * HashStep + _s[i]);
        ref string? seat = ref _names[hash & (NameSeats - 1)];
        if (seat is null || seat.Length != length || string.CompareOrdinal(_s, start, seat, 0, length) != 0) seat = _s.Substring(start, length);
        return seat;
    }

    private JsToken ReadNumber()
    {
        int start = _i;
        if (_s[_i] == '0' && Peek(1) is 'x' or 'X' or 'o' or 'O' or 'b' or 'B')
        {
            int radix = char.ToLowerInvariant(Peek(1)) switch { 'x' => 16, 'o' => 8, _ => 2 };
            _i += 2;
            return NumberToken(ReadDigits(radix, start));
        }
        if (_s[_i] == '0' && char.IsDigit(Peek(1)) && IsLegacyOctal()) { _i++; return NumberToken(ReadDigits(8, start)); }
        while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
        if (_i < _s.Length && _s[_i] == '.') { _i++; while (_i < _s.Length && char.IsDigit(_s[_i])) _i++; }
        if (_i < _s.Length && _s[_i] is 'e' or 'E')
        {
            int mark = _i++;
            if (_i < _s.Length && _s[_i] is '+' or '-') _i++;
            if (_i < _s.Length && char.IsDigit(_s[_i])) { while (_i < _s.Length && char.IsDigit(_s[_i])) _i++; }
            else _i = mark;
        }
        var text = _s.Substring(start, _i - start);
        return NumberToken(JsEngine.ParseDecimal(text));
    }

    private bool IsLegacyOctal()
    {
        for (int j = _i + 1; j < _s.Length && char.IsDigit(_s[j]); j++)
        {
            if (_s[j] > '7') return false;
        }
        return true;
    }

    private double ReadDigits(int radix, int start)
    {
        double value = 0;
        int digits = 0;
        while (_i < _s.Length)
        {
            int d = HexValue(_s[_i]);
            if (d < 0 || d >= radix) break;
            value = value * radix + d;
            digits++;
            _i++;
        }
        if (digits == 0) throw Error("Invalid number '" + _s.Substring(start, _i - start) + "'");
        return value;
    }

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    private static JsToken NumberToken(double value) => new() { Kind = JsTokenKind.Number, Number = value, Text = "number" };

    private JsToken ReadString(char quote)
    {
        _i++;
        var sb = new StringBuilder();
        while (true)
        {
            if (_i >= _s.Length || _s[_i] is '\n' or '\r') throw Error("Unterminated string");
            char c = _s[_i++];
            if (c == quote) break;
            if (c == '\\') ReadEscape(sb);
            else sb.Append(c);
        }
        return new JsToken { Kind = JsTokenKind.String, Text = sb.ToString() };
    }

    /// <summary>The character(s) an escape after a backslash stands for; a backslash before a line break continues the line.</summary>
    private void ReadEscape(StringBuilder sb)
    {
        if (_i >= _s.Length) throw Error("Unterminated string");
        char c = _s[_i++];
        switch (c)
        {
            case 'n': sb.Append('\n'); break;
            case 't': sb.Append('\t'); break;
            case 'r': sb.Append('\r'); break;
            case 'b': sb.Append('\b'); break;
            case 'f': sb.Append('\f'); break;
            case 'v': sb.Append('\v'); break;
            case 'x': sb.Append((char)ReadHex(2)); break;
            case 'u': sb.Append(ReadUnicodeEscape()); break;
            case '\r':
                if (_i < _s.Length && _s[_i] == '\n') _i++;
                _line++;
                break;
            case '\n' or '\u2028' or '\u2029': _line++; break;
            case >= '0' and <= '7': sb.Append(ReadOctalEscape(c)); break;
            default: sb.Append(c); break;
        }
    }

    private char ReadOctalEscape(char first)
    {
        int value = first - '0';
        int max = first <= '3' ? 2 : 1;
        for (int n = 0; n < max && _i < _s.Length && _s[_i] is >= '0' and <= '7'; n++) value = value * 8 + (_s[_i++] - '0');
        return (char)value;
    }

    private int ReadHex(int count)
    {
        int value = 0;
        for (int n = 0; n < count; n++)
        {
            int d = _i < _s.Length ? HexValue(_s[_i]) : -1;
            if (d < 0) throw Error("Invalid escape");
            value = value * 16 + d;
            _i++;
        }
        return value;
    }

    /// <summary>After "\u": four hex digits, or a code point in braces.</summary>
    private string ReadUnicodeEscape()
    {
        if (_i >= _s.Length || _s[_i] != '{') return ((char)ReadHex(4)).ToString();
        _i++;
        int value = 0;
        while (_i < _s.Length && _s[_i] != '}')
        {
            int d = HexValue(_s[_i++]);
            if (d < 0 || value > 0x10FFFF) throw Error("Invalid escape");
            value = value * 16 + d;
        }
        _i++;
        if (value > 0x10FFFF) throw Error("Invalid escape");
        return char.ConvertFromUtf32(value);
    }

    /// <summary>Reads template text up to a <c>${</c> or the closing backquote.</summary>
    private JsToken ReadTemplate(bool head)
    {
        var sb = new StringBuilder();
        while (true)
        {
            if (_i >= _s.Length) throw Error("Unterminated template literal");
            char c = _s[_i++];
            if (c == '`') return new JsToken { Kind = JsTokenKind.Template, Text = sb.ToString(), TemplateHead = head, TemplateTail = true };
            if (c == '$' && _i < _s.Length && _s[_i] == '{')
            {
                _i++;
                _templateDepths.Push(_braceDepth);
                return new JsToken { Kind = JsTokenKind.Template, Text = sb.ToString(), TemplateHead = head };
            }
            if (c == '\\') { ReadEscape(sb); continue; }
            if (c == '\r')
            {
                if (_i < _s.Length && _s[_i] == '\n') _i++;
                sb.Append('\n');
                _line++;
                continue;
            }
            if (c == '\n') _line++;
            sb.Append(c);
        }
    }

    /// <summary>A slash starts a regular expression where a value may start: at the start, after an
    /// operator, an opening bracket or a keyword that takes an expression - not after a value.</summary>
    private bool RegexMayStart()
    {
        if (!_any) return true;
        var last = _last;
        return last.Kind switch
        {
            JsTokenKind.Punctuator => last.Text is not (")" or "]" or "}" or "++" or "--"),
            JsTokenKind.Identifier => WordsBeforeExpression.Contains(last.Text),
            JsTokenKind.Template => !last.TemplateTail,
            _ => false,
        };
    }

    /// <summary>Reads /pattern/flags; null (nothing read) when the line ends first.</summary>
    private JsToken? ReadRegex()
    {
        int i = _i + 1;
        bool inClass = false;
        while (i < _s.Length && !IsLineTerminator(_s[i]))
        {
            char c = _s[i];
            if (c == '/' && !inClass) break;
            if (c == '[') inClass = true;
            else if (c == ']') inClass = false;
            i += c == '\\' ? 2 : 1;
        }
        if (i >= _s.Length || _s[i] != '/') return null;
        var pattern = _s.Substring(_i + 1, i - _i - 1);
        int f = i + 1;
        while (f < _s.Length && IsIdentifierPart(_s[f])) f++;
        var token = new JsToken { Kind = JsTokenKind.Regex, Text = pattern, Flags = _s.Substring(i + 1, f - i - 1) };
        _i = f;
        return token;
    }
}
